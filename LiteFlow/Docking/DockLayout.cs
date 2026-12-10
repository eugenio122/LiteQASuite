using System.Collections.Generic;

namespace LiteFlow.Docking;

/// <summary>
/// O arranjo das docas, como fica gravado nas preferências.
///
/// <b>Uma lista de grupos, e não quatro propriedades fixas</b> (<c>Left</c>,
/// <c>Top</c>…): quatro bordas × três campos seriam doze propriedades para dizer
/// a mesma coisa quatro vezes, e a lista serializa igual de bem.
///
/// Um arquivo vazio, ausente ou estranho devolve o arranjo padrão — o mesmo da
/// tela de três colunas que existia antes das docas, para quem já usava a
/// ferramenta não reabrir nela mudada.
/// </summary>
public sealed class DockLayout
{
    /// <summary>Id do histórico de capturas. Fixo: ele é gravado no arquivo.</summary>
    public const string HistoryId = "history";

    /// <summary>Id do painel de propriedades.</summary>
    public const string PropertiesId = "properties";

    /// <summary>Id do painel do Workspace.</summary>
    public const string WorkspaceId = "workspace";

    public List<DockGroupLayout> Groups { get; set; } = new();

    /// <summary>
    /// O arranjo de fábrica: histórico à esquerda, propriedades e Workspace juntos
    /// à direita com as propriedades em frente. É exatamente a tela de três colunas
    /// anterior às docas, com as mesmas larguras.
    /// </summary>
    public static DockLayout CreateDefault() => new()
    {
        Groups =
        {
            new DockGroupLayout
            {
                Edge = DockEdge.Left,
                Items = { HistoryId },
                Active = HistoryId,
                Size = 190
            },
            new DockGroupLayout
            {
                Edge = DockEdge.Right,
                Items = { PropertiesId, WorkspaceId },
                Active = PropertiesId,
                Size = 340
            }
        }
    };

    /// <summary>
    /// Corrige um arranjo vindo de um arquivo editado à mão ou de uma versão
    /// anterior. <b>Nunca lança</b>, pelo mesmo motivo do
    /// <c>LiteFlowSettings.Normalize</c>: um arquivo estranho vira o padrão, não
    /// uma tela que não abre.
    /// </summary>
    public void Normalize()
    {
        Groups ??= new List<DockGroupLayout>();

        // Uma borda repetida no arquivo faria dois grupos disputarem o mesmo lugar.
        var seen = new HashSet<DockEdge>();

        for (var i = Groups.Count - 1; i >= 0; i--)
        {
            var group = Groups[i];

            if (group is null || !seen.Add(group.Edge))
            {
                Groups.RemoveAt(i);
                continue;
            }

            group.Items ??= new List<string>();
            group.Active ??= "";

            if (!double.IsFinite(group.Size) || group.Size < 80 || group.Size > 2000) group.Size = 240;
        }
    }
}