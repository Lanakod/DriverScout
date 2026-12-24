namespace DriverScout.Core;

public enum DeviceState { MissingDriver, Problem, Disabled, Healthy, Unknown }
public enum DeviceFilter { Actionable, MissingDriver, AllProblems, Disabled, All, Unknown }

public readonly record struct DeviceStatus(uint? Result, uint? Flags, uint Code, bool Disappeared = false,
    DeviceState? ReportedState = null, uint? ReportedProblemCode = null)
{
    public const uint HasProblem = 0x400;
    public uint? ProblemCode => ReportedState.HasValue ? ReportedProblemCode :
        !Disappeared && Result == 0 && Flags is { } flags && (flags & HasProblem) != 0 ? Code : null;

    internal static DeviceStatus FromReport(DeviceState state, uint? problemCode) =>
        new(null, null, 0, ReportedState: state, ReportedProblemCode: problemCode);

    public DeviceState State => ReportedState ?? (Disappeared || Result != 0 ? DeviceState.Unknown : ProblemCode switch
    {
        28 => DeviceState.MissingDriver,
        22 => DeviceState.Disabled,
        not null => DeviceState.Problem,
        _ => DeviceState.Healthy
    });

    public bool Matches(DeviceFilter filter) => filter switch
    {
        DeviceFilter.Actionable => State is DeviceState.MissingDriver or DeviceState.Problem,
        DeviceFilter.MissingDriver => State == DeviceState.MissingDriver,
        DeviceFilter.AllProblems => ProblemCode.HasValue,
        DeviceFilter.Disabled => State == DeviceState.Disabled,
        DeviceFilter.All => true,
        DeviceFilter.Unknown => State == DeviceState.Unknown,
        _ => false
    };
}

public sealed record Device(
    string FriendlyName, string Description, string Manufacturer, string Class, string InstanceId,
    string[] HardwareIds, string[] CompatibleIds, DeviceStatus Status,
    string DriverKey = "", string DriverProvider = "", string DriverVersion = "", string DriverInf = "")
{
    public HardwareIdentity? Identification { get; init; }
    public PropertyIssue[] PropertyIssues { get; init; } = [];
    public string Name => string.IsNullOrWhiteSpace(FriendlyName) ? Description : FriendlyName;
}

public sealed record ComputerInfo(string Windows, string Architecture, string Manufacturer, string Model)
{
    public string? ModelQuery => string.IsNullOrWhiteSpace(Manufacturer) || string.IsNullOrWhiteSpace(Model) ||
        Model.Trim() is "System Product Name" or "To Be Filled By O.E.M." or "Default string"
        ? null : $"{Manufacturer.Trim()} {Model.Trim()}";
}

public enum PropertyReadState { Success, Missing, ApiError, InvalidType, InvalidData, DeviceGone }

public sealed record PropertyIssue(string Property, PropertyReadState State, int Error = 0)
{
    public static PropertyReadState FromWindowsError(int error) => error switch
    {
        1168 => PropertyReadState.Missing, // ERROR_NOT_FOUND
        433 or 1167 or unchecked((int)0xE000020B) or unchecked((int)0x800F020B) => PropertyReadState.DeviceGone,
        _ => PropertyReadState.ApiError
    };
}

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
