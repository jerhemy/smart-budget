namespace SmartBudget.Application;

public sealed class AppSettings
{
    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartBudget");

    public string DataDirectory { get; set; } = DefaultDataDirectory;
}

