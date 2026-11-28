using System.Globalization;
using System.Runtime.CompilerServices;

namespace SmartBudget.Tests;

/// <summary>
/// The app formats money and percentages with the user's culture, so tests that check that text
/// depend on the machine. Linux CI runners use the invariant culture ("44 %", "¤1,800.00"), which
/// differs from en-US ("44%", "$1,800.00"). Pin every test to en-US so results match everywhere.
/// </summary>
internal static class TestCulture
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
