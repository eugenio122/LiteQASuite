using System;
using System.Collections.Generic;
using System.Windows;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// A matemática das anotações: o <b>único</b> lugar que sabe que
/// <see cref="Annotation.Points"/> é uma lista plana de pares. Tudo o mais — o
/// renderizador, o editor, a superfície de desenho — fala em
/// <see cref="Point"/> e deixa a tradução aqui.
///
/// Aqui também moram o acerto do mouse e as alças, que são a parte cara da metade
/// "editar o que já foi desenhado": saber que aquele clique, a nove pixels de
/// distância, era na seta e não no retângulo atrás dela.
///
/// <b>Tudo em pixels da imagem.</b> A tolerância chega já convertida por quem
/// chama, porque é ela que depende do zoom: a seis pixels de tela, numa imagem
/// exibida a 30%, correspondem vinte pixels de imagem.
/// </summary>
public static class AnnotationGeometry
{
    /// <summary>Menor lado que um retângulo de anotação pode ter, em pixels da imagem.</summary>
    private const double MinimumSide = 2;

    // --------------------------------------------------------- lista plana

    /// <summary>Quantos pontos — não quantos <c>double</c>.</summary>
    public static int PointCount(Annotation annotation) => annotation.Points.Count / 2;

    public static Point Get(Annotation annotation, int index)
    {
        var offset = index * 2;

        return offset + 1 < annotation.Points.Count
            ? new Point(annotation.Points[offset], annotation.Points[offset + 1])
            : new Point();
    }

    public static void Set(Annotation annotation, int index, Point point)
    {
        var offset = index * 2;
        if (offset + 1 >= annotation.Points.Count) return;

        annotation.Points[offset] = point.X;
        annotation.Points[offset + 1] = point.Y;
    }

    public static void Add(Annotation annotation, Point point)
    {
        annotation.Points.Add(point.X);
        annotation.Points.Add(point.Y);
    }

    public static List<Point> All(Annotation annotation)
    {
        var count = PointCount(annotation);
        var points = new List<Point>(count);

        for (var i = 0; i < count; i++)
            points.Add(Get(annotation, i));

        return points;
    }

    /// <summary>
    /// Os dois pontos de linha, seta e forma. <c>false</c> quando a anotação ainda
    /// não tem os dois — acontece no primeiro quadro de um arrasto.
    /// </summary>
    public static bool TryGetSegment(Annotation annotation, out Point start, out Point end)
    {
        if (PointCount(annotation) < 2)
        {
            start = default;
            end = default;
            return false;
        }

        start = Get(annotation, 0);
        end = Get(annotation, 1);
        return true;
    }

    /// <summary>Retângulo entre dois pontos, qualquer que seja a ordem do arrasto.</summary>
    public static Rect Normalize(Point a, Point b) => new(
        Math.Min(a.X, b.X),
        Math.Min(a.Y, b.Y),
        Math.Abs(b.X - a.X),
        Math.Abs(b.Y - a.Y));

    // ------------------------------------------------------------- limites

    /// <summary>
    /// A caixa que envolve a anotação. Vazia quando ela ainda não tem ponto
    /// nenhum — quem desenha a moldura de seleção precisa checar.
    /// </summary>
    public static Rect Bounds(Annotation annotation)
    {
        if (PointCount(annotation) == 0) return Rect.Empty;

        if (annotation.Kind == AnnotationKind.Text)
            return new Rect(Get(annotation, 0), AnnotationRenderer.MeasureText(annotation));

        var points = All(annotation);

        var minX = points[0].X;
        var minY = points[0].Y;
        var maxX = minX;
        var maxY = minY;

        for (var i = 1; i < points.Count; i++)
        {
            minX = Math.Min(minX, points[i].X);
            minY = Math.Min(minY, points[i].Y);
            maxX = Math.Max(maxX, points[i].X);
            maxY = Math.Max(maxY, points[i].Y);
        }

        return new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
    }

    // ---------------------------------------------------------- acerto

    /// <summary>
    /// O ponto cai nesta anotação?
    ///
    /// <b>Forma é testada pela borda, não pelo interior</b>, porque o retângulo é
    /// vazado: clicar no meio de uma moldura que cerca um campo da tela deve
    /// selecionar o que estiver atrás dela, não a moldura. Em moldura pequena a
    /// faixa da borda cobre o interior inteiro de qualquer jeito, e aí o
    /// comportamento coincide com o intuitivo.
    /// </summary>
    public static bool HitTest(Annotation annotation, Point point, double tolerance)
    {
        switch (annotation.Kind)
        {
            case AnnotationKind.Text:
                {
                    var bounds = Bounds(annotation);
                    if (bounds.IsEmpty) return false;

                    bounds.Inflate(tolerance, tolerance);
                    return bounds.Contains(point);
                }

            case AnnotationKind.Shape:
                {
                    if (!TryGetSegment(annotation, out var start, out var end)) return false;

                    var rect = Normalize(start, end);
                    var band = AnnotationRenderer.EffectiveThickness(annotation) / 2 + tolerance;

                    var outer = rect;
                    outer.Inflate(band, band);
                    if (!outer.Contains(point)) return false;

                    var inner = rect;
                    inner.Inflate(-band, -band);

                    // Inflate com valor negativo maior que o lado devolve retângulo
                    // vazio — é o caso da moldura pequena, e aí o interior também conta.
                    return inner.IsEmpty || !inner.Contains(point);
                }

            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
                {
                    if (!TryGetSegment(annotation, out var start, out var end)) return false;

                    var reach = AnnotationRenderer.EffectiveThickness(annotation) / 2 + tolerance;
                    return DistanceToSegment(point, start, end) <= reach;
                }

            case AnnotationKind.Pen:
            case AnnotationKind.Highlight:
                {
                    var points = All(annotation);
                    if (points.Count == 0) return false;

                    var reach = AnnotationRenderer.EffectiveThickness(annotation) / 2 + tolerance;

                    if (points.Count == 1)
                        return (point - points[0]).Length <= reach;

                    for (var i = 1; i < points.Count; i++)
                    {
                        if (DistanceToSegment(point, points[i - 1], points[i]) <= reach) return true;
                    }

                    return false;
                }

            default:
                return false;
        }
    }

    private static double DistanceToSegment(Point point, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;

        if (lengthSquared < 1e-9) return (point - a).Length;

        // Projeção do ponto no segmento, presa entre as duas pontas.
        var t = ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / lengthSquared;
        t = Math.Clamp(t, 0, 1);

        return (point - new Point(a.X + t * dx, a.Y + t * dy)).Length;
    }

    // ------------------------------------------------------------- alças

    /// <summary>Quais alças esta anotação oferece. Ver <see cref="EditorHandle"/>.</summary>
    public static EditorHandle[] HandlesFor(Annotation annotation) =>
        annotation.Kind is AnnotationKind.Line or AnnotationKind.Arrow
            ? new[] { EditorHandle.Start, EditorHandle.End }
            : new[] { EditorHandle.TopLeft, EditorHandle.TopRight, EditorHandle.BottomRight, EditorHandle.BottomLeft };

    public static Point HandlePosition(Annotation annotation, EditorHandle handle)
    {
        if (handle is EditorHandle.Start) return Get(annotation, 0);
        if (handle is EditorHandle.End) return Get(annotation, 1);

        var bounds = Bounds(annotation);
        if (bounds.IsEmpty) return Get(annotation, 0);

        return handle switch
        {
            EditorHandle.TopLeft => bounds.TopLeft,
            EditorHandle.TopRight => bounds.TopRight,
            EditorHandle.BottomRight => bounds.BottomRight,
            EditorHandle.BottomLeft => bounds.BottomLeft,
            _ => bounds.TopLeft
        };
    }

    /// <summary>A alça sob o ponto, ou <see cref="EditorHandle.None"/>.</summary>
    public static EditorHandle HandleAt(Annotation annotation, Point point, double tolerance)
    {
        // A alça pega um pouco além do quadradinho desenhado: mirar em oito pixels
        // de tela com o mouse é desconfortável, e errar a alça move a anotação
        // inteira, que é justamente o gesto errado.
        var reach = Math.Max(tolerance, 1) * 1.5;

        foreach (var handle in HandlesFor(annotation))
        {
            if ((point - HandlePosition(annotation, handle)).Length <= reach) return handle;
        }

        return EditorHandle.None;
    }

    // -------------------------------------------------------- transformações

    public static void Move(Annotation annotation, Vector delta)
    {
        var count = PointCount(annotation);

        for (var i = 0; i < count; i++)
            Set(annotation, i, Get(annotation, i) + delta);
    }

    public static void Offset(IReadOnlyList<Annotation> annotations, double dx, double dy)
    {
        var delta = new Vector(dx, dy);

        for (var i = 0; i < annotations.Count; i++)
            Move(annotations[i], delta);
    }

    /// <summary>
    /// Arrasta uma alça até <paramref name="to"/>. Ponta de linha/seta vira
    /// atribuição direta; canto vira um retângulo novo, e o conteúdo é remapeado
    /// para ele.
    /// </summary>
    public static void DragHandle(Annotation annotation, EditorHandle handle, Point to)
    {
        switch (handle)
        {
            case EditorHandle.Start:
                Set(annotation, 0, to);
                return;

            case EditorHandle.End:
                Set(annotation, 1, to);
                return;

            case EditorHandle.None:
                return;
        }

        var from = Bounds(annotation);
        if (from.IsEmpty) return;

        // O canto oposto é o que fica parado — é o que faz o gesto parecer natural.
        var anchor = handle switch
        {
            EditorHandle.TopLeft => from.BottomRight,
            EditorHandle.TopRight => from.BottomLeft,
            EditorHandle.BottomRight => from.TopLeft,
            EditorHandle.BottomLeft => from.TopRight,
            _ => from.TopLeft
        };

        var target = Normalize(anchor, to);

        if (target.Width < MinimumSide) target.Width = MinimumSide;
        if (target.Height < MinimumSide) target.Height = MinimumSide;

        ApplyRect(annotation, from, target);
    }

    /// <summary>
    /// Remapeia a anotação de um retângulo para outro. Cada ferramenta tem a sua
    /// leitura do que "redimensionar" significa:
    ///
    /// <list type="bullet">
    /// <item><b>Forma</b>: os dois pontos passam a ser os cantos do novo retângulo.</item>
    /// <item><b>Caneta e marcador</b>: cada ponto do traço é escalado — o rabisco
    /// mantém o desenho e muda de tamanho.</item>
    /// <item><b>Texto</b>: a âncora vai para o canto e o corpo da fonte acompanha a
    /// altura. Escalar largura e altura em separado não existe em texto; a altura é
    /// que manda, porque é ela que corresponde ao corpo.</item>
    /// </list>
    /// </summary>
    private static void ApplyRect(Annotation annotation, Rect from, Rect to)
    {
        if (annotation.Kind == AnnotationKind.Shape)
        {
            Set(annotation, 0, to.TopLeft);
            Set(annotation, 1, to.BottomRight);
            return;
        }

        if (annotation.Kind == AnnotationKind.Text)
        {
            var ratio = to.Height / Math.Max(from.Height, 1e-6);

            Set(annotation, 0, to.TopLeft);
            annotation.FontSize = Math.Clamp(annotation.FontSize * ratio, 4, 2000);
            return;
        }

        var scaleX = to.Width / Math.Max(from.Width, 1e-6);
        var scaleY = to.Height / Math.Max(from.Height, 1e-6);

        var count = PointCount(annotation);

        for (var i = 0; i < count; i++)
        {
            var point = Get(annotation, i);

            Set(annotation, i, new Point(
                to.X + (point.X - from.X) * scaleX,
                to.Y + (point.Y - from.Y) * scaleY));
        }
    }
}