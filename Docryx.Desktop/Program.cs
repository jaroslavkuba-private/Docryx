using System.Globalization;
using Avalonia;
using Microsoft.Extensions.Configuration;

namespace Docryx.Desktop;

internal static class Program
{
    // Avalonia configuration; do not use Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static void Main(string[] args)
    {
        ApplyUiCulture();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the visual designer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    /// <summary>
    /// Sets the UI language from <c>Ui:Culture</c> in appsettings (e.g. "cs" or "en").
    /// When empty, the operating system language is used. The culture selects both the
    /// resx translation of UI texts and the Squidex language of reference data names.
    /// </summary>
    private static void ApplyUiCulture()
    {
        var configuration = Composition.LoadConfiguration();
        DMS.Localization.MasterLanguage = configuration["Dms:MasterLanguage"] is { Length: > 0 } master ? master : "en";

        var culture = configuration["Ui:Culture"];
        if (string.IsNullOrWhiteSpace(culture))
        {
            return;
        }

        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.DefaultThreadCurrentCulture = info;
        CultureInfo.DefaultThreadCurrentUICulture = info;
        CultureInfo.CurrentCulture = info;
        CultureInfo.CurrentUICulture = info;
    }
}
