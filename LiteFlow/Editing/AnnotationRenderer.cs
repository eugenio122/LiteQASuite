using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// Desenha anotações. <b>Um lugar só, dois consumidores</b>: a tela, que redesenha
/// a cada movimento do mouse, e a exportação, que rasteriza uma vez por evidência.
///
/// Ter os dois pelo mesmo código é o que garante que o relatório mostre exatamente
/// o que você viu. Um segundo renderizador — um para a tela, outro para o
/// documento — divergiria na primeira ferramenta que recebesse um ajuste, e a
/// divergência só apareceria no PDF entregue ao cliente.
///
/// <b>Trabalha sempre em pixels da imagem.</b> Quem chama empurra a transformação:
/// a tela empurra a escala do ajuste à janela, a exportação não empurra nada,
/// porque lá a superfície já tem o tamanho real do print. Nenhuma coordenada de
/// tela entra aqui.
///
/// É o par do <c>AnnotationRenderer</c> do LiteShot, de propósito — mesmo
/// vocabulário, mesmo tratamento do marcador e da ponta da seta, para que anotar
/// no overlay e anotar depois no LiteFlow produzam o mesmo traço. Os dois não
/// compartilham código porque módulo não referencia módulo; o que eles
/// compartilham é a decisão.
/// </summary>
public static class AnnotationRenderer
{
    /// <summary>Multiplicador da espessura no marcador, para o traço largo de marca-texto.</summary>
    private const double HighlightWidthFactor = 4.0;

    /// <summary>Opacidade do marcador. O mesmo 80/255 do LiteShot.</summary>
    private const byte HighlightAlpha = 80;

    /// <summary>Tamanho da ponta da seta, em múltiplos da espessura.</summary>
    private const double ArrowHeadFactor = 4.0;

    /// <summary>Cor usada quando a string do arquivo não é uma cor válida.</summary>
    private static readonly Color FallbackColor = Color.FromRgb(0xE0, 0x56, 0x56);

    /// <summary>
    /// Desenha a lista na ordem de criação — que é a ordem de empilhamento — e, por
    /// último, a anotação em andamento.
    /// </summary>
    /// <param name="inProgress">
    /// O traço que está sendo arrastado neste instante. Fica fora da lista até o
    /// botão do mouse ser solto, para que um gesto abandonado não entre no
    /// histórico nem no arquivo.
    /// </param>
    public static void DrawAll(
        DrawingContext context,
        IReadOnlyList<Annotation> annotations,
        Annotation? inProgress = null)
    {
        for (var i = 0; i < annotations.Count; i++)
            Draw(context, annotations[i]);

        if (inProgress is not null)
            Draw(context, inProgress);
    }

    public static void Draw(DrawingContext context, Annotation annotation)
    {
        switch (annotation.Kind)
        {
            case AnnotationKind.Pen:
            case AnnotationKind.Highlight:
                DrawFreehand(context, annotation);
                break;

            case AnnotationKind.Line:
                if (AnnotationGeometry.TryGetSegment(annotation, out var lineStart, out var lineEnd))
                    context.DrawLine(CreatePen(annotation), lineStart, lineEnd);
                break;

            case AnnotationKind.Arrow:
                DrawArrow(context, annotation);
                break;

            case AnnotationKind.Shape:
                if (AnnotationGeometry.TryGetSegment(annotation, out var shapeStart, out var shapeEnd))
                    context.DrawRectangle(null, CreatePen(annotation), AnnotationGeometry.Normalize(shapeStart, shapeEnd));
                break;

            case AnnotationKind.Text:
                DrawText(context, annotation);
                break;
        }
    }

    // ------------------------------------------------------------ ferramentas

    private static void DrawFreehand(DrawingContext context, Annotation annotation)
    {
        var points = AnnotationGeometry.All(annotation);
        if (points.Count == 0) return;

        // Um ponto só é um clique sem arrasto: vira um pingo, senão o traço não
        // apareceria e o usuário acharia que a ferramenta falhou.
        if (points.Count == 1)
        {
            var radius = EffectiveThickness(annotation) / 2;
            var brush = new SolidColorBrush(EffectiveColor(annotation));
            brush.Freeze();

            context.DrawEllipse(brush, null, points[0], radius, radius);
            return;
        }

        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(points[0], false, false);
            figure.PolyLineTo(points.GetRange(1, points.Count - 1), true, true);
        }

        geometry.Freeze();
        context.DrawGeometry(null, CreatePen(annotation), geometry);
    }

    private static void DrawArrow(DrawingContext context, Annotation annotation)
    {
        if (!AnnotationGeometry.TryGetSegment(annotation, out var start, out var end)) return;

        context.DrawLine(CreatePen(annotation), start, end);

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);

        if (length < 1) return;

        // Ponta como triângulo cheio, e não como duas linhas: fica sólida em
        // qualquer espessura e não abre quando a seta é curta.
        var head = annotation.Thickness * ArrowHeadFactor;
        var ux = dx / length;
        var uy = dy / length;

        var baseX = end.X - ux * head;
        var baseY = end.Y - uy * head;
        var halfWidth = head * 0.45;

        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(end, true, true);
            figure.LineTo(new Point(baseX - uy * halfWidth, baseY + ux * halfWidth), true, false);
            figure.LineTo(new Point(baseX + uy * halfWidth, baseY - ux * halfWidth), true, false);
        }

        geometry.Freeze();

        var fill = new SolidColorBrush(ParseColor(annotation.Color));
        fill.Freeze();

        context.DrawGeometry(fill, null, geometry);
    }

    /// <summary>
    /// O texto, linha por linha.
    ///
    /// <b>Desenhado uma linha de cada vez, e não num <see cref="FormattedText"/>
    /// só.</b> Entregar a string inteira ao formatador funcionaria, mas o
    /// espaçamento entre linhas passaria a ser decisão dele — e o mesmo texto
    /// precisa cair igual na tela e no PNG do relatório, com a caixa de seleção e o
    /// acerto do mouse batendo com o que se vê. Linha por linha, o passo é nosso e
    /// a conta da altura é a mesma em todo lugar.
    /// </summary>
    private static void DrawText(DrawingContext context, Annotation annotation)
    {
        if (string.IsNullOrEmpty(annotation.Text)) return;
        if (AnnotationGeometry.PointCount(annotation) == 0) return;

        var anchor = AnnotationGeometry.Get(annotation, 0);
        var lines = SplitLines(annotation.Text);
        var step = LineHeight(annotation);

        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;

            context.DrawText(BuildLine(annotation, lines[i]), new Point(anchor.X, anchor.Y + i * step));
        }
    }

    // -------------------------------------------------------------- medidas

    /// <summary>
    /// Uma linha já formatada, em pixels da imagem. Público porque a geometria
    /// precisa medir o texto para saber o tamanho da caixa — a única anotação cujos
    /// limites não saem dos pontos guardados.
    /// </summary>
    public static FormattedText BuildLine(Annotation annotation, string line)
    {
        var brush = new SolidColorBrush(ParseColor(annotation.Color));
        brush.Freeze();

        // pixelsPerDip = 1: aqui a unidade é o pixel da imagem, e quem escala para
        // a tela é a transformação empurrada por quem chama. Passar o DPI da tela
        // faria o ajuste de glifo variar conforme o monitor — e o texto gravado no
        // relatório deixaria de ser o texto que estava na tela.
        return new FormattedText(
            line ?? "",
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            BuildTypeface(annotation.FontFamily),
            Math.Max(1, annotation.FontSize),
            brush,
            1.0);
    }

    /// <summary>
    /// As linhas do texto. <b>Quebra onde o usuário quebrou</b>, e em nenhum outro
    /// lugar: não há quebra automática por largura. Uma anotação sobre um print é
    /// posicionada com a mão, e um texto que se rearranjasse sozinho conforme o
    /// tamanho da caixa sairia de cima do campo que ele explica.
    /// </summary>
    public static string[] SplitLines(string? text) =>
        (text ?? "").Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

    /// <summary>
    /// A distância entre duas linhas, em pixels da imagem. Medida numa linha de
    /// referência em vez de calculada a partir do corpo da fonte, porque a
    /// proporção entre os dois muda de família para família.
    /// </summary>
    public static double LineHeight(Annotation annotation) =>
        Math.Max(1, BuildLine(annotation, "Ag").Height);

    /// <summary>O tamanho que o texto ocupa, em pixels da imagem.</summary>
    public static Size MeasureText(Annotation annotation)
    {
        if (string.IsNullOrEmpty(annotation.Text))
        {
            // Um texto vazio ainda precisa de uma caixa agarrável: é o estado de
            // quem acabou de clicar com a ferramenta e ainda não digitou.
            var side = Math.Max(1, annotation.FontSize);
            return new Size(side, side * 1.3);
        }

        var lines = SplitLines(annotation.Text);
        var width = 0.0;

        foreach (var line in lines)
        {
            if (line.Length == 0) continue;
            width = Math.Max(width, BuildLine(annotation, line).WidthIncludingTrailingWhitespace);
        }

        return new Size(Math.Max(1, width), Math.Max(1, lines.Length * LineHeight(annotation)));
    }

    private static Typeface BuildTypeface(string family)
    {
        // SemiBold, como no LiteShot: um traço fino de texto sobre print de tela
        // some no meio da interface fotografada.
        try
        {
            return new Typeface(
                new FontFamily(string.IsNullOrWhiteSpace(family) ? "Segoe UI" : family),
                FontStyles.Normal,
                FontWeights.SemiBold,
                FontStretches.Normal);
        }
        catch (Exception)
        {
            // Fonte gravada no .lflow que não existe nesta máquina.
            return new Typeface(
                new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        }
    }

    // ---------------------------------------------------------------- traço

    private static Pen CreatePen(Annotation annotation)
    {
        var brush = new SolidColorBrush(EffectiveColor(annotation));
        brush.Freeze();

        var pen = new Pen(brush, EffectiveThickness(annotation));

        if (annotation.Kind == AnnotationKind.Highlight)
        {
            // Pontas quadradas dão ao marcador o aspecto de caneta chanfrada.
            pen.StartLineCap = PenLineCap.Square;
            pen.EndLineCap = PenLineCap.Square;
        }
        else
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }

        pen.Freeze();
        return pen;
    }

    /// <summary>
    /// O marcador é translúcido na hora de desenhar, e não no arquivo. Guardar a
    /// cor já rebaixada faria trocar a cor de um marcador selecionado rebaixar o
    /// alfa duas vezes, e o traço iria sumindo a cada ajuste.
    /// </summary>
    private static Color EffectiveColor(Annotation annotation)
    {
        var color = ParseColor(annotation.Color);

        return annotation.Kind == AnnotationKind.Highlight
            ? Color.FromArgb(HighlightAlpha, color.R, color.G, color.B)
            : color;
    }

    /// <summary>
    /// A espessura efetiva do traço, em pixels da imagem. O marcador multiplica
    /// pela mesma constante do LiteShot — é o que diferencia marca-texto de caneta
    /// grossa sem obrigar o usuário a trocar a espessura ao trocar de ferramenta.
    /// </summary>
    public static double EffectiveThickness(Annotation annotation)
    {
        var thickness = Math.Max(0.5, annotation.Thickness);

        return annotation.Kind == AnnotationKind.Highlight
            ? thickness * HighlightWidthFactor
            : thickness;
    }

    /// <summary>
    /// Converte o <c>#AARRGGBB</c> do arquivo. <b>Nunca lança</b>: um <c>.lflow</c>
    /// editado à mão não pode impedir o cenário de abrir — a anotação sai numa cor
    /// de reserva e o resto do relatório continua de pé.
    /// </summary>
    public static Color ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return FallbackColor;

        try
        {
            var converted = ColorConverter.ConvertFromString(value);
            return converted is Color color ? color : FallbackColor;
        }
        catch (Exception)
        {
            return FallbackColor;
        }
    }
}