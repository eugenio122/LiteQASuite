using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using LiteFlow.Editing;

namespace LiteFlow.Views;

/// <summary>
/// Transforma o <c>#AARRGGBB</c> da paleta num pincel, para o quadradinho de cor
/// da barra de ferramentas.
///
/// <b>O WPF converteria a string sozinho</b> — um binding de <c>string</c> para
/// uma propriedade <c>Brush</c> passa pelo <c>BrushConverter</c>. O conversor
/// explícito existe por dois motivos: o <c>BrushConverter</c> <b>lança</b> diante
/// de uma string inválida, e a paleta é a mesma lista que alimenta o arquivo, onde
/// uma cor estranha nunca pode derrubar a tela; e assim existe um lugar só no
/// módulo que sabe ler essa string — o <see cref="AnnotationRenderer.ParseColor"/>,
/// que é o mesmo que o desenho usa.
/// </summary>
public sealed class ColorHexConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var brush = new SolidColorBrush(AnnotationRenderer.ParseColor(value as string));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException("A paleta é só leitura; quem escolhe a cor é o Command do botão.");
}