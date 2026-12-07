using System;
using System.Windows;
using LiteFlow.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace LiteFlow.Views;

/// <summary>
/// A janela de pré-visualização do relatório: mostra o <b>PDF de verdade</b> no
/// visualizador do Edge, hospedado num WebView2.
///
/// <b>Por que isto e não uma página desenhada em WPF.</b> Qualquer página montada
/// por nós seria um segundo renderizador, e a paginação do WPF nunca bate com a do
/// Word — o preview acabaria mentindo exatamente sobre a coisa que se quer
/// conferir, que é onde cada imagem cai na página. Aqui o que está na tela é o
/// arquivo que o botão Exportar geraria.
///
/// De brinde, a trilha de páginas, o zoom, o ajustar à largura e a busca vêm
/// prontos do próprio visualizador — eram a parte cara de fazer à mão.
/// </summary>
public partial class ReportPreviewWindow : Window
{
    private ReportPreviewViewModel? _viewModel;

    public ReportPreviewWindow()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReportPreviewViewModel viewModel) return;

        _viewModel = viewModel;
        _viewModel.PdfReady += OnPdfReady;
        _viewModel.RequestClose += OnRequestClose;

        await _viewModel.GenerateAsync();
    }

    private async void OnPdfReady(string pdfPath)
    {
        try
        {
            await Browser.EnsureCoreWebView2Async();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            // O runtime do WebView2 já vem no Windows 11 e no 10 atualizado, mas
            // não é garantido. Avisar é melhor do que uma janela em branco.
            MessageBox.Show(
                this,
                "O componente WebView2 não está instalado nesta máquina, então a " +
                "pré-visualização não pode ser exibida. O relatório continua " +
                "podendo ser exportado normalmente.",
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            Close();
            return;
        }
        catch (Exception)
        {
            Close();
            return;
        }

        var settings = Browser.CoreWebView2.Settings;

        // O pedido: a visualização do Ctrl+P do navegador, sem Imprimir e sem
        // Salvar. HiddenPdfToolbarItems esconde itens específicos — Bookmarks fica,
        // e é ele que desenha a trilha de páginas.
        settings.HiddenPdfToolbarItems =
            CoreWebView2PdfToolbarItems.Save |
            CoreWebView2PdfToolbarItems.SaveAs |
            CoreWebView2PdfToolbarItems.Print;

        // A propriedade acima esconde só os ícones da barra. O menu de contexto e o
        // Ctrl+P continuariam imprimindo e salvando — sem estas duas linhas, o
        // botão some e o atalho funciona, que é pior do que não ter escondido nada.
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;

        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = true;

        Browser.CoreWebView2.Navigate(new Uri(pdfPath).AbsoluteUri);
    }

    private void OnRequestClose(bool export)
    {
        DialogResult = export;
        Close();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PdfReady -= OnPdfReady;
            _viewModel.RequestClose -= OnRequestClose;
        }

        // A ordem importa: soltar o WebView2 antes de apagar o temporário. Enquanto
        // a página está carregada, o arquivo fica preso e o delete falha calado.
        Browser.Dispose();
        _viewModel?.Cleanup();
    }
}