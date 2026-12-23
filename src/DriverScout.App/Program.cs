using System.Reflection;
using System.Text.Json;
using DriverScout.Core;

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
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001 // WinForms API for native system, light and dark colors.
        Application.SetColorMode(settings.Theme switch
        {
            Theme.Light => SystemColorMode.Classic,
            Theme.Dark => SystemColorMode.Dark,
            _ => SystemColorMode.System
        });
#pragma warning restore WFO5001
        LegacyTheme.Configure(settings.Theme);
        var computer = WindowsDevices.Computer();
        Func<CancellationToken, Device[]> scan = WindowsDevices.Scan;
#if DEBUG
        if (args.Contains("--fixture", StringComparer.Ordinal))
        {
            computer = new("Windows 11 · 10.0.26300", "X64", "Example OEM", "Workstation");
            scan = _ =>
            {
                using var input = typeof(Program).Assembly.GetManifestResourceStream("DriverScout.Fixture")!;
                return JsonSerializer.Deserialize<Device[]>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            };
        }
#endif
        using var window = new MainForm(settings, error, scan, computer, args.Contains("--manual", StringComparer.Ordinal));
        Application.Run(window);
    }
}
