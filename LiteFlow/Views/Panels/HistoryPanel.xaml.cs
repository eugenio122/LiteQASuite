using System.Windows.Controls;

namespace LiteFlow.Views.Panels;

/// <summary>
/// O histórico de capturas: as miniaturas das evidências na ordem do relatório.
///
/// É um <see cref="UserControl"/> próprio, e não um bloco de XAML dentro da tela,
/// porque o controle de doca hospeda <c>FrameworkElement</c> arbitrário — extrair
/// agora é o que permite, depois, mover este painel entre as quatro docas sem
/// reescrever o conteúdo dele.
///
/// Sem code-behind: o <c>DataContext</c> é herdado da tela, então tudo aqui é
/// binding para o <c>LiteFlowViewModel</c>.
///
/// <b>Falta a adaptação à doca</b> (miniaturas empilhadas nas laterais, lado a
/// lado no topo e na base): ela troca o <c>ItemsPanel</c> da lista, e chega junto
/// das docas — sem elas não há o que adaptar.
/// </summary>
public partial class HistoryPanel : UserControl
{
    public HistoryPanel()
    {
        InitializeComponent();
    }
}