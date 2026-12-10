using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LiteFlow.Docking;

/// <summary>
/// Uma borda de doca: a faixa de abas em cima e o painel em frente embaixo.
///
/// <b>As abas são desenhadas aqui, e não com um <see cref="TabControl"/>.</b> O
/// <c>TabControl</c> traria o cabeçalho que a casca estiliza — e, mais importante,
/// esconderia a aba dentro do seu próprio template, onde pegar o arrasto para
/// mover o painel de borda viraria uma caçada por <c>PART_</c>. Aqui a aba é um
/// <see cref="Border"/> que este controle criou, e o arrasto nasce nela.
///
/// <b>Mesmo um painel sozinho mostra a aba.</b> Ela é o nome do painel e é por
/// onde se arrasta; sem ela, uma doca com um painel só não teria como ser movida.
/// </summary>
public sealed class DockGroupView : Grid
{
    private const double TabFontSize = 11.5;

    private readonly StackPanel _strip;
    private readonly Border _host;
    private readonly List<DockItem> _items = new();
    private readonly Dictionary<DockItem, Border> _tabs = new();

    private DockItem? _active;
    private DockItem? _dragCandidate;
    private Point _dragOrigin;

    public DockGroupView(DockEdge edge)
    {
        Edge = edge;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 0) };

        var stripHost = new ScrollViewer
        {
            Content = _strip,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        SetRow(stripHost, 0);
        Children.Add(stripHost);

        _host = new Border();
        SetRow(_host, 1);
        Children.Add(_host);

        // SetResourceReference é o DynamicResource do code-behind: o painel
        // acompanha a troca de tema da casca como qualquer XAML acompanharia.
        SetResourceReference(Panel.BackgroundProperty, "Brush.Surface");
    }

    public DockEdge Edge { get; }

    public IReadOnlyList<DockItem> Items => _items;

    public DockItem? Active => _active;

    public bool IsEmpty => _items.Count == 0;

    /// <summary>O painel em frente mudou — o container grava o arranjo.</summary>
    public event Action? ActiveChanged;

    /// <summary>Começou um arrasto pela aba. Quem move entre bordas é o container.</summary>
    public event Action<DockItem>? TabDragRequested;

    // ------------------------------------------------------------------ itens

    public void Add(DockItem item)
    {
        if (_items.Contains(item)) return;

        _items.Add(item);
        item.Edge = Edge;

        var tab = CreateTab(item);
        _tabs[item] = tab;
        _strip.Children.Add(tab);

        if (item.Content is IDockAware aware) aware.OnDockEdgeChanged(Edge);

        if (_active is null) SetActive(item, notify: false);
        else RefreshTabs();
    }

    public void Remove(DockItem item)
    {
        if (!_items.Remove(item)) return;

        if (_tabs.TryGetValue(item, out var tab))
        {
            _strip.Children.Remove(tab);
            _tabs.Remove(item);
        }

        if (ReferenceEquals(_active, item))
        {
            // Soltar o conteúdo antes de qualquer outra coisa: um FrameworkElement
            // só tem um pai visual, e sem isto a outra borda o receberia preso aqui.
            _host.Child = null;
            _active = null;

            if (_items.Count > 0) SetActive(_items[0], notify: false);
        }

        RefreshTabs();
    }

    public void SetActive(DockItem item, bool notify = true)
    {
        if (!_items.Contains(item)) return;
        if (ReferenceEquals(_active, item)) return;

        _host.Child = null;
        _active = item;
        _host.Child = item.Content;

        RefreshTabs();

        if (notify) ActiveChanged?.Invoke();
    }

    /// <summary>Solta o conteúdo em frente sem mexer na lista — usado ao desmontar.</summary>
    public void DetachContent() => _host.Child = null;

    // -------------------------------------------------------------------- abas

    private Border CreateTab(DockItem item)
    {
        var label = new TextBlock
        {
            Text = item.Title,
            FontSize = TabFontSize,
            VerticalAlignment = VerticalAlignment.Center
        };

        var tab = new Border
        {
            Child = label,
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(0, 0, 3, 0),
            CornerRadius = new CornerRadius(4, 4, 0, 0),
            BorderThickness = new Thickness(0, 0, 0, 2),
            Cursor = Cursors.Hand,
            Tag = item
        };

        tab.MouseLeftButtonDown += OnTabMouseDown;
        tab.MouseMove += OnTabMouseMove;

        return tab;
    }

    private void RefreshTabs()
    {
        foreach (var pair in _tabs)
        {
            var isActive = ReferenceEquals(pair.Key, _active);
            var tab = pair.Value;

            if (tab.Child is TextBlock label)
            {
                label.SetResourceReference(
                    TextBlock.ForegroundProperty,
                    isActive ? "Brush.Foreground" : "Brush.ForegroundMuted");

                label.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
            }

            // A aba em frente é marcada por um filete da cor de destaque embaixo —
            // o mesmo recurso que a barra usa para a ferramenta ativa.
            // Border.BackgroundProperty, e não o BackgroundProperty herdado de
            // Panel: são DependencyProperty diferentes, e a de Panel pousada num
            // Border vira um valor que ninguém pinta.
            if (isActive) tab.SetResourceReference(Border.BorderBrushProperty, "Brush.Accent");
            else tab.BorderBrush = Brushes.Transparent;

            if (isActive) tab.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
            else tab.Background = Brushes.Transparent;
        }
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { Tag: DockItem item }) return;

        _dragOrigin = e.GetPosition(this);
        _dragCandidate = item;

        SetActive(item);
    }

    /// <summary>
    /// O arrasto só nasce depois que o mouse anda o mínimo do Windows: clicar numa
    /// aba para trazê-la à frente é o gesto comum, e ele não pode virar mudança de
    /// borda por um tremor de dedo. Mesma regra do arrasto de evidências.
    /// </summary>
    private void OnTabMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null || e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(this);

        if (Math.Abs(position.X - _dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = _dragCandidate;
        _dragCandidate = null;

        TabDragRequested?.Invoke(item);
    }
}