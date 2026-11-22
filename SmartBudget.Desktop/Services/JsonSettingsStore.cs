using System.Text.Json;
using SmartBudget.Application;

namespace SmartBudget.Desktop.Services;

public interface ISettingsStore
{
    AppSettings? Load();
    void Save(AppSettings settings);
}

/// <summary>
/// Stores <see cref="AppSettings"/> as JSON. The WinForms app kept settings.json next to the
/// executable; that location is read-only on macOS app bundles and many Linux installs, so the
/// cross-platform app keeps it in the per-user config folder instead.
/// </summary>
public sealed class JsonSettingsStore(string path) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SmartBudget",
        "settings.json");

    public AppSettings? Load()
    {
        if (!File.Exists(path)) return null;
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
    }
}
