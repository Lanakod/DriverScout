using System.Runtime.InteropServices;
using System.Text;
using DriverScout.Core;

namespace DriverScout.Windows;

public static partial class SetupLogReader
{
    public static Task<LogAnalysis> ReadAsync(string instanceId, string? suppliedPath, bool imported,
        CancellationToken cancellation) => Task.Run(() =>
    {
        var source = suppliedPath is null ? LogOrigin.Local : LogOrigin.Supplied;
        if (!InstallationLog.IsInstance(instanceId))
            return Empty(LogReadState.MissingInstance);
        if (imported && suppliedPath is null)
            return Empty(LogReadState.Unavailable);
        try
        {
            var path = suppliedPath;
            if (path is null)
            {
                var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!Path.IsPathFullyQualified(system))
                    return Empty(LogReadState.Unavailable);
                path = Path.Combine(system, "inf", "setupapi.dev.log");
            }
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                65536, FileOptions.SequentialScan);
            var written = File.GetLastWriteTimeUtc(input.SafeFileHandle);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var result = InstallationLog.Parse(input, instanceId, source, cancellation,
                Encoding.GetEncoding((int)GetACP()));
            if (written != File.GetLastWriteTimeUtc(input.SafeFileHandle) || written != File.GetLastWriteTimeUtc(path))
                return result with { Summary = result.Summary with { Limited = true } };
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Empty(LogReadState.Unavailable);
        }

        LogAnalysis Empty(LogReadState state) => new(new(source, DateTimeOffset.UtcNow, state, false, null, null), "");
    }, cancellation);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetACP();
}
