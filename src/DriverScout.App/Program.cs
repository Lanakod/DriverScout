using System.Reflection;
using System.Text.Json;
using DriverScout.Core;
using DriverScout.Windows;

namespace DriverScout.App;

internal static class Program
{
    internal static string SettingsPath => Path.Combine(AppContext.BaseDirectory, "driverscout.json");
    internal static string Version => typeof(Program).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    [STAThread]
    private static void Main(string[] args)
    {
        var settings = Settings.Load(SettingsPath, out var error);
        settings.NoSaveSettings = args.Contains("--no-save-settings", StringComparer.OrdinalIgnoreCase);
        ApplicationConfiguration.Initialize();
        var computer = WindowsDevices.Computer();
        Func<CancellationToken, Device[]> scan = WindowsDevices.Scan;
        Func<CancellationToken, Device[]> registered = token => WindowsDevices.Scan(token, true);
#if DEBUG
        if (args.Contains("--fixture", StringComparer.Ordinal))
        {
            computer = new("Windows 11 · 10.0.26300", "X64", "Lenovo", "Example Workstation");
            if (args.Contains("--fixture-light", StringComparer.Ordinal))
                settings.Theme = Theme.Light;
            if (args.Contains("--fixture-dark", StringComparer.Ordinal))
                settings.Theme = Theme.Dark;
            UiTheme.FixtureHighContrast = args.Contains("--fixture-high-contrast", StringComparer.Ordinal);
            if (args.Contains("--fixture-en", StringComparer.Ordinal))
                settings.Language = "en";
            if (args.Contains("--fixture-ru", StringComparer.Ordinal))
                settings.Language = "ru";
            registered = scan = _ =>
            {
                using var input = typeof(Program).Assembly.GetManifestResourceStream("DriverScout.Fixture")!;
                return JsonSerializer.Deserialize<Device[]>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            };
        }
#endif
        UiTheme.Configure(settings.Theme);
        var reportIndex = Array.IndexOf(args, "--open");
        var report = reportIndex >= 0 ? args.ElementAtOrDefault(reportIndex + 1) ?? "" :
            args.FirstOrDefault(arg => !arg.StartsWith('-') && arg.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        using var window = new MainForm(settings, error, scan, computer, args.Contains("--manual", StringComparer.Ordinal), report, registered);
#if DEBUG
        if (args.Contains("--fixture", StringComparer.Ordinal) && args.Contains("--fixture-layout", StringComparer.Ordinal))
        {
            window.MaximumSize = new(8192, 8192);
            var scaleArg = args.FirstOrDefault(arg => arg.StartsWith("--fixture-scale=", StringComparison.Ordinal));
            if (scaleArg is not null && int.TryParse(scaleArg.AsSpan("--fixture-scale=".Length), out var percent) &&
                percent is 125 or 150 or 200)
                window.AutoScaleDimensions = new(9600f / percent, 9600f / percent);
        }
#endif
        Application.Run(window);
    }
}
