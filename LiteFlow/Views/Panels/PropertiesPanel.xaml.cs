using System.Windows.Controls;

namespace LiteFlow.Views.Panels;

/// <summary>
/// O painel de propriedades: a nota da evidência selecionada em cima, os dados do
/// relatório embaixo, e o bloco de exportação no fim.
///
/// <b>A ordem dos campos é fechada</b> e vem do protótipo validado — prefixo, ID,
/// caso de teste, executor, data, comentários, layout, colunas, template, formatos,
/// e por fim Pré-visualizar e Exportar. Mexer nela é decisão de produto, não de
/// implementação.
///
/// É um <see cref="UserControl"/> próprio pelo mesmo motivo dos outros dois
/// painéis: as docas hospedam <c>FrameworkElement</c> arbitrário.
/// </summary>
public partial class PropertiesPanel : UserControl
{
    public PropertiesPanel()
    {
        InitializeComponent();
    }
}