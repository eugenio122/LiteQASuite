using System.Collections.Generic;
using LiteFlow.Export;
using LiteFlow.Models;

namespace LiteFlow.Preview;

/// <summary>
/// Tudo que a pré-visualização precisa para montar o relatório, numa fotografia
/// tirada na thread de interface antes de a geração começar.
///
/// <b>É uma fotografia de propósito.</b> A geração roda em segundo plano e leva
/// segundos; enquanto isso o usuário continua digitando notas e capturando. Passar
/// o documento vivo faria o motor de exportação percorrer uma lista que está sendo
/// alterada — o mesmo motivo pelo qual o autosave grava sobre um <c>Clone()</c>.
/// </summary>
/// <param name="Title">O que aparece no cabeçalho da janela, ex.: "PED-1042".</param>
/// <param name="Document">Cópia do documento: tags, layout e colunas saem daqui.</param>
/// <param name="Items">As evidências, na ordem da linha do tempo.</param>
/// <param name="TemplatePath">O template resolvido, ou vazio para documento em branco.</param>
public sealed record PreviewRequest(
    string Title,
    ScenarioDocument Document,
    IReadOnlyList<ExportEvidence> Items,
    string TemplatePath);