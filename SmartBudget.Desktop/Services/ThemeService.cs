using Avalonia.Styling;

namespace SmartBudget.Desktop.Services;

/// <summary>Switches the whole app between the Light and Dark token sets, or follows the operating system.</summary>
public static class ThemeService
{
    public static readonly IReadOnlyList<string> Names = ["System", "Light", "Dark"];

    public static void Apply(string? name)
    {
        if (Avalonia.Application.Current is not { } app) return;
        app.RequestedThemeVariant = name switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
