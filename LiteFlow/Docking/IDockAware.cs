namespace LiteFlow.Docking;

/// <summary>
/// Um painel que precisa saber em que borda está.
///
/// Existe por causa do histórico de capturas: empilhado nas docas laterais, as
/// miniaturas correm de cima para baixo; nas de cima e de baixo, elas deitam e
/// correm da esquerda para a direita. É o único painel que muda de forma — os
/// outros dois são listas de campos e ficam iguais em qualquer borda.
///
/// <b>Uma interface, e não uma propriedade anexada.</b> A propriedade anexada
/// obrigaria o painel a observar mudança de DependencyProperty para reagir; a
/// chamada direta é uma linha, e quem olha o <c>HistoryPanel</c> vê de onde a
/// orientação veio.
/// </summary>
public interface IDockAware
{
    /// <summary>O painel mudou de borda — ou acabou de ser posicionado.</summary>
    void OnDockEdgeChanged(DockEdge edge);
}