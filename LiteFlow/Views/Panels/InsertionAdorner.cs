using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace LiteFlow.Views.Panels;

/// <summary>
/// A linha que mostra onde a evidência arrastada vai cair.
///
/// <b>É um <see cref="Adorner"/>, e não um elemento no template do item.</b> O
/// adorno vive numa camada por cima da lista: aparece e some sem disparar layout,
/// sem empurrar as miniaturas um pixel para o lado e sem precisar de uma
/// propriedade "sou o alvo" em cada item. Um indicador dentro do template custaria
/// uma propriedade anexada, um gatilho de estilo e um recálculo de layout a cada
/// movimento do mouse — durante um arrasto, dezenas de vezes por segundo.
///
/// Desenha na borda do item sob o cursor: em cima, se a evidência vai entrar antes
/// dele; embaixo, se depois. As pontinhas nas extremidades existem porque uma linha
/// de dois pixels, sozinha, some sobre uma miniatura clara.
/// </summary>
public sealed class InsertionAdorner : Adorner
{
    /// <summary>Espessura da linha, em pixels de tela.</summary>
    private const double LineThickness = 2;

    /// <summary>Metade da altura da pontinha triangular.</summary>
    private const double CapSize = 4;

    private readonly bool _isHorizontalList;
    private readonly bool _after;
    private readonly Pen _pen;
    private readonly Brush _fill;

    /// <param name="isHorizontalList">
    /// As miniaturas estão lado a lado em vez de empilhadas. Hoje a lista é sempre
    /// vertical, mas o histórico vai mudar de orientação nas docas de cima e de
    /// baixo — tratar os dois casos agora é mais barato do que voltar aqui depois.
    /// </param>
    /// <param name="after">A evidência entra depois do item adornado.</param>
    public InsertionAdorner(UIElement adornedElement, bool isHorizontalList, bool after, Brush brush)
        : base(adornedElement)
    {
        // O adorno não pode interceptar o arrasto que o desenhou.
        IsHitTestVisible = false;

        _isHorizontalList = isHorizontalList;
        _after = after;

        _fill = brush;

        _pen = new Pen(brush, LineThickness);
        _pen.Freeze();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var size = AdornedElement.RenderSize;

        Point start;
        Point end;

        if (_isHorizontalList)
        {
            var x = _after ? size.Width : 0;
            start = new Point(x, 0);
            end = new Point(x, size.Height);
        }
        else
        {
            var y = _after ? size.Height : 0;
            start = new Point(0, y);
            end = new Point(size.Width, y);
        }

        drawingContext.DrawLine(_pen, start, end);

        DrawCap(drawingContext, start, toward: true);
        DrawCap(drawingContext, end, toward: false);
    }

    /// <summary>Um triângulo apontando para dentro da linha, em cada ponta.</summary>
    private void DrawCap(DrawingContext drawingContext, Point at, bool toward)
    {
        var direction = toward ? 1 : -1;

        var geometry = new StreamGeometry();

        using (var figure = geometry.Open())
        {
            figure.BeginFigure(at, true, true);

            if (_isHorizontalList)
            {
                figure.LineTo(new Point(at.X - CapSize, at.Y + CapSize * direction), true, false);
                figure.LineTo(new Point(at.X + CapSize, at.Y + CapSize * direction), true, false);
            }
            else
            {
                figure.LineTo(new Point(at.X + CapSize * direction, at.Y - CapSize), true, false);
                figure.LineTo(new Point(at.X + CapSize * direction, at.Y + CapSize), true, false);
            }
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(_fill, null, geometry);
    }
}