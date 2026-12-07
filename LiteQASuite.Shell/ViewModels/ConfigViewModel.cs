using LiteQASuite.Core.Mvvm;
using LiteQASuite.Core.Workspace;
using LiteQASuite.Shell.Models;
using LiteQASuite.Shell.Storage;
using Microsoft.Win32;

namespace LiteQASuite.Shell.ViewModels;

/// <summary>
/// ViewModel da tela de configurações do LiteQASuite — o embrião da tela "Geral".
/// Cobre o Workspace (raiz atual e troca) e o tema claro/escuro, que é da casca.
/// </summary>
public sealed class ConfigViewModel : ViewModelBase
{
    private readonly IWorkspaceService _workspace;
    private readonly ThemeManager _theme;
    private readonly SettingsStore _settings;
    private readonly ShellSettings _current;

    public ConfigViewModel(
        IWorkspaceService workspace,
        ThemeManager theme,
        SettingsStore settings,
        ShellSettings current)
    {
        _workspace = workspace;
        _theme = theme;
        _settings = settings;
        _current = current;
        ChangeWorkspaceCommand = new RelayCommand(ChangeWorkspace);
    }

    /// <summary>Raiz atual do Workspace, para exibição.</summary>
    public string WorkspaceRoot => _workspace.RootPath ?? "(não configurado)";

    /// <summary>
    /// Liga o tema claro. O estado canônico mora no <see cref="ThemeManager"/>, em
    /// termos de "escuro"; a tela fala em "claro", então invertemos. Alterar aplica
    /// ao vivo (via <c>DynamicResource</c>) e persiste — o arranque já aplicou o
    /// tema salvo, então o padrão é Escuro e esta caixa nasce desmarcada.
    /// </summary>
    public bool IsLightTheme
    {
        get => !_theme.IsDark;
        set
        {
            if (value == !_theme.IsDark)
                return;

            _theme.Apply(dark: !value);
            _current.IsDarkTheme = !value;
            _settings.Save(_current);
            OnPropertyChanged();
        }
    }

    public RelayCommand ChangeWorkspaceCommand { get; }

    private void ChangeWorkspace()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Escolha onde criar a pasta do Workspace do LiteQASuite"
        };

        if (dialog.ShowDialog() == true)
        {
            // Cria uma nova pasta "LiteQASuite Workspace" no local escolhido; o
            // conteúdo do workspace anterior não é movido.
            _workspace.Configure(dialog.FolderName);
            OnPropertyChanged(nameof(WorkspaceRoot));
        }
    }
}