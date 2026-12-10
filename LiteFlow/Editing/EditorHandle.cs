namespace LiteFlow.Editing;

/// <summary>
/// Qual alça da anotação selecionada está sob o mouse — ou sendo arrastada.
///
/// <b>Dois conjuntos, não um.</b> Linha e seta expõem as duas pontas, porque
/// arrastar o canto da caixa que envolve uma seta é um gesto que ninguém quer:
/// o que se quer é mover a ponta. Todas as outras expõem os quatro cantos da
/// caixa, e o conteúdo é escalado junto.
/// </summary>
public enum EditorHandle
{
    /// <summary>Nenhuma alça sob o ponto.</summary>
    None,

    /// <summary>Primeira ponta de linha/seta.</summary>
    Start,

    /// <summary>Segunda ponta de linha/seta — é onde fica a cabeça da seta.</summary>
    End,

    TopLeft,
    TopRight,
    BottomRight,
    BottomLeft
}