using System.Windows;
using System.Windows.Media;

namespace LiteQASuite.Shell.Icons;

/// <summary>
/// Ícones vetoriais da navegação (semente do sistema de ícones compartilhado).
/// São <see cref="Geometry"/> temáveis pela cor de quem as desenha (a barra pinta
/// com o Foreground do item). O mapa módulo→ícone mora aqui, na casca; o
/// <c>IModule</c> continua sem saber de ícone.
/// </summary>
public static class Icons
{
    /// <summary>Engrenagem (Configurações).</summary>
    public static readonly Geometry Settings = Parse(GearData);

    /// <summary>Câmera + catraca fundidas (LiteShot — configuração da foto).</summary>
    public static readonly Geometry CameraSettings = BuildCameraSettings();

    /// <summary>Prancheta (LiteFlow).</summary>
    public static readonly Geometry Clipboard = Parse(
        "M19,3h-4.18C14.4,1.84,13.3,1,12,1S9.6,1.84,9.18,3H5C3.9,3,3,3.9,3,5v14c0,1.1,0.9,2,2,2h14c1.1,0,2-0.9,2-2V5" +
        "C21,3.9,20.1,3,19,3z M12,3c0.55,0,1,0.45,1,1s-0.45,1-1,1s-1-0.45-1-1S11.45,3,12,3z M7,7h10v2H7V7z M7,11h10v2H7V11z" +
        "M7,15h7v2H7V15z");

    /// <summary>Glifo de código &lt;&gt; (LiteJson — stand-in para "json" até o ícone definitivo).</summary>
    public static readonly Geometry Code = Parse(
        "M9.4,16.6L4.8,12l4.6-4.6L8,6l-6,6l6,6L9.4,16.6z M14.6,16.6l4.6-4.6l-4.6-4.6L16,6l6,6l-6,6L14.6,16.6z");

    /// <summary>Placeholder neutro (LiteAutomation e módulos sem ícone definido).</summary>
    public static readonly Geometry Placeholder = Parse(
        "M6,4h12c1.1,0,2,0.9,2,2v12c0,1.1-0.9,2-2,2H6c-1.1,0-2-0.9-2-2V6C4,4.9,4.9,4,6,4z");

    /// <summary>Ícone de um módulo pelo seu Id; placeholder neutro se não mapeado.</summary>
    public static Geometry ForModule(string moduleId) => moduleId switch
    {
        "LiteShot" => CameraSettings,
        "LiteFlow" => Clipboard,
        "LiteJson" => Code,
        // "LiteAutomation" => ... (ícone a definir; usa o placeholder por ora)
        _ => Placeholder
    };

    // Engrenagem 24x24 (Material settings), reutilizada como ícone e como badge.
    private const string GearData =
        "M19.14,12.94c0.04-0.3,0.06-0.61,0.06-0.94c0-0.32-0.02-0.64-0.07-0.94l2.03-1.58c0.18-0.14,0.23-0.41,0.12-0.61" +
        "l-1.92-3.32c-0.12-0.22-0.37-0.29-0.59-0.22l-2.39,0.96c-0.5-0.38-1.03-0.7-1.62-0.94L14.4,2.81" +
        "c-0.04-0.24-0.24-0.41-0.48-0.41h-3.84c-0.24,0-0.43,0.17-0.47,0.41L9.25,5.35C8.66,5.59,8.12,5.92,7.63,6.29L5.24,5.33" +
        "c-0.22-0.08-0.47,0-0.59,0.22L2.74,8.87C2.62,9.08,2.66,9.34,2.86,9.48l2.03,1.58C4.84,11.36,4.8,11.69,4.8,12" +
        "s0.02,0.64,0.07,0.94l-2.03,1.58c-0.18,0.14-0.23,0.41-0.12,0.61l1.92,3.32c0.12,0.22,0.37,0.29,0.59,0.22l2.39-0.96" +
        "c0.5,0.38,1.03,0.7,1.62,0.94l0.36,2.54c0.05,0.24,0.24,0.41,0.48,0.41h3.84c0.24,0,0.44-0.17,0.47-0.41l0.36-2.54" +
        "c0.59-0.24,1.13-0.56,1.62-0.94l2.39,0.96c0.22,0.08,0.47,0,0.59-0.22l1.92-3.32c0.12-0.22,0.07-0.47-0.12-0.61L19.14,12.94z" +
        "M12,15.6c-1.98,0-3.6-1.62-3.6-3.6s1.62-3.6,3.6-3.6s3.6,1.62,3.6,3.6S13.98,15.6,12,15.6z";

    /// <summary>
    /// Câmera (deslocada para cima) com a catraca fundida na base direita. A câmera
    /// abre um furo circular onde a engrenagem encaixa, então os dois lêem como um
    /// símbolo só ("configuração da foto"), não como dois ícones colados.
    /// </summary>
    private static Geometry BuildCameraSettings()
    {
        // Câmera 24x24 do Material, subida ~4px para dar lugar à catraca embaixo.
        var camera = Geometry.Parse(
            "F1 M12,13.2c1.77,0,3.2-1.43,3.2-3.2s-1.43-3.2-3.2-3.2S8.8,8.23,8.8,10S10.23,13.2,12,13.2z " +
            "M9,0L7.17,2H4C2.9,2,2,2.9,2,4v10c0,1.1,0.9,2,2,2h16c1.1,0,2-0.9,2-2V4c0-1.1-0.9-2-2-2h-3.17L15,0H9z " +
            "M12,15c-2.76,0-5-2.24-5-5s2.24-5,5-5s5,2.24,5,5S14.76,15,12,15z");

        // Furo na base direita da câmera para a engrenagem encaixar fundida.
        var notch = new EllipseGeometry(new Point(17.5, 17.5), 6.2, 6.2);

        var body = new CombinedGeometry(GeometryCombineMode.Exclude, camera, notch);

        // Engrenagem reduzida, posicionada no furo.
        var gear = Geometry.Parse(GearData).Clone();
        var t = new TransformGroup();
        t.Children.Add(new ScaleTransform(0.55, 0.55));
        t.Children.Add(new TranslateTransform(10.9, 10.9));
        gear.Transform = t;

        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        group.Children.Add(body);
        group.Children.Add(gear);
        group.Freeze();
        return group;
    }

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}