using System;
using System.Globalization;
using System.Windows.Data;

namespace LiteFlow.Views;

/// <summary>
/// Diz se a ferramenta ativa é a deste botão, para a barra marcar qual está em uso.
///
/// <b>Existe para não repetir oito vezes o mesmo gatilho em XAML.</b> Um
/// <c>DataTrigger</c> compara com um valor literal, então marcar o botão ativo sem
/// isto exigiria um <c>Style</c> por ferramenta — oito blocos quase idênticos, e o
/// nono seria o que ficasse diferente. Com este conversor existe um
/// <c>ToolButton</c> só, e cada botão se identifica pelo seu <c>Tag</c>.
///
/// Recebe dois valores: a ferramenta ativa do ViewModel e o <c>Tag</c> do botão.
/// Compara pelo nome, que é o que o XAML tem para oferecer.
/// </summary>
public sealed class ToolMatchConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2) return false;
        if (values[0] is null || values[1] is null) return false;

        var active = values[0].ToString();
        var own = values[1].ToString();

        return string.Equals(active, own, StringComparison.OrdinalIgnoreCase);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException("O estado do botão vem do ViewModel; o clique vai pelo Command.");
}