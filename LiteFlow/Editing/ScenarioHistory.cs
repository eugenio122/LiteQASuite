using System;
using System.Collections.Generic;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// O desfazer e o refazer do cenário aberto — <b>uma linha do tempo só</b>, para
/// anotação e para evidência.
///
/// <b>Por que uma só.</b> Duas pilhas (uma do editor, outra da linha do tempo)
/// seriam mais baratas e nunca mudariam a evidência selecionada ao desfazer. Mas
/// aí o Ctrl+Z faria coisas diferentes conforme onde estivesse o foco, e descobrir
/// qual das duas respondeu é sempre depois de ter desfeito a errada. Com uma só,
/// a regra é a que todo mundo já espera: desfaz a última coisa que você fez.
///
/// <b>O preço é o salto de seleção.</b> Desfazer um traço feito na evidência 3
/// enquanto você está na 7 pula para a 3. Isso contraria o que ficou escrito
/// quando o histórico era por evidência — e o argumento de lá continua válido
/// isolado, mas perde para o de cima: desfazer sem ver o que foi desfeito é pior
/// do que o salto.
///
/// <b>Não conhece tela.</b> Entrega o retrato por <see cref="Restored"/> e quem
/// reconstrói a interface é o ViewModel, que é quem sabe o que precisa de
/// miniatura nova.
/// </summary>
public sealed class ScenarioHistory
{
    /// <summary>
    /// Profundidade. Cada entrada é a lista de passos clonada — sem pixel, alguns
    /// kilobytes. O limite existe mais por disciplina do que por memória.
    /// </summary>
    private const int MaxDepth = 50;

    private readonly List<ScenarioSnapshot> _undo = new();
    private readonly List<ScenarioSnapshot> _redo = new();

    private ScenarioDocument? _document;

    /// <summary>
    /// Um retrato precisa voltar para a tela. Dispara no desfazer, no refazer e no
    /// abandono de um gesto.
    /// </summary>
    public event Action<ScenarioSnapshot>? Restored;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Troca o cenário em edição e <b>zera o histórico</b>. Obrigatório em tudo que
    /// esvazia o cache de imagens — abrir, iniciar, fechar e recomeçar —, porque os
    /// retratos apontam para PNGs de lá.
    /// </summary>
    public void Attach(ScenarioDocument? document)
    {
        _document = document;

        _undo.Clear();
        _redo.Clear();
    }

    /// <summary>
    /// Tira o retrato <b>antes</b> da alteração. Todo caminho que mexe na lista de
    /// passos ou nas anotações chama isto primeiro.
    /// </summary>
    /// <param name="selectedStepId">A evidência na tela neste instante.</param>
    public void Begin(string selectedStepId)
    {
        if (_document is null) return;

        _undo.Add(new ScenarioSnapshot(_document.Steps, selectedStepId));
        if (_undo.Count > MaxDepth) _undo.RemoveAt(0);

        // Uma ação nova corta o futuro — é o comportamento de todo editor: não se
        // refaz um caminho do qual já se desviou.
        _redo.Clear();
    }

    /// <summary>
    /// Desiste da alteração em curso: devolve o retrato que <see cref="Begin"/>
    /// empilhou e o tira da pilha. É o caminho do clique que não virou nada e do
    /// Esc no meio de um arrasto.
    /// </summary>
    public void Cancel()
    {
        if (_undo.Count == 0) return;

        var snapshot = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);

        Restored?.Invoke(snapshot);
    }

    /// <summary>
    /// Uma evidência entrou na linha do tempo por fora do histórico — uma captura
    /// que chegou, uma imagem colada, uma tela em branco.
    ///
    /// <b>Isto não é um detalhe: sem ele, desfazer apagaria a captura.</b> Ficou
    /// decidido que acrescentar evidência não é desfazível. Mas os retratos já
    /// empilhados foram tirados antes de ela existir, e devolver um deles a tiraria
    /// da lista — você desfaria um traço e perderia o print que chegou no meio.
    /// Acrescentá-la a todos os retratos resolve as duas coisas de uma vez: ela não
    /// some, e continua não sendo desfazível, porque está em todos eles.
    /// </summary>
    public void StepAdded(EvidenceStep step)
    {
        foreach (var snapshot in _undo) snapshot.Steps.Add(step.Clone());
        foreach (var snapshot in _redo) snapshot.Steps.Add(step.Clone());
    }

    /// <summary>
    /// A nota ou as marcas de uma evidência mudaram — também por fora do histórico,
    /// por decisão.
    ///
    /// Mesmo raciocínio do <see cref="StepAdded"/>: um retrato tirado antes de você
    /// digitar a nota devolveria o texto antigo, e você perderia o que escreveu ao
    /// desfazer um traço. Atualizando os retratos, a nota fica fora da linha do
    /// tempo sem nunca ser perdida.
    ///
    /// <b>Só nota e marcas.</b> As anotações e o caminho da imagem são justamente o
    /// que o histórico existe para desfazer, e não entram aqui.
    /// </summary>
    public void StepEdited(EvidenceStep step)
    {
        Update(_undo, step);
        Update(_redo, step);
    }

    private static void Update(List<ScenarioSnapshot> snapshots, EvidenceStep step)
    {
        foreach (var snapshot in snapshots)
        {
            foreach (var saved in snapshot.Steps)
            {
                if (!string.Equals(saved.StepId, step.StepId, StringComparison.Ordinal)) continue;

                saved.Note = step.Note;
                saved.TextBelowImage = step.TextBelowImage;
                saved.IsEvidenceOnly = step.IsEvidenceOnly;
                break;
            }
        }
    }

    public void Undo(string selectedStepId)
    {
        if (_document is null || _undo.Count == 0) return;

        var current = new ScenarioSnapshot(_document.Steps, selectedStepId);

        var target = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current);

        Restored?.Invoke(target);
    }

    public void Redo(string selectedStepId)
    {
        if (_document is null || _redo.Count == 0) return;

        var current = new ScenarioSnapshot(_document.Steps, selectedStepId);

        var target = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current);

        Restored?.Invoke(target);
    }
}