namespace DriverScout.Core;

public enum TargetOs { Automatic, Windows7, Windows8, Windows81, Windows10, Windows11, WindowsServer, None }
public enum TargetArchitecture { Automatic, X86, X64, Arm64, None }

public sealed record SearchTarget(string? Windows, string? Architecture)
{
    public static SearchTarget Unspecified { get; } = new(null, null);
    public string Display => string.Join(' ', new[] { Windows, Architecture }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public static SearchTarget Resolve(ComputerInfo computer, TargetOs windows = TargetOs.Automatic,
        TargetArchitecture architecture = TargetArchitecture.Automatic) =>
        new(windows == TargetOs.Automatic ? computer.Windows.Split('·')[0].Trim() : OsName(windows),
            architecture == TargetArchitecture.Automatic ? computer.Architecture.ToLowerInvariant() : ArchitectureName(architecture));

    public static string? OsName(TargetOs windows) => windows switch
    {
        TargetOs.Windows7 => "Windows 7",
        TargetOs.Windows8 => "Windows 8",
        TargetOs.Windows81 => "Windows 8.1",
        TargetOs.Windows10 => "Windows 10",
        TargetOs.Windows11 => "Windows 11",
        TargetOs.WindowsServer => "Windows Server",
        _ => null
    };

    public static string? ArchitectureName(TargetArchitecture architecture) => architecture switch
    {
        TargetArchitecture.X86 => "x86",
        TargetArchitecture.X64 => "x64",
        TargetArchitecture.Arm64 => "arm64",
        _ => null
    };
}
