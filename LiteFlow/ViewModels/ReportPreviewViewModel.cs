using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Input;
using LiteFlow.Preview;
using LiteQASuite.Core.Localization;
using LiteQASuite.Core.Mvvm;

namespace LiteFlow.ViewModels;

/// <summary>
/// O estado da janela de pré-visualização: gerando, pronta, ou falhou.
///
/// <b>Os três estados são visíveis de propósito.</b> Montar o relatório leva
/// segundos num cenário com vinte prints — é o DOCX sendo construído e o Word
/// convertendo. Sem um estado de "gerando", a janela abriria vazia e pareceria
/// travada, que é exatamente a impressão que a pré-visualização existe para evitar.
/// </summary>
public sealed class ReportPreviewViewModel : ViewModelBase
{
    private readonly IModuleStrings _strings;
    private readonly PreviewRequest _request;

    private bool _isGenerating = true;
    private bool _isReady;
    private bool _hasFailed;
    private bool _canOfferWord;
    private string _message = "";
    private string? _pdfPath;
    private string? _docxPath;

    public ReportPreviewViewModel(IModuleStrings strings, PreviewRequest request)
    {
        _strings = strings;
        _request = request;

        OpenDocxCommand = new RelayCommand(OpenDocx, () => _canOfferWord);
        ExportCommand = new RelayCommand(() => RequestClose?.Invoke(true));
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    /// <summary>
    /// Pedido de fechamento. <c>true</c> significa "fecha e exporta de verdade" —
    /// é o botão Exportar da própria janela, que evita conferir o relatório,
    /// fechar, e procurar o botão de novo.
    /// </summary>
    public event Action<bool>? RequestClose;

    /// <summary>Disparado quando o PDF está pronto. A janela leva o caminho ao WebView2.</summary>
    public event Action<string>? PdfReady;

    public ICommand OpenDocxCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand CloseCommand { get; }

    public bool IsGenerating
    {
        get => _isGenerating;
        private set => SetProperty(ref _isGenerating, value);
    }

    public bool IsReady
    {
        get => _isReady;
        private set => SetProperty(ref _isReady, value);
    }

    public bool HasFailed
    {
        get => _hasFailed;
        private set => SetProperty(ref _hasFailed, value);
    }

    /// <summary>
    /// Sem Word nem LibreOffice não há PDF — mas o <c>.docx</c> continua gerável.
    /// Quando isso acontece, a janela oferece abri-lo em vez de só dizer que não
    /// deu.
    /// </summary>
    public bool CanOfferWord
    {
        get => _canOfferWord;
        private set => SetProperty(ref _canOfferWord, value);
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string Title => _strings.GetString("Preview.Title", _request.Title);
    public string LabelGenerating => _strings.GetString("Preview.Generating");
    public string LabelExport => _strings.GetString("Export.Run");
    public string LabelClose => _strings.GetString("Preview.Close");
    public string LabelOpenDocx => _strings.GetString("Preview.OpenDocx");

    /// <summary>
    /// Monta o relatório. O trabalho pesado vai para segundo plano; só a troca de
    /// estado volta para a interface.
    /// </summary>
    public async Task GenerateAsync()
    {
        try
        {
            var path = await Task.Run(() => ReportPreviewService.BuildPdf(_request));

            _pdfPath = path;
            IsGenerating = false;
            IsReady = true;

            PdfReady?.Invoke(path);
        }
        catch (InvalidOperationException ex)
        {
            // É o ConvertDocxToPdf avisando que não achou Word nem LibreOffice.
            // O documento em si continua gerável, então o caminho honesto é
            // oferecer o .docx em vez de só dizer que não deu.
            Fail(ex.Message, offerWord: true);
        }
        catch (Exception ex)
        {
            Fail(_strings.GetString("Preview.Failed", ex.Message), offerWord: false);
        }
    }

    private void Fail(string message, bool offerWord)
    {
        IsGenerating = false;
        IsReady = false;
        HasFailed = true;
        CanOfferWord = offerWord;
        Message = message;
    }

    private void OpenDocx()
    {
        try
        {
            _docxPath = ReportPreviewService.BuildDocx(_request);
            Process.Start(new ProcessStartInfo(_docxPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CanOfferWord = false;
            Message = _strings.GetString("Preview.Failed", ex.Message);
        }
    }

    /// <summary>
    /// Apaga os temporários. Chamado pela janela <b>depois</b> de soltar o
    /// WebView2 — enquanto a página está carregada, o arquivo fica preso.
    ///
    /// O <c>.docx</c> aberto no Word é exceção: ele continua em uso e some com a
    /// limpeza do Windows, porque apagá-lo debaixo do programa que o abriu seria
    /// pior do que deixá-lo.
    /// </summary>
    public void Cleanup()
    {
        ReportPreviewService.TryDelete(_pdfPath);
        _pdfPath = null;
    }
}