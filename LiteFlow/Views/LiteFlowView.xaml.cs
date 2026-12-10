using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LiteFlow.Docking;
using LiteFlow.ViewModels;
using LiteFlow.Views.Panels;

namespace LiteFlow.Views;

/// <summary>
/// A tela do LiteFlow: barra de ferramentas em cima, as docas no meio, footer com
/// o caminho do cenário.
///
/// <b>O corpo da tela é montado aqui, não no XAML.</b> Qual painel está em qual
/// borda sai do arquivo de preferências, e muda enquanto o programa roda — isso
/// não é coisa que se escreva em marcação. O XAML declara o container vazio; este
/// arquivo põe os três painéis dentro dele e a superfície de desenho no centro.
/// </summary>
public partial class LiteFlowView : UserControl
{
    private bool _docksReady;

    public LiteFlowView()
    {
        InitializeComponent();

        // Loaded, e não o construtor: o DataContext vem da casca depois da
        // construção, e os títulos das abas saem dele.
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_docksReady) return;
        if (DataContext is not LiteFlowViewModel viewModel) return;

        _docksReady = true;

        Docks.DockedContent = CreateCanvasHost();

        Docks.AddItem(new DockItem(DockLayout.HistoryId, viewModel.LabelPanelHistory, new HistoryPanel())
        {
            DefaultEdge = DockEdge.Left
        });

        Docks.AddItem(new DockItem(DockLayout.PropertiesId, viewModel.LabelPanelProperties, new PropertiesPanel())
        {
            DefaultEdge = DockEdge.Right
        });

        Docks.AddItem(new DockItem(DockLayout.WorkspaceId, viewModel.LabelPanelWorkspace, new WorkspacePanel())
        {
            DefaultEdge = DockEdge.Right
        });

        Docks.ApplyLayout(viewModel.DockLayout);

        Docks.LayoutChanged += OnDockLayoutChanged;
    }

    /// <summary>
    /// A superfície de desenho, com a moldura que ela tinha antes das docas. O
    /// <c>Margin</c> dá folga para as alças de uma anotação na beirada da imagem
    /// continuarem agarráveis.
    /// </summary>
    private FrameworkElement CreateCanvasHost()
    {
        var canvas = new EvidenceCanvas { Margin = new Thickness(16) };

        canvas.SetBinding(EvidenceCanvas.ImageProperty, new System.Windows.Data.Binding(nameof(LiteFlowViewModel.CurrentImage)));
        canvas.SetBinding(EvidenceCanvas.EditorProperty, new System.Windows.Data.Binding(nameof(LiteFlowViewModel.Editor)));

        var host = new Border { Child = canvas };
        host.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");

        return host;
    }

    private void OnDockLayoutChanged()
    {
        if (DataContext is not LiteFlowViewModel viewModel) return;

        viewModel.SaveDockLayout(Docks.CaptureLayout());
    }

    /// <summary>
    /// Fecha a paleta depois de escolher a cor. O <c>Command</c> do botão grava a
    /// escolha; quem fecha o popup é a tela, porque o estado dele é da tela.
    /// </summary>
    private void OnPenColorPicked(object sender, RoutedEventArgs e) => ColorToggle.IsChecked = false;

    // ------------------------------------------------------ desfazer / refazer

    /// <summary>
    /// Os quatro tratadores abaixo são a ponte entre os
    /// <c>ApplicationCommands.Undo/Redo</c> declarados no XAML e os comandos do
    /// ViewModel.
    ///
    /// <b>Por que passar por code-behind.</b> Um <c>CommandBinding</c> precisa de
    /// tratadores de evento; não dá para ligá-lo direto a um <c>ICommand</c> do
    /// ViewModel por binding. O preço é este punhado de linhas, e o que se compra é
    /// o Ctrl+Z que cede sozinho para a caixa de texto em foco — ver o comentário
    /// no XAML.
    /// </summary>
    private void OnUndoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is not LiteFlowViewModel viewModel) return;

        if (viewModel.UndoCommand.CanExecute(null)) viewModel.UndoCommand.Execute(null);
        e.Handled = true;
    }

    private void OnUndoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is LiteFlowViewModel viewModel && viewModel.UndoCommand.CanExecute(null);
        e.Handled = true;
    }

    private void OnRedoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is not LiteFlowViewModel viewModel) return;

        if (viewModel.RedoCommand.CanExecute(null)) viewModel.RedoCommand.Execute(null);
        e.Handled = true;
    }

    private void OnRedoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is LiteFlowViewModel viewModel && viewModel.RedoCommand.CanExecute(null);
        e.Handled = true;
    }
}