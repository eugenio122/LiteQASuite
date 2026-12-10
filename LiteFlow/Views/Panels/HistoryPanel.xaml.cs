using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LiteFlow.Docking;
using LiteFlow.ViewModels;

namespace LiteFlow.Views.Panels;

/// <summary>
/// O histórico de capturas: as miniaturas das evidências na ordem do relatório.
///
/// É um <see cref="UserControl"/> próprio, e não um bloco de XAML dentro da tela,
/// porque o controle de doca hospeda <c>FrameworkElement</c> arbitrário — extrair
/// agora é o que permite, depois, mover este painel entre as quatro docas sem
/// reescrever o conteúdo dele.
///
/// <b>O code-behind existe por uma razão só: arrastar para reordenar.</b> Arrasto é
/// gesto, não dado — ele mora na View porque depende de coisas que só a View tem
/// (onde cada miniatura está na tela, de que lado do meio dela o cursor passou, a
/// camada de adorno). O que sai daqui para o ViewModel é uma frase: "esta evidência
/// vai para esta posição". Quem mexe na lista, renumera e empilha o desfazer é ele.
///
/// <b>Ele muda de forma conforme a borda</b> (<see cref="IDockAware"/>): empilhado
/// nas docas laterais, deitado nas de cima e de baixo. É o único painel que muda —
/// os outros dois são listas de campos e ficam iguais em qualquer lugar. O arrasto
/// de reordenação já lia a orientação do painel de itens, então ele acompanha
/// sozinho.
/// </summary>
public partial class HistoryPanel : UserControl, IDockAware
{
    /// <summary>
    /// Formato próprio da área de transferência do arrasto. Nome exclusivo de
    /// propósito: sem ele, arrastar um arquivo do Explorer para cá entraria no
    /// mesmo caminho e a lista tentaria reordenar com um objeto que não é dela.
    /// </summary>
    private const string DragFormat = "LiteFlow.EvidenceStep";

    /// <summary>Distância da borda em que a lista começa a rolar sozinha, em pixels.</summary>
    private const double AutoScrollEdge = 28;

    private Point _dragOrigin;
    private EvidenceStepViewModel? _pending;

    private InsertionAdorner? _indicator;
    private AdornerLayer? _indicatorLayer;
    private ScrollViewer? _scroll;

    public HistoryPanel()
    {
        InitializeComponent();
    }

    /// <summary>
    /// O container avisou em que borda este painel está.
    ///
    /// Deitado, a lista rola na horizontal e os dois botões ficam lado a lado — numa
    /// doca de 200 pixels de altura, empilhá-los comeria metade do espaço das
    /// miniaturas.
    /// </summary>
    public void OnDockEdgeChanged(DockEdge edge)
    {
        var lying = edge is DockEdge.Top or DockEdge.Bottom;

        StepsList.ItemsPanel = (ItemsPanelTemplate)FindResource(lying ? "LyingThumbnails" : "StackedThumbnails");

        ScrollViewer.SetHorizontalScrollBarVisibility(
            StepsList, lying ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);

        ScrollViewer.SetVerticalScrollBarVisibility(
            StepsList, lying ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);

        Actions.Orientation = lying ? Orientation.Horizontal : Orientation.Vertical;
        BlankButton.Margin = lying ? new Thickness(6, 0, 0, 0) : new Thickness(0, 6, 0, 0);

        // O ScrollViewer guardado é o da orientação anterior.
        _scroll = null;
    }

    // ------------------------------------------------------- início do arrasto

    /// <summary>
    /// Guarda o candidato, mas <b>não</b> começa o arrasto: o botão ainda pode ser
    /// um clique para selecionar a evidência, que é o gesto mais comum. O arrasto só
    /// nasce quando o mouse anda o bastante — ver <see cref="OnPreviewMouseMove"/>.
    /// </summary>
    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pending = null;

        if (e.OriginalSource is not DependencyObject source) return;

        // O ✕ de excluir vive dentro do item. Sem isto, começar a apertá-lo e mexer
        // o dedo viraria um arrasto, e a exclusão nunca aconteceria.
        if (FindAncestor<ButtonBase>(source) is not null) return;

        if (FindAncestor<ListBoxItem>(source) is not { } container) return;

        _dragOrigin = e.GetPosition(StepsList);
        _pending = container.DataContext as EvidenceStepViewModel;

        // Reprocurado uma vez por arrasto: trocar o tema da casca reconstrói o
        // template da lista, e um ScrollViewer guardado de antes não rolaria nada.
        _scroll = null;
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pending is null || e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(StepsList);

        if (Math.Abs(position.X - _dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = _pending;

        // Soltar o candidato antes de arrastar: o DoDragDrop roda um laço de
        // mensagens próprio, e o MouseMove continua chegando aqui dentro dele.
        _pending = null;

        try
        {
            DragDrop.DoDragDrop(StepsList, new DataObject(DragFormat, item), DragDropEffects.Move);
        }
        finally
        {
            RemoveIndicator();
        }
    }

    // --------------------------------------------------------- durante o arrasto

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (!e.Data.GetDataPresent(DragFormat))
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Move;

        var position = e.GetPosition(StepsList);

        AutoScroll(position);
        ShowIndicator(position);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => RemoveIndicator();

    private void OnDrop(object sender, DragEventArgs e)
    {
        RemoveIndicator();

        if (!e.Data.GetDataPresent(DragFormat)) return;
        if (e.Data.GetData(DragFormat) is not EvidenceStepViewModel item) return;
        if (DataContext is not LiteFlowViewModel viewModel) return;

        viewModel.MoveStep(item, TargetIndex(e.GetPosition(StepsList)));
        e.Handled = true;
    }

    /// <summary>
    /// Em que posição a evidência entra. O índice conta a lista <b>com o item ainda
    /// nela</b>; quem ajusta o deslocamento é o ViewModel, que é quem sabe de onde
    /// ele saiu.
    /// </summary>
    private int TargetIndex(Point position)
    {
        // Soltar no vazio embaixo da última miniatura manda para o fim.
        if (ContainerAt(position) is not { } container) return StepsList.Items.Count;

        var index = StepsList.ItemContainerGenerator.IndexFromContainer(container);
        if (index < 0) return StepsList.Items.Count;

        return IsAfter(position, container) ? index + 1 : index;
    }

    /// <summary>O cursor passou do meio da miniatura, no eixo em que a lista corre?</summary>
    private bool IsAfter(Point position, ListBoxItem container)
    {
        var local = StepsList.TranslatePoint(position, container);

        return IsHorizontalList()
            ? local.X > container.ActualWidth / 2
            : local.Y > container.ActualHeight / 2;
    }

    // ------------------------------------------------------------- o indicador

    private void ShowIndicator(Point position)
    {
        RemoveIndicator();

        if (ContainerAt(position) is not { } container) return;

        var layer = AdornerLayer.GetAdornerLayer(container);
        if (layer is null) return;

        var brush = TryFindResource("Brush.Accent") as Brush ?? Brushes.DodgerBlue;

        _indicator = new InsertionAdorner(container, IsHorizontalList(), IsAfter(position, container), brush);
        _indicatorLayer = layer;

        layer.Add(_indicator);
    }

    private void RemoveIndicator()
    {
        if (_indicator is null || _indicatorLayer is null) return;

        _indicatorLayer.Remove(_indicator);

        _indicator = null;
        _indicatorLayer = null;
    }

    // ---------------------------------------------------------------- suporte

    private ListBoxItem? ContainerAt(Point position)
    {
        if (StepsList.InputHitTest(position) is not DependencyObject hit) return null;

        return FindAncestor<ListBoxItem>(hit);
    }

    /// <summary>
    /// Rola a lista quando o cursor chega perto da borda. Num cenário de quarenta
    /// evidências, arrastar a trigésima para o começo sem isto é impossível: a
    /// posição de destino nem está na tela.
    /// </summary>
    private void AutoScroll(Point position)
    {
        _scroll ??= FindDescendant<ScrollViewer>(StepsList);
        if (_scroll is null) return;

        if (IsHorizontalList())
        {
            if (position.X < AutoScrollEdge) _scroll.LineLeft();
            else if (position.X > StepsList.ActualWidth - AutoScrollEdge) _scroll.LineRight();

            return;
        }

        if (position.Y < AutoScrollEdge) _scroll.LineUp();
        else if (position.Y > StepsList.ActualHeight - AutoScrollEdge) _scroll.LineDown();
    }

    /// <summary>
    /// As miniaturas estão lado a lado? Hoje nunca — a lista é vertical até as
    /// docas chegarem. Lido do painel de itens em vez de assumido, para o arrasto
    /// continuar certo quando o histórico for para a doca de cima.
    /// </summary>
    private bool IsHorizontalList()
    {
        if (StepsList.ItemContainerGenerator.ContainerFromIndex(0) is not ListBoxItem first) return false;

        return VisualTreeHelper.GetParent(first) is StackPanel { Orientation: Orientation.Horizontal }
            or VirtualizingStackPanel { Orientation: Orientation.Horizontal };
    }

    private static T? FindAncestor<T>(DependencyObject from) where T : DependencyObject
    {
        var current = from;

        while (current is not null)
        {
            if (current is T match) return match;

            // VisualTreeHelper não atravessa a fronteira de um ContentElement (um
            // Run dentro de texto, por exemplo); o LogicalTreeHelper atravessa.
            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static T? FindDescendant<T>(DependencyObject from) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(from);

        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);

            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } found) return found;
        }

        return null;
    }
}