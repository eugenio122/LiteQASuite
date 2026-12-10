using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace LiteFlow.Docking;

/// <summary>
/// O container de docas: a superfície de desenho no centro, fixa, e os painéis em
/// volta dela nas quatro bordas, com divisores entre eles.
///
/// <b>Feito aqui, e não com uma biblioteca.</b> Decisão do usuário, e a razão é a
/// casca: uma biblioteca de docas traz o próprio sistema de tema, e re-skinar o
/// dela contra os <c>Brush.*</c> do LiteQASuite daria um resultado que nunca fica
/// igual ao protótipo. O que precisamos é estreito — três painéis em volta de um
/// centro fixo, sem janela flutuante — e isso cabe num controle próprio.
///
/// <b>A geometria são dois Grid aninhados.</b> O de fora divide em colunas
/// (esquerda · divisor · centro · divisor · direita); o de dentro, na coluna do
/// centro, divide em linhas (topo · divisor · conteúdo · divisor · base). É o que
/// faz as bordas laterais irem do topo ao rodapé e as de cima e de baixo ficarem
/// entre elas — o mesmo arranjo do Visual Studio, e o do protótipo.
///
/// <b>Borda vazia tem largura zero e some</b>, divisor junto. Sem isso sobraria
/// uma faixa cinza de cinco pixels encostada na janela, que não é separador de
/// coisa nenhuma.
/// </summary>
public sealed class DockContainer : Grid
{
    /// <summary>Formato próprio do arrasto, para não confundir com arquivo arrastado de fora.</summary>
    private const string DragFormat = "LiteFlow.DockItem";

    /// <summary>Espessura do divisor, em pixels de tela.</summary>
    private const double SplitterThickness = 5;

    private readonly Grid _centre = new();

    private readonly Dictionary<DockEdge, DockGroupView> _groups = new();
    private readonly Dictionary<DockEdge, GridSplitter> _splitters = new();
    private readonly Dictionary<DockEdge, double> _sizes = new();

    private readonly List<DockItem> _items = new();

    private FrameworkElement? _content;

    private DockDropAdorner? _hint;
    private AdornerLayer? _hintLayer;
    private bool _suspendLayoutChanged;

    public DockContainer()
    {
        AllowDrop = true;

        BuildGrid();

        DragOver += OnDragOver;
        DragLeave += OnDragLeave;
        Drop += OnDrop;
    }

    /// <summary>O arranjo mudou e vale gravar. Quem grava é a tela, que tem as preferências.</summary>
    public event Action? LayoutChanged;

    /// <summary>
    /// O que fica no centro — a superfície de desenho. Não é um
    /// <see cref="DockItem"/>: ela não vai para borda nenhuma, pelo motivo
    /// documentado em <see cref="DockEdge"/>.
    /// </summary>
    public FrameworkElement? DockedContent
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value)) return;

            if (_content is not null) _centre.Children.Remove(_content);
            _content = value;

            if (_content is null) return;

            SetRow(_content, 2);
            _centre.Children.Add(_content);
        }
    }

    // ------------------------------------------------------------- montagem

    private void BuildGrid()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });                     // 0 esquerda
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // 1 divisor
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });  // 2 centro
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // 3 divisor
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });                     // 4 direita

        _centre.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });                    // 0 topo
        _centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                      // 1 divisor
        _centre.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // 2 conteúdo
        _centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                      // 3 divisor
        _centre.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });                    // 4 base

        SetColumn(_centre, 2);
        Children.Add(_centre);

        AddGroup(DockEdge.Left, column: 0);
        AddGroup(DockEdge.Right, column: 4);
        AddGroup(DockEdge.Top, row: 0);
        AddGroup(DockEdge.Bottom, row: 4);

        AddSplitter(DockEdge.Left, column: 1);
        AddSplitter(DockEdge.Right, column: 3);
        AddSplitter(DockEdge.Top, row: 1);
        AddSplitter(DockEdge.Bottom, row: 3);

        foreach (var edge in AllEdges) _sizes[edge] = DefaultSize(edge);
    }

    private static IEnumerable<DockEdge> AllEdges =>
        new[] { DockEdge.Left, DockEdge.Top, DockEdge.Right, DockEdge.Bottom };

    private static double DefaultSize(DockEdge edge) => edge is DockEdge.Top or DockEdge.Bottom ? 200 : 240;

    private void AddGroup(DockEdge edge, int column = -1, int row = -1)
    {
        var group = new DockGroupView(edge) { Visibility = Visibility.Collapsed };

        group.ActiveChanged += RaiseLayoutChanged;
        group.TabDragRequested += StartDrag;

        _groups[edge] = group;

        if (column >= 0)
        {
            SetColumn(group, column);
            Children.Add(group);
            return;
        }

        SetRow(group, row);
        _centre.Children.Add(group);
    }

    private void AddSplitter(DockEdge edge, int column = -1, int row = -1)
    {
        var splitter = new GridSplitter
        {
            Visibility = Visibility.Collapsed,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        if (column >= 0)
        {
            splitter.ResizeDirection = GridResizeDirection.Columns;
            splitter.Width = SplitterThickness;
        }
        else
        {
            splitter.ResizeDirection = GridResizeDirection.Rows;
            splitter.Height = SplitterThickness;
        }

        // Control.BackgroundProperty: o GridSplitter é um Thumb, e o
        // BackgroundProperty herdado de Panel aqui dentro é outra DependencyProperty
        // — pousada nele, viraria um valor que ninguém pinta.
        splitter.SetResourceReference(Control.BackgroundProperty, "Brush.Border");

        // Arrastar o divisor muda a largura da borda; gravar só no fim do arrasto,
        // e não a cada pixel, senão o arquivo de preferências é reescrito dezenas
        // de vezes por segundo.
        splitter.DragCompleted += (_, _) =>
        {
            RememberSizes();
            RaiseLayoutChanged();
        };

        _splitters[edge] = splitter;

        if (column >= 0)
        {
            SetColumn(splitter, column);
            Children.Add(splitter);
            return;
        }

        SetRow(splitter, row);
        _centre.Children.Add(splitter);
    }

    // ---------------------------------------------------------------- itens

    /// <summary>
    /// Registra um painel. Ele só aparece depois do <see cref="ApplyLayout"/> —
    /// que é quem decide em que borda ele cai.
    /// </summary>
    public void AddItem(DockItem item)
    {
        if (_items.Contains(item)) return;
        _items.Add(item);
    }

    /// <summary>
    /// Põe os painéis nas bordas segundo o arranjo gravado. Um id que o arranjo
    /// não conheça cai na borda padrão do painel; um id do arranjo que não
    /// corresponda a painel nenhum é ignorado — é assim que um arquivo de uma
    /// versão anterior continua abrindo.
    /// </summary>
    public void ApplyLayout(DockLayout? layout)
    {
        var plan = layout ?? DockLayout.CreateDefault();
        plan.Normalize();

        _suspendLayoutChanged = true;

        try
        {
            foreach (var group in _groups.Values)
            {
                foreach (var item in group.Items.ToList()) group.Remove(item);
            }

            var placed = new HashSet<string>(StringComparer.Ordinal);

            foreach (var saved in plan.Groups)
            {
                if (!_groups.TryGetValue(saved.Edge, out var group)) continue;

                if (saved.Size > 0) _sizes[saved.Edge] = saved.Size;

                foreach (var id in saved.Items)
                {
                    var item = _items.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));

                    if (item is null || !placed.Add(item.Id)) continue;

                    group.Add(item);
                }

                var active = group.Items.FirstOrDefault(
                    candidate => string.Equals(candidate.Id, saved.Active, StringComparison.Ordinal));

                if (active is not null) group.SetActive(active, notify: false);
            }

            // Painel que o arranjo não citou — tipicamente um que não existia na
            // versão que gravou o arquivo.
            foreach (var item in _items)
            {
                if (placed.Contains(item.Id)) continue;
                _groups[item.DefaultEdge].Add(item);
            }

            UpdateEdges();
        }
        finally
        {
            _suspendLayoutChanged = false;
        }
    }

    /// <summary>O arranjo atual, para gravar.</summary>
    public DockLayout CaptureLayout()
    {
        RememberSizes();

        var layout = new DockLayout();

        foreach (var edge in AllEdges)
        {
            var group = _groups[edge];
            if (group.IsEmpty) continue;

            layout.Groups.Add(new DockGroupLayout
            {
                Edge = edge,
                Items = group.Items.Select(item => item.Id).ToList(),
                Active = group.Active?.Id ?? "",
                Size = _sizes[edge]
            });
        }

        return layout;
    }

    // ----------------------------------------------------------- geometria

    /// <summary>
    /// Acerta larguras, alturas e visibilidade conforme cada borda tenha ou não
    /// painel. Chamado depois de toda mudança de arranjo.
    /// </summary>
    private void UpdateEdges()
    {
        SetEdge(DockEdge.Left, ColumnDefinitions[0], ColumnDefinitions[1]);
        SetEdge(DockEdge.Right, ColumnDefinitions[4], ColumnDefinitions[3]);

        SetEdge(DockEdge.Top, _centre.RowDefinitions[0], _centre.RowDefinitions[1]);
        SetEdge(DockEdge.Bottom, _centre.RowDefinitions[4], _centre.RowDefinitions[3]);
    }

    private void SetEdge(DockEdge edge, DefinitionBase edgeDefinition, DefinitionBase splitterDefinition)
    {
        var group = _groups[edge];
        var splitter = _splitters[edge];

        var visible = !group.IsEmpty;
        var size = visible ? Math.Max(80, _sizes[edge]) : 0;

        group.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        if (edgeDefinition is ColumnDefinition column)
        {
            column.Width = new GridLength(size);
            if (splitterDefinition is ColumnDefinition splitterColumn)
                splitterColumn.Width = visible ? GridLength.Auto : new GridLength(0);

            return;
        }

        if (edgeDefinition is not RowDefinition rowDefinition) return;

        rowDefinition.Height = new GridLength(size);
        if (splitterDefinition is RowDefinition splitterRow)
            splitterRow.Height = visible ? GridLength.Auto : new GridLength(0);
    }

    /// <summary>
    /// Guarda as medidas que o usuário deixou nos divisores. Lido do tamanho real,
    /// e não do <c>GridLength</c>: é o divisor que mexe no <c>GridLength</c>, e ele
    /// pode deixá-lo em estrela.
    /// </summary>
    private void RememberSizes()
    {
        if (!_groups[DockEdge.Left].IsEmpty && ColumnDefinitions[0].ActualWidth > 0)
            _sizes[DockEdge.Left] = ColumnDefinitions[0].ActualWidth;

        if (!_groups[DockEdge.Right].IsEmpty && ColumnDefinitions[4].ActualWidth > 0)
            _sizes[DockEdge.Right] = ColumnDefinitions[4].ActualWidth;

        if (!_groups[DockEdge.Top].IsEmpty && _centre.RowDefinitions[0].ActualHeight > 0)
            _sizes[DockEdge.Top] = _centre.RowDefinitions[0].ActualHeight;

        if (!_groups[DockEdge.Bottom].IsEmpty && _centre.RowDefinitions[4].ActualHeight > 0)
            _sizes[DockEdge.Bottom] = _centre.RowDefinitions[4].ActualHeight;
    }

    // -------------------------------------------------------------- arrasto

    private void StartDrag(DockItem item)
    {
        // Antes de sair arrastando, guarda as medidas: o arrasto muda a montagem do
        // grid, e depois dele o ActualWidth já é outro.
        RememberSizes();

        try
        {
            DragDrop.DoDragDrop(this, new DataObject(DragFormat, item), DragDropEffects.Move);
        }
        finally
        {
            HideHint();
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (!e.Data.GetDataPresent(DragFormat))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Move;

        var edge = EdgeAt(e.GetPosition(this));
        ShowHint(edge);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => HideHint();

    private void OnDrop(object sender, DragEventArgs e)
    {
        HideHint();

        if (!e.Data.GetDataPresent(DragFormat)) return;
        if (e.Data.GetData(DragFormat) is not DockItem item) return;

        MoveItem(item, EdgeAt(e.GetPosition(this)));
        e.Handled = true;
    }

    /// <summary>
    /// A borda mais próxima do cursor. <b>A tela inteira é alvo</b>, dividida pelas
    /// quatro distâncias: soltar perto da esquerda ancora à esquerda, e assim por
    /// diante. Zonas de encaixe estreitas, do tamanho de uma faixa de vinte pixels,
    /// obrigariam a mirar — e mirar enquanto se arrasta é o que torna doca
    /// irritante.
    /// </summary>
    private DockEdge EdgeAt(Point point)
    {
        var width = ActualWidth;
        var height = ActualHeight;

        if (width <= 0 || height <= 0) return DockEdge.Right;

        var toLeft = point.X / width;
        var toRight = 1 - toLeft;
        var toTop = point.Y / height;
        var toBottom = 1 - toTop;

        var nearest = Math.Min(Math.Min(toLeft, toRight), Math.Min(toTop, toBottom));

        if (nearest.Equals(toLeft)) return DockEdge.Left;
        if (nearest.Equals(toRight)) return DockEdge.Right;

        return nearest.Equals(toTop) ? DockEdge.Top : DockEdge.Bottom;
    }

    private void MoveItem(DockItem item, DockEdge edge)
    {
        var source = _groups.Values.FirstOrDefault(group => group.Items.Contains(item));
        if (source is null) return;

        // Soltar na borda em que o painel já está não é um movimento — e, sem esta
        // saída, tirá-lo e devolvê-lo o mandaria para o fim das abas.
        if (source.Edge == edge) return;

        source.Remove(item);

        var target = _groups[edge];
        target.Add(item);
        target.SetActive(item, notify: false);

        UpdateEdges();
        RaiseLayoutChanged();
    }

    // ----------------------------------------------------------------- dica

    private void ShowHint(DockEdge edge)
    {
        if (_hint is null)
        {
            _hintLayer = AdornerLayer.GetAdornerLayer(this);
            if (_hintLayer is null) return;

            var accent = TryFindResource("Brush.Accent") as Brush ?? Brushes.DodgerBlue;

            _hint = new DockDropAdorner(this, accent);
            _hintLayer.Add(_hint);
        }

        _hint.Show(edge, _groups[edge].IsEmpty ? 0 : _sizes[edge]);
    }

    private void HideHint()
    {
        if (_hint is null || _hintLayer is null) return;

        _hintLayer.Remove(_hint);

        _hint = null;
        _hintLayer = null;
    }

    private void RaiseLayoutChanged()
    {
        if (_suspendLayoutChanged) return;
        LayoutChanged?.Invoke();
    }
}