using System.Collections.Generic;

namespace LiteFlow.Docking;

/// <summary>
/// O que fica gravado sobre uma borda: quais painéis estão nela, qual está em
/// frente, e qual a largura (ou altura) dela.
///
/// Vive no <c>liteflow_settings.json</c>, junto do resto das preferências. É
/// arranjo de tela, não dado de cenário — ele atravessa cenários e segue o
/// usuário no pen drive, como todo o resto da pasta <c>Data</c>.
///
/// <b>Os painéis são identificados por um id de texto</b>, e não por tipo ou
/// índice. Um índice embaralharia tudo no dia em que um painel novo entrasse no
/// meio da lista — o mesmo problema do <c>settings.ini</c> posicional do 1.x. Um
/// id que o arquivo não conheça é simplesmente ignorado ao carregar, e um painel
/// que o arquivo não cite cai na borda padrão dele.
/// </summary>
public sealed class DockGroupLayout
{
    public DockEdge Edge { get; set; }

    /// <summary>Os ids dos painéis desta borda, na ordem das abas.</summary>
    public List<string> Items { get; set; } = new();

    /// <summary>O id do painel que está em frente.</summary>
    public string Active { get; set; } = "";

    /// <summary>Largura, nas bordas laterais; altura, nas de cima e de baixo.</summary>
    public double Size { get; set; }
}