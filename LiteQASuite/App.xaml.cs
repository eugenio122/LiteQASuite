using LiteFlow;
using LiteQASuite.Core.Events;
using LiteQASuite.Core.Localization;
using LiteQASuite.Core.Modules;
using LiteQASuite.Core.Session;
using LiteQASuite.Core.Workspace;
using LiteQASuite.Platform;
using LiteQASuite.Shell;
using LiteQASuite.Shell.Models;
using LiteQASuite.Shell.Notifications;
using LiteQASuite.Shell.Storage;
using LiteQASuite.Shell.ViewModels;
using LiteQASuite.Shell.Views;
using LiteShot;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;

namespace LiteQASuite;

/// <summary>
/// Ponto de entrada da aplicação e composition root: o único lugar que conhece
/// todos os projetos. Cria os serviços do Core e da casca, instancia os módulos,
/// injeta-os no <see cref="ShellViewModel"/> e sobe a <see cref="ShellWindow"/>.
/// Também garante instância única, faz o first-run do Workspace, e encerra os
/// módulos de forma limpa na saída.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "LiteQASuite-Single-Instance-8F3A2C10-4D5E-4B6A-9C7D-1E2F3A4B5C6D";

    private Mutex? _singleInstanceMutex;
    private List<IModule> _modules = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        // --- Instância única ---
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNew);
        if (!isNew)
        {
            NativeMethods.BringToFront("LiteQASuite");
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // --- Serviços do Core e da casca ---
        var events = new EventBus();
        var session = new SessionContext();
        var notifications = new NotificationService();
        var workspace = new WorkspaceService();

        // --- First-run do Workspace ---
        if (!workspace.IsConfigured && !ConfigureWorkspace(workspace))
        {
            Shutdown();
            return;
        }

        ILanguageManager language;
        try
        {
            var langFolder = Path.Combine(AppContext.BaseDirectory, "Lang");
            language = new LanguageManager(langFolder, "pt-BR");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Falha ao carregar os idiomas:\n\n{ex.Message}\n\n" +
                "Confirme que a pasta 'Lang' e o 'pt-BR.json' estão sendo copiados para a saída.",
                "LiteQASuite", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // --- Contexto compartilhado e módulos ---
        //
        // A ordem desta lista é a ordem da barra lateral, e ela segue o pipeline do
        // produto: capturar (LiteShot) → editar a evidência (LiteFlow) → descrever o
        // cenário (LiteJson) → gerar o código (LiteAutomation).
        //
        // Todos os módulos são instanciados aqui, no arranque, mesmo que o usuário
        // nunca navegue até eles: o LiteShot precisa registrar o atalho global, e o
        // LiteFlow precisa estar de pé para receber a captura de quem estiver
        // trabalhando em qualquer outra tela.
        var context = new ModuleContext(events, session, language, notifications, workspace);
        _modules = new List<IModule>
        {
            new LiteShotModule(context),
            new LiteFlowModule(context)
            // depois: new LiteJsonModule(context), new LiteAutomationModule(context)
        };

        // --- Tema (a casca é dona do visual) ---
        //
        // Carrega a preferência e a aplica ANTES de abrir a janela: o App.xaml sobe
        // no Escuro por padrão, então sem isto quem escolheu o Claro veria um flash
        // escuro no arranque. Save/Load nunca lançam — pasta não gravável só
        // significa que a escolha não persiste, com o app seguindo no padrão.
        var shellSettingsStore = new SettingsStore();
        var shellSettings = shellSettingsStore.Load();
        var theme = new ThemeManager(Resources);
        theme.Apply(dark: shellSettings.IsDarkTheme);

        // --- Casca ---
        var shell = new ShellWindow
        {
            DataContext = new ShellViewModel(_modules, language, workspace, theme, shellSettingsStore, shellSettings)
        };
        shell.Show();
    }

    private static bool ConfigureWorkspace(IWorkspaceService workspace)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Escolha onde criar a pasta do Workspace do LiteQASuite"
        };

        if (dialog.ShowDialog() != true)
        {
            MessageBox.Show(
                "O LiteQASuite precisa de uma pasta de Workspace para salvar as evidências.",
                "LiteQASuite", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        workspace.Configure(dialog.FolderName);
        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var module in _modules)
        {
            try { module.Shutdown(); }
            catch { /* encerramento best-effort */ }
        }

        if (_singleInstanceMutex is not null)
        {
            _singleInstanceMutex.ReleaseMutex();
            _singleInstanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}