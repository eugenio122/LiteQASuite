using System.Windows;

namespace LiteFlow.Docking;

/// <summary>
/// Um painel dentro das docas: o id com que ele é gravado, o nome que aparece na
/// aba, e o conteúdo.
///
/// <b>O conteúdo é um <see cref="FrameworkElement"/> qualquer</b>, e não um tipo
/// conhecido. É o que permitiu os três painéis entrarem aqui sem uma linha de
/// mudança dentro deles — eles viraram <c>UserControl</c> separados na fatia 4
/// justamente para este dia.
/// </summary>
public sealed class DockItem
{
    public DockItem(string id, string title, FrameworkElement content)
    {
        Id = id;
        Title = title;
        Content = content;
    }

    /// <summary>Identificador estável, gravado nas preferências. Ver <see cref="DockLayout"/>.</summary>
    public string Id { get; }

    /// <summary>O que aparece na aba. Vem do arquivo de idioma, pelo ViewModel.</summary>
    public string Title { get; }

    public FrameworkElement Content { get; }

    /// <summary>
    /// Em que borda este painel cai quando o arquivo de preferências não fala
    /// dele — um painel novo numa versão futura, por exemplo.
    /// </summary>
    public DockEdge DefaultEdge { get; init; } = DockEdge.Right;

    /// <summary>A borda em que ele está agora. Quem mantém isto é o container.</summary>
    public DockEdge Edge { get; internal set; }
}