using System.Reflection;
using System.Text;
using DriverScout.Windows;

namespace DriverScout.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        var assembly = typeof(Program).Assembly;
        if (args is ["--licenses"])
        {
            foreach (var name in new[] { "DriverScout.DataNotices", "DriverScout.RuntimeLicense.Core", "DriverScout.RuntimeLicense.Notices" })
            {
                using var input = assembly.GetManifestResourceStream(name);
                if (input is null)
                    continue;
                using var reader = new StreamReader(input);
                await Console.Out.WriteLineAsync(await reader.ReadToEndAsync(cancellation.Token));
            }
            return 0;
        }
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? "";
        var commands = new Commands(Console.Out, Console.Error, WindowsDevices.Scan, WindowsDevices.Computer, version,
            scanRegistered: token => WindowsDevices.Scan(token, true));
        return await commands.RunAsync(args, cancellation.Token);
    }
}
