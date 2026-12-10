namespace LiteFlow.Docking;

/// <summary>
/// Onde um painel está ancorado.
///
/// <b>Só as quatro bordas.</b> Não há "flutuante": decisão do usuário, e é o que
/// o protótipo desenha. Arrancar um painel para uma janela própria é a parte mais
/// cara de um sistema de docas — e a que mais empurraria para uma biblioteca de
/// terceiros, que foi justamente o caminho recusado.
///
/// O centro não entra aqui: a superfície de desenho é fixa, como a área de
/// documento do Visual Studio. Ela é o motivo de a tela existir; deixar que ela
/// fosse para uma borda daria para espremer a evidência numa faixa de 200 pixels.
/// </summary>
public enum DockEdge
{
    Left,
    Top,
    Right,
    Bottom
}