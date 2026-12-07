using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiteFlow.Scenario;

/// <summary>
/// Produz os PNGs das evidências que <b>não</b> vêm do LiteShot: a imagem colada
/// da área de transferência e a tela em branco.
///
/// As duas existiam no LiteFlow 1.x e voltaram no protótipo. Servem a casos reais:
/// colar um print tirado por outra ferramenta (ou mandado por alguém), e usar uma
/// folha branca como separador ou capa de um bloco de evidências.
///
/// <b>Tudo em WPF imaging</b>, como o resto do módulo — nada de
/// <c>System.Drawing</c>. O que sai daqui é <c>byte[]</c> de PNG, o mesmo tipo que
/// o <c>CaptureCompletedEvent</c> entrega, então as três origens de evidência
/// entram no cenário pelo mesmo caminho.
/// </summary>
public static class EvidenceImage
{
    /// <summary>Largura e altura da tela em branco. É a proporção 4:3 do 1.x.</summary>
    private const int BlankWidth = 1024;
    private const int BlankHeight = 768;

    /// <summary>
    /// A imagem da área de transferência como PNG, ou <c>null</c> quando não há
    /// imagem lá (ou quando o Windows recusa o acesso, o que acontece quando outro
    /// programa está segurando a área de transferência naquele instante).
    /// </summary>
    public static byte[]? FromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsImage()) return null;

            var image = Clipboard.GetImage();
            return image is null ? null : Encode(image);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Uma folha branca, para servir de separador ou capa.</summary>
    public static byte[] CreateBlank()
    {
        var visual = new DrawingVisual();

        using (var context = visual.RenderOpen())
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, BlankWidth, BlankHeight));

        var target = new RenderTargetBitmap(BlankWidth, BlankHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();

        return Encode(target);
    }

    /// <summary>Codifica qualquer <see cref="BitmapSource"/> em PNG.</summary>
    public static byte[] Encode(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}