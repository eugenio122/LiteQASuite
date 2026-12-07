using System;
using System.IO;
using LiteFlow.Export;

namespace LiteFlow.Preview;

/// <summary>
/// Monta o relatório num arquivo temporário para a pré-visualização olhar.
///
/// <b>Reaproveita o motor de exportação inteiro.</b> É a razão de ser desta
/// escolha de design: o que o WebView2 mostra é o PDF que o botão Exportar
/// geraria, byte por byte. Não existe um segundo renderizador para divergir — a
/// quebra de página que você vê é a que vai sair.
///
/// <b>O temporário fica fora da pasta do cenário</b>, para o relatório de
/// rascunho não aparecer na árvore do Workspace ao lado dos relatórios de verdade.
/// </summary>
public static class ReportPreviewService
{
    /// <summary>
    /// Gera o PDF e devolve o caminho. Roda fora da thread de interface — leva
    /// segundos num cenário com muitos prints.
    ///
    /// Lança <see cref="InvalidOperationException"/> quando não há Word nem
    /// LibreOffice na máquina: é o <c>ConvertDocxToPdf</c> avisando, e quem chama
    /// trata oferecendo o <c>.docx</c>.
    /// </summary>
    public static string BuildPdf(PreviewRequest request)
    {
        var path = TempPath(".pdf");

        ExportService.ExportToPdf(
            path,
            request.TemplatePath,
            ExportService.BuildTags(request.Document),
            request.Items,
            request.Document.ReportLayout,
            request.Document.MobileColumns);

        return path;
    }

    /// <summary>
    /// Gera só o <c>.docx</c>. É o caminho de saída quando o PDF não pode ser
    /// produzido: sem conversor instalado, o documento em si continua perfeitamente
    /// gerável, e abri-lo no Word é melhor do que não mostrar nada.
    /// </summary>
    public static string BuildDocx(PreviewRequest request)
    {
        var path = TempPath(".docx");

        ExportService.ExportToWord(
            path,
            request.TemplatePath,
            ExportService.BuildTags(request.Document),
            request.Items,
            request.Document.ReportLayout,
            request.Document.MobileColumns);

        return path;
    }

    /// <summary>
    /// Apaga o temporário. Best-effort: o WebView2 segura o arquivo enquanto a
    /// página está carregada, então quem chama solta o controle antes — e se ainda
    /// assim falhar, o Windows limpa a pasta temporária depois.
    /// </summary>
    public static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;

        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"LiteFlowPreview_{Guid.NewGuid():N}{extension}");
}