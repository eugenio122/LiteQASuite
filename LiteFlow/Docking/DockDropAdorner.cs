using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace LiteFlow.Docking;

/// <summary>
/// A prévia de onde o painel arrastado vai parar: uma faixa translúcida sobre a
/// borda de destino.
///
/// <b>Mostrar o destino não é enfeite.</b> Num sistema de docas, o gesto é
/// arrastar uma aba por cima de uma tela inteira e torcer para acertar — sem a
/// prévia, descobrir onde o painel caiu é soltar e ver. Com ela, o arrasto vira
/// uma escolha.
///
/// É um <see cref="Adorner"/> pelo mesmo motivo da linha de reordenação das
/// evidências: aparece e some numa camada por cima, sem disparar layout e sem
/// mexer na árvore que está sendo arrastada.
/// </summary>
public sealed class DockDropAdorner : Adorner
{
    /// <summary>Quanto da tela a faixa de prévia ocupa, quando a borda ainda está vazia.</summary>
    private const double EmptyEdgeFraction = 0.25;

    private readonly Brush _fill;
    private readonly Pen _outline;

    private DockEdge? _edge;
    private double _size;

    public DockDropAdorner(UIElement adornedElement, Brush accent) : base(adornedElement)
    {
        IsHitTestVisible = false;

        var color = accent is SolidColorBrush solid ? solid.Color : Colors.DodgerBlue;

        _fill = new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B));
        _fill.Freeze();

        _outline = new Pen(new SolidColorBrush(Color.FromArgb(220, color.R, color.G, color.B)), 2);
        _outline.Freeze();
    }

    /// <summary>
    /// Onde a faixa é desenhada. <paramref name="size"/> é a espessura da borda de
    /// destino; zero ou negativo usa um quarto da tela, que é o caso da borda que
    /// ainda não tem painel nenhum.
    /// </summary>
    public void Show(DockEdge edge, double size)
    {
        if (_edge == edge && _size.Equals(size)) return;

        _edge = edge;
        _size = size;

        InvalidateVisual();
    }

    public void Hide()
    {
        if (_edge is null) return;

        _edge = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (_edge is not { } edge) return;

        var area = AdornedElement.RenderSize;
        if (area.Width <= 0 || area.Height <= 0) return;

        var horizontal = edge is DockEdge.Left or DockEdge.Right;
        var span = horizontal ? area.Width : area.Height;

        var thickness = _size > 0 ? _size : span * EmptyEdgeFraction;
        thickness = System.Math.Min(thickness, span * 0.8);

        var rect = edge switch
        {
            DockEdge.Left => new Rect(0, 0, thickness, area.Height),
            DockEdge.Right => new Rect(area.Width - thickness, 0, thickness, area.Height),
            DockEdge.Top => new Rect(0, 0, area.Width, thickness),
            _ => new Rect(0, area.Height - thickness, area.Width, thickness)
        };

        drawingContext.DrawRectangle(_fill, _outline, rect);
    }
}