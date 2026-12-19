using System.Text.Json.Serialization;
using SmartBudget.Application.Services;

namespace SmartBudget.Application;

public sealed class AppSettings
{
    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartBudget");

    public string DataDirectory { get; set; } = DefaultDataDirectory;

    /// <summary>Folder whose statement files are imported automatically; null when not watching.</summary>
    public string? WatchFolder { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<WatchedFileAction>))]
    public WatchedFileAction WatchFolderAction { get; set; } = WatchedFileAction.MoveToProcessed;

    /// <summary>"System", "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";
}
