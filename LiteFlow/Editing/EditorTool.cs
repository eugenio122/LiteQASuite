namespace LiteFlow.Editing;

/// <summary>
/// As oito ferramentas da barra. São as seis do <see cref="Models.AnnotationKind"/>
/// mais as duas que não produzem anotação:
///
/// <list type="bullet">
/// <item><see cref="Select"/> mexe no que já foi desenhado.</item>
/// <item><see cref="Crop"/> mexe no bitmap base.</item>
/// </list>
///
/// Por isso esta enumeração existe separada de <c>AnnotationKind</c>: lá estão os
/// tipos de objeto que vão para o <c>.lflow</c>; aqui está o que a barra oferece.
/// </summary>
public enum EditorTool
{
    /// <summary>
    /// A seta. Clica para selecionar, arrasta para mover, pega uma alça para
    /// redimensionar, Delete apaga. Duplo clique num texto reabre a digitação.
    /// </summary>
    Select,

    /// <summary>
    /// Corta a imagem. <b>É destrutivo no bitmap</b> — a decisão de agosto —, mas
    /// entra no histórico junto com as anotações, então Ctrl+Z devolve a imagem
    /// inteira enquanto o cenário estiver aberto.
    /// </summary>
    Crop,

    Pen,
    Line,
    Arrow,
    Shape,
    Highlight,
    Text
}