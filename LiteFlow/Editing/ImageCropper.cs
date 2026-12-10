using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LiteFlow.Editing;

/// <summary>
/// O corte da imagem base.
///
/// <b>Usa <see cref="CroppedBitmap"/>, que não copia pixel.</b> É uma vista sobre a
/// imagem de origem: o recorte custa quase nada, e o trabalho de verdade acontece
/// uma vez, na codificação do PNG. Passar por um
/// <see cref="System.Windows.Media.DrawingVisual"/> aqui seria redesenhar a
/// imagem inteira para jogar fora as bordas.
///
/// <b>Corte é destrutivo, por decisão.</b> O print cortado é o print — não existe
/// uma "moldura de exibição" guardada no <c>.lflow</c> ao lado da imagem original.
/// O que existe é o histórico do editor: cortar grava um PNG novo no cache de
/// sessão e deixa o anterior onde está, então Ctrl+Z devolve a imagem inteira
/// enquanto o cenário estiver aberto. Fechado o cenário, o corte é definitivo.
/// </summary>
public static class ImageCropper
{
    /// <summary>
    /// Recorta <paramref name="rect"/> (em pixels da imagem) de
    /// <paramref name="source"/>. O retângulo é aparado aos limites da imagem, e
    /// nunca sai com lado zero — um recorte vazio não é uma imagem.
    /// </summary>
    public static BitmapSource Crop(BitmapSource source, Rect rect)
    {
        var maxWidth = source.PixelWidth;
        var maxHeight = source.PixelHeight;

        var x = (int)Math.Round(rect.X);
        var y = (int)Math.Round(rect.Y);
        var width = (int)Math.Round(rect.Width);
        var height = (int)Math.Round(rect.Height);

        x = Math.Clamp(x, 0, Math.Max(0, maxWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, maxHeight - 1));

        width = Math.Clamp(width, 1, maxWidth - x);
        height = Math.Clamp(height, 1, maxHeight - y);

        var cropped = new CroppedBitmap(source, new Int32Rect(x, y, width, height));
        cropped.Freeze();

        return cropped;
    }

    /// <summary>
    /// O retângulo que o corte vai usar de fato, já aparado. Quem chama precisa
    /// dele para deslocar as coordenadas das anotações pelo <b>mesmo</b> valor que
    /// a imagem andou — se os dois divergirem por um pixel de arredondamento, toda
    /// anotação do cenário desliza a cada corte.
    /// </summary>
    public static Rect Clamp(Rect rect, int imageWidth, int imageHeight)
    {
        var x = Math.Clamp(Math.Round(rect.X), 0, Math.Max(0, imageWidth - 1));
        var y = Math.Clamp(Math.Round(rect.Y), 0, Math.Max(0, imageHeight - 1));

        var width = Math.Clamp(Math.Round(rect.Width), 1, imageWidth - x);
        var height = Math.Clamp(Math.Round(rect.Height), 1, imageHeight - y);

        return new Rect(x, y, width, height);
    }
}