using System.Collections.ObjectModel;
using System.Windows.Media;
using LiteFlow.Icons;
using LiteQASuite.Core.Mvvm;

namespace LiteFlow.ViewModels;

/// <summary>
/// Um nó da árvore do Workspace. A árvore tem quatro níveis —
/// <b>squad → ciclo → cenário → relatórios</b> — e este tipo serve a todos.
///
/// Um tipo só, e não quatro irmãos, porque a diferença entre eles é uma pergunta
/// (<see cref="Kind"/>) e não um comportamento: o que muda é o ícone, o que o duplo
/// clique faz e quais itens do menu de contexto valem.
///
/// <b>Herda <see cref="ViewModelBase"/> por causa de duas propriedades.</b>
/// <see cref="IsExpanded"/> e <see cref="IsSelected"/> precisam ser escritas <i>pelo
/// código</i> e obedecidas pela árvore — é assim que, ao abrir a aba Workspace, o
/// cenário atual aparece aberto e selecionado em vez de a árvore estar fechada e o
/// usuário ter que procurar onde estava.
/// </summary>
public sealed class WorkspaceNode : ViewModelBase
{
    private bool _isExpanded;
    private bool _isSelected;

    public WorkspaceNode(
        WorkspaceNodeKind kind,
        string displayName,
        string fullPath,
        string? squad = null,
        string? cycle = null,
        string? scenarioId = null)
    {
        Kind = kind;
        DisplayName = displayName;
        FullPath = fullPath;
        Squad = squad;
        Cycle = cycle;
        ScenarioId = scenarioId;
    }

    /// <summary>O que este nó representa.</summary>
    public WorkspaceNodeKind Kind { get; }

    /// <summary>
    /// O rótulo na árvore. Nos cenários é "PREFIXO+ID — caso de teste", que é o que
    /// se lê para reconhecer o cenário semanas depois; nos demais, o nome da pasta
    /// ou do arquivo.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Caminho no disco: a pasta, nos três primeiros níveis; o arquivo, nos
    /// relatórios. É o que "abrir" e "abrir local do arquivo" usam.
    /// </summary>
    public string FullPath { get; }

    /// <summary>O squad do nó. <c>null</c> no próprio nó de squad.</summary>
    public string? Squad { get; }

    /// <summary>O ciclo do nó. <c>null</c> nos níveis acima dele.</summary>
    public string? Cycle { get; }

    /// <summary>O ID do cenário. Preenchido no cenário e nos relatórios dele.</summary>
    public string? ScenarioId { get; }

    /// <summary>Ícone do tipo, pintado com o Foreground do item.</summary>
    public Geometry Icon => WorkspaceIcons.For(Kind);

    /// <summary><c>true</c> no nó de cenário — o único que abre no editor.</summary>
    public bool IsScenario => Kind == WorkspaceNodeKind.Scenario;

    /// <summary><c>true</c> nos relatórios — os que abrem no programa padrão do Windows.</summary>
    public bool IsReport => Kind is WorkspaceNodeKind.WordReport or WorkspaceNodeKind.PdfReport;

    /// <summary>Nó aberto na árvore. Ligada em duas vias ao <c>TreeViewItem</c>.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>Nó selecionado na árvore. Ligada em duas vias ao <c>TreeViewItem</c>.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Os filhos do nó, conforme o nível.</summary>
    public ObservableCollection<WorkspaceNode> Children { get; } = new();
}