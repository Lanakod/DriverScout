namespace DriverScout.Core;

public enum DeviceState { MissingDriver, Problem, Disabled, Healthy, Unknown }
public enum DeviceFilter { Actionable, MissingDriver, AllProblems, Disabled, All }

public readonly record struct DeviceStatus(uint Result, uint Flags, uint Code)
{
    public const uint HasProblem = 0x400;
    public uint? ProblemCode => Result == 0 && (Flags & HasProblem) != 0 ? Code : null;

    public DeviceState State => Result != 0 ? DeviceState.Unknown : ProblemCode switch
    {
        28 => DeviceState.MissingDriver,
        22 => DeviceState.Disabled,
        not null => DeviceState.Problem,
        _ => DeviceState.Healthy
    };

    public bool Matches(DeviceFilter filter) => filter switch
    {
        DeviceFilter.Actionable => State is DeviceState.MissingDriver or DeviceState.Problem,
        DeviceFilter.MissingDriver => State == DeviceState.MissingDriver,
        DeviceFilter.AllProblems => ProblemCode.HasValue,
        DeviceFilter.Disabled => State == DeviceState.Disabled,
        DeviceFilter.All => true,
        _ => false
    };
}

public sealed record Device(
    string FriendlyName, string Description, string Manufacturer, string Class, string InstanceId,
    string[] HardwareIds, string[] CompatibleIds, DeviceStatus Status,
    string DriverKey = "", string DriverProvider = "", string DriverVersion = "", string DriverInf = "")
{
    public string Name => string.IsNullOrWhiteSpace(FriendlyName) ? Description : FriendlyName;
}

public sealed record ComputerInfo(string Windows, string Architecture, string Manufacturer, string Model);

public static class DeviceStrings
{
    public static string ReadString(ReadOnlySpan<byte> bytes)
    {
        var value = Decode(bytes);
        var end = value.IndexOf('\0');
        return end < 0 ? value : value[..end];
    }

    public static string[] ReadMultiString(ReadOnlySpan<byte> bytes)
    {
        var value = Decode(bytes);
        var terminator = value.IndexOf("\0\0", StringComparison.Ordinal);
        return (terminator < 0 ? value : value[..terminator]).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string Decode(ReadOnlySpan<byte> bytes) =>
        System.Text.Encoding.Unicode.GetString(bytes[..(bytes.Length & ~1)]);
}
