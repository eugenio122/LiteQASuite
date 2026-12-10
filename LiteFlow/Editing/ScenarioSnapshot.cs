using System.Collections.Generic;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// Uma entrada do histórico: a linha do tempo de evidências inteira, como estava,
/// mais qual delas estava na tela.
///
/// <b>Isto substituiu o retrato por evidência</b> (<c>EditorSnapshot</c>). A troca
/// veio do pedido de o Ctrl+Z também desfazer a exclusão de uma evidência: com duas
/// pilhas, a mesma tecla faria coisas diferentes conforme o foco, que é o tipo de
/// detalhe que irrita quando se erra. Com uma linha do tempo só, Ctrl+Z desfaz a
/// última coisa que você fez, seja um traço, um corte ou uma exclusão.
///
/// <b>Guardar a lista inteira é barato porque <see cref="EvidenceStep"/> não carrega
/// pixel.</b> Ele tem o id, a nota, duas marcas, as anotações e o caminho do PNG no
/// cache — alguns kilobytes para um cenário de quarenta evidências. É a mesma
/// propriedade que já fazia o autosave gravar sobre um <c>Clone()</c> sem custo.
///
/// <b>A imagem da evidência excluída continua no cache.</b> Excluir tira o passo da
/// lista e não toca no arquivo; desfazer devolve o objeto, e o PNG está lá. Por
/// isso qualquer operação que <i>esvazie</i> o cache — trocar de cenário, abrir
/// outro, recomeçar — tem que zerar o histórico junto, ou sobrariam retratos
/// apontando para arquivos que não existem mais.
/// </summary>
public sealed class ScenarioSnapshot
{
    public ScenarioSnapshot(IReadOnlyList<EvidenceStep> steps, string selectedStepId)
    {
        SelectedStepId = selectedStepId ?? "";
        Steps = new List<EvidenceStep>(steps.Count);

        // Cópia profunda: o retrato não pode compartilhar objeto com a lista viva,
        // senão o próximo traço reescreveria o passado.
        foreach (var step in steps)
            Steps.Add(step.Clone());
    }

    /// <summary>As evidências como estavam, na ordem, já clonadas.</summary>
    public List<EvidenceStep> Steps { get; }

    /// <summary>
    /// Qual evidência estava selecionada <b>no momento da alteração</b>. Desfazer
    /// volta para ela: desfazer um traço feito na evidência 3 enquanto você está na
    /// 7 precisa mostrar a 3, ou você desfaz às cegas.
    /// </summary>
    public string SelectedStepId { get; }
}