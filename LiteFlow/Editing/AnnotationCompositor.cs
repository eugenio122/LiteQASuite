using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// Onde a anotação deixa de ser objeto e vira pixel: achata o print e as anotações
/// numa imagem só.
///
/// <b>Acontece em dois momentos, e em nenhum outro.</b> Na miniatura do histórico,
/// para a linha do tempo mostrar a seta que você desenhou, e na exportação, para
/// ela aparecer no relatório. O <c>.lflow</c> nunca recebe imagem achatada — lá a
/// anotação continua sendo objeto, que é o que permite reabrir o cenário de ontem e
/// arrastar a seta que ficou no campo errado.
///
/// <b>Isto roda na thread de interface.</b> Não por descuido: o
/// <see cref="RenderTargetBitmap"/> depende da infraestrutura de renderização do
/// WPF, que em thread de pool — sem apartamento STA e sem Dispatcher — não é
/// terreno documentado. A parte realmente demorada é a codificação do PNG, e essa
/// sim vai para segundo plano: <see cref="EncodePng"/> recebe imagem congelada e
/// pode ser chamada de qualquer thread. Quem exporta intercala as duas, uma
/// evidência por vez, e a tela continua respondendo.
/// </summary>
public static class AnnotationCompositor
{
    /// <summary>
    /// O print com as anotações gravadas por cima, em tamanho real.
    ///
    /// Devolve a própria imagem quando não há anotação — que é o caso da maioria
    /// das evidências, e o caminho em que nada é alocado.
    /// </summary>
    public static BitmapSource Compose(BitmapSource image, IReadOnlyList<Annotation> annotations)
    {
        if (annotations.Count == 0) return image;

        var width = image.PixelWidth;
        var height = image.PixelHeight;
        if (width <= 0 || height <= 0) return image;

        var visual = new DrawingVisual();

        using (var context = visual.RenderOpen())
        {
            // Desenhar num Rect do tamanho em pixels normaliza de uma vez a
            // resolução declarada no PNG: um print gravado a 120 DPI não sai
            // esticado só porque o arquivo diz outra coisa.
            context.DrawImage(image, new Rect(0, 0, width, height));

            // A anotação que escapou da imagem — por um corte, ou por um arrasto
            // para fora — não apareceria no relatório. Recortar aqui faz a tela e o
            // arquivo concordarem sobre isso.
            context.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            AnnotationRenderer.DrawAll(context, annotations);
            context.Pop();
        }

        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();

        return rendered;
    }

    /// <summary>
    /// A mesma coisa para a miniatura do histórico, que já vem decodificada
    /// pequena: as anotações são reduzidas pelo mesmo fator em vez de desenhadas em
    /// tamanho real e depois encolhidas.
    ///
    /// O custo é o de uma superfície de 160 pixels — desprezível, e é o que permite
    /// refazer a miniatura a cada traço confirmado.
    /// </summary>
    /// <param name="thumbnail">A miniatura do print, sem anotação.</param>
    /// <param name="scale">Largura da miniatura dividida pela largura real do print.</param>
    public static BitmapSource ComposeOver(
        BitmapSource thumbnail,
        IReadOnlyList<Annotation> annotations,
        double scale)
    {
        if (annotations.Count == 0 || scale <= 0) return thumbnail;

        var width = thumbnail.PixelWidth;
        var height = thumbnail.PixelHeight;
        if (width <= 0 || height <= 0) return thumbnail;

        var visual = new DrawingVisual();

        using (var context = visual.RenderOpen())
        {
            context.DrawImage(thumbnail, new Rect(0, 0, width, height));

            context.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            context.PushTransform(new ScaleTransform(scale, scale));
            AnnotationRenderer.DrawAll(context, annotations);
            context.Pop();
            context.Pop();
        }

        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();

        return rendered;
    }

    /// <summary>
    /// Codifica em PNG. Pode ser chamada de qualquer thread desde que a imagem
    /// esteja congelada — é para isso que <see cref="Compose"/> congela a saída.
    /// </summary>
    public static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}