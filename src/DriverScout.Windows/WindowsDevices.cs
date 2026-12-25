using System.ComponentModel;
using System.Runtime.InteropServices;
using DriverScout.Core;
using Microsoft.Win32;
using static DriverScout.Windows.SetupApi;

namespace DriverScout.Windows;

public static unsafe class WindowsDevices
{
    private const uint StringProperty = PropertyData.StringType;
    private const uint StringListProperty = PropertyData.StringListType;
    // Windows SDK shared/devpkey.h, shared/devpropdef.h.
    private static readonly Guid ProblemProperties = new("4340A6C5-93FA-4706-972C-7B648008A5A7");
    private static readonly Guid BusProperties = new("540B947E-8B40-45BC-A8A2-6A0B894CBDa2");
    private const uint MaxPropertyBytes = 1024 * 1024;
    private const uint NoSuchDevNode = 0x0D;
    private static readonly Guid DeviceProperties = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    private static readonly Guid DriverProperties = new("A8B865DD-2E3D-4094-AD97-E593A70C75D6");

    private delegate int ReadBytes(byte* buffer, uint size, out uint type, out uint required);

    public static Device[] Scan(CancellationToken cancellation) => Scan(cancellation, false);

    public static Device[] Scan(CancellationToken cancellation, bool includeNonPresent)
    {
        using var set = SetupDiGetClassDevsW(0, 0, 0, includeNonPresent ? AllClasses : PresentAllClasses);
        if (set.IsInvalid)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        var devices = new List<Device>();
        for (uint index = 0; ; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var info = new DeviceInfo { Size = (uint)sizeof(DeviceInfo) };
            if (SetupDiEnumDeviceInfo(set, index, ref info) == 0)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == NoMoreItems)
                    return devices.ToArray();
                if (PropertyIssue.FromWindowsError(error) == PropertyReadState.DeviceGone)
                    continue;
                throw new Win32Exception(error);
            }

            var issues = new List<PropertyIssue>();
            byte[] ReadTracked(string name, uint expectedType, ReadBytes read)
            {
                cancellation.ThrowIfCancellationRequested();
                var (state, code, bytes) = Read(read, expectedType);
                if (state != PropertyReadState.Success)
                    issues.Add(new(name, state, code == 0 ? null : code));
                return bytes;
            }

            byte[] Property(string name, PropertyKey key, uint expectedType) =>
                ReadTracked(name, expectedType, (byte* buffer, uint size, out uint type, out uint required) =>
                    SetupDiGetDevicePropertyW(set, info, key, out type, buffer, size, out required, 0));

            string DeviceText(string name, uint property) =>
                DeviceStrings.ReadString(Property(name, new(DeviceProperties, property), StringProperty));

            static string? OptionalString(byte[] data) => data.Length == 0 ? null : DeviceStrings.ReadString(data);

            string? DriverText(string name, uint property) =>
                OptionalString(Property(name, new(DriverProperties, property), StringProperty));

            // DEVPKEY_Device properties distinguish ERROR_NOT_FOUND from API failures.
            var friendlyName = DeviceText("Friendly name", 14);
            var description = DeviceText("Description", 2);
            var manufacturer = DeviceText("Manufacturer", 13);
            var deviceClass = DeviceText("Class", 9);
            var hardware = DeviceStrings.ReadMultiString(Property("Hardware IDs", new(DeviceProperties, 3), StringListProperty));
            var compatible = DeviceStrings.ReadMultiString(Property("Compatible IDs", new(DeviceProperties, 4), StringListProperty));
            var key = OptionalString(Property("Driver key", new(DeviceProperties, 11), StringProperty));
            var provider = DriverText("Driver provider", 9);
            var version = DriverText("Driver version", 3);
            var inf = DriverText("Driver INF", 5);

            var status = PropertyData.Number(Property("ProblemStatus", new(ProblemProperties, 12), PropertyData.NtStatusType));
            var diagnostics = new WindowsDiagnostics(status, DriverText("MatchingDeviceId", 8),
                PropertyData.Number(Property("DriverRank", new(DriverProperties, 14), PropertyData.UInt32Type)),
                PropertyData.FileTime(Property("DriverDate", new(DriverProperties, 2), PropertyData.FileTimeType)),
                DriverText("DriverDesc", 4), DriverText("DriverInfSection", 6),
                OptionalString(Property("BusReportedDeviceDesc", new(BusProperties, 4), StringProperty)),
                OptionalString(Property("Service", new(DeviceProperties, 6), StringProperty)),
                status is > 0 ? NativeStatus.Message(status.Value) : null);

            var instance = ReadTracked("Device Instance ID", StringProperty,
                (byte* buffer, uint size, out uint type, out uint required) =>
                {
                    type = StringProperty;
                    var success = SetupDiGetDeviceInstanceIdW(set, info, (char*)buffer, size / 2, out var characters);
                    required = characters > MaxPropertyBytes / 2 ? MaxPropertyBytes + 1 : characters * 2;
                    return success;
                });

            var result = CM_Get_DevNode_Status(out var flags, out var problem, info.Node, 0);
            uint? Number(string name, uint pid) =>
                PropertyData.Number(Property(name, new(DeviceProperties, pid), PropertyData.UInt32Type));

            var paths = Property("LocationPaths", new(DeviceProperties, 37), StringListProperty);
            var topology = new DeviceTopology(
                OptionalString(Property("Parent", new(ProblemProperties, 8), StringProperty)),
                paths.Length == 0 ? null : DeviceStrings.ReadMultiString(paths),
                OptionalString(Property("LocationInfo", new(DeviceProperties, 15), StringProperty)),
                PropertyData.ReadGuid(Property("ContainerId", new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2), PropertyData.GuidType)),
                OptionalString(Property("EnumeratorName", new(DeviceProperties, 24), StringProperty)),
                PropertyData.ReadGuid(Property("BusTypeGuid", new(DeviceProperties, 21), PropertyData.GuidType)),
                Number("BusNumber", 23), Number("Address", 30), Number("RemovalPolicy", 33));

            var instanceId = DeviceStrings.ReadString(instance);
            var present = PropertyData.Boolean(Property("IsPresent", new(BusProperties, 5), PropertyData.BooleanType));
            uint? locate = null;
            if (present is null && includeNonPresent && !string.IsNullOrWhiteSpace(instanceId))
            {
                cancellation.ThrowIfCancellationRequested();
                locate = Locate(out _, instanceId, 0); // CM_LOCATE_DEVNODE_NORMAL finds configured devices only.
                if (locate != 0)
                    issues.Add(new("CM_Locate_DevNode", PropertyReadState.ApiError, (int)locate.Value));
            }
            // Phantom devnodes routinely have no live CONFIGRET status.
            var lost = issues.Any(issue => issue.State == PropertyReadState.DeviceGone) ||
                result == NoSuchDevNode && (!includeNonPresent || present == true);
            var evidence = PresenceEvidence.Resolve(includeNonPresent, present, locate, lost);
            devices.Add(new Device(friendlyName, description, manufacturer, deviceClass, instanceId,
                hardware, compatible, new(result, result == 0 ? flags : null, problem, evidence.Disappeared), key, provider, version, inf)
            {
                Presence = evidence.Value,
                PresenceSource = evidence.Source,
                Topology = topology,
                Diagnostics = diagnostics,
                PropertyIssues = issues.ToArray()
            });
        }
    }

    private static (PropertyReadState State, int Error, byte[] Bytes) Read(ReadBytes read, uint expectedType)
    {
        byte[] bytes = [];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            fixed (byte* buffer = bytes)
            {
                if (read(buffer, (uint)bytes.Length, out var type, out var required) != 0)
                {
                    if (required > bytes.Length)
                        return (PropertyReadState.InvalidData, 0, []);
                    var data = bytes.AsSpan(0, (int)required);
                    var state = PropertyData.Validate(expectedType, type, data);
                    return (state, 0, state == PropertyReadState.Success ? data.ToArray() : []);
                }
                var error = Marshal.GetLastPInvokeError();
                if (error != InsufficientBuffer)
                    return (PropertyIssue.FromWindowsError(error), error, []);
                if (required <= bytes.Length || required > MaxPropertyBytes)
                    return (PropertyReadState.InvalidData, error, []);
                bytes = new byte[required];
            }
        }

        return (PropertyReadState.ApiError, InsufficientBuffer, []);
    }

    public static ComputerInfo Computer()
    {
        var version = Environment.OSVersion.Version;
        var name = version.Major == 10 ? version.Build >= 22000 ? "Windows 11" : "Windows 10" : "Windows";
        var manufacturer = "";
        var model = "";
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            manufacturer = bios?.GetValue("SystemManufacturer") as string ?? "";
            model = bios?.GetValue("SystemProductName") as string ?? "";
            using var windows = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (windows?.GetValue("InstallationType") is string installation && installation.StartsWith("Server", StringComparison.OrdinalIgnoreCase))
                name = "Windows Server";
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // OEM fields are optional.
        }

        return new($"{name} · {version.Major}.{version.Minor}.{version.Build}",
            RuntimeInformation.OSArchitecture.ToString(), manufacturer, model);
    }
}
