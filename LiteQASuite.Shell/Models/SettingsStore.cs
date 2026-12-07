using LiteQASuite.Core.Storage;
using LiteQASuite.Shell.Models;
using System;
using System.IO;
using System.Text.Json;

namespace LiteQASuite.Shell.Storage;

/// <summary>
/// Lê e grava o <c>shell_settings.json</c>, em <see cref="AppPaths.UserData"/>.
/// Mesmo contrato dos stores dos módulos (LiteShot/LiteFlow), e pela mesma razão:
/// <b>nunca lança</b> — preferência corrompida devolve o padrão, não derruba a
/// casca — e <see cref="Save"/> devolve <c>bool</c> para a tela poder avisar em
/// vez de fingir que salvou.
/// </summary>
public sealed class SettingsStore
{
    private const string FileName = "shell_settings.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true
    };

    /// <summary>Caminho do arquivo, em <c>&lt;pasta do .exe&gt;\Data\</c>.</summary>
    public static string FilePath => Path.Combine(AppPaths.UserData, FileName);

    /// <summary>Lê as preferências da casca. Devolve o padrão se algo der errado.</summary>
    public ShellSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var settings = JsonSerializer.Deserialize<ShellSettings>(json);
                if (settings is not null)
                    return settings;
            }
        }
        catch (Exception)
        {
            // Preferência ilegível é padrão, não erro fatal.
        }

        return new ShellSettings();
    }

    /// <summary>Grava as preferências. <c>false</c> quando não foi possível.</summary>
    public bool Save(ShellSettings settings)
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}