using System.Diagnostics;
using SmartBudget.Domain.Accounts;

namespace SmartBudget.Desktop.Services;

/// <summary>Opens a web address in the user's default browser.</summary>
public static class LinkOpener
{
    /// <summary>Only http(s) addresses are handed to the system, whatever is stored.</summary>
    /// <returns>False when the address is not a web address or the browser could not be started.</returns>
    public static bool Open(string? url)
    {
        if (Account.NormalizeWebsite(url) is not { } safe) return false;
        try
        {
            Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Links", "Could not open the browser", ex);
            return false;
        }
    }
}
