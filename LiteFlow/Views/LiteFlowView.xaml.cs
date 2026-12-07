using System.Windows;
using System.Windows.Controls;

namespace LiteFlow.Views;

/// <summary>
/// A tela do LiteFlow: barra de ferramentas em cima, os três painéis em volta do
/// canvas, footer com o caminho do cenário.
///
/// O conteúdo dos painéis mora em <c>Views/Panels/</c>, em <c>UserControl</c>
/// próprios. Esta tela só os posiciona — hoje num <c>Grid</c> de três colunas,
/// depois no container de docas, que hospeda <c>FrameworkElement</c> arbitrário.
/// </summary>
public partial class LiteFlowView : UserControl
{
    public LiteFlowView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Fecha a paleta depois de escolher a cor. O <c>Command</c> do botão grava a
    /// escolha; quem fecha o popup é a tela, porque o estado dele é da tela.
    /// </summary>
    private void OnPenColorPicked(object sender, RoutedEventArgs e) => ColorToggle.IsChecked = false;
}