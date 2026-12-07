namespace LiteQASuite.Shell.Models;

/// <summary>
/// Estrutura do <c>shell_settings.json</c> — a memória da casca entre execuções.
/// Hoje guarda só o tema; cresce conforme a tela de Configurações ganhar opções.
///
/// O tema vive aqui, e não num módulo, porque a casca é a dona do visual: o
/// próprio <c>LiteShotSettings</c> registra que <c>IsDarkMode</c> saiu de lá
/// justamente porque "o Shell manda". O padrão é o Escuro.
/// </summary>
public sealed class ShellSettings
{
    /// <summary>
    /// <c>true</c> = tema Escuro (padrão). A tela mostra o inverso ("Ativar tema
    /// claro"), mas o estado canônico é guardado na linguagem do
    /// <see cref="ThemeManager"/>, que raciocina em termos de "escuro".
    /// </summary>
    public bool IsDarkTheme { get; set; } = true;
}