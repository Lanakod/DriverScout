using System.ComponentModel;
using System.Runtime.InteropServices;
using DriverScout.Core;
using Microsoft.Win32;
using static DriverScout.Windows.SetupApi;

namespace DriverScout.Windows;

public static unsafe class WindowsDevices
{
    private const uint StringProperty = 0x12;
    private const uint StringListProperty = 0x2012;
    private const uint MaxPropertyBytes = 1024 * 1024;
    private const uint NoSuchDevNode = 0x0D;
    private static readonly Guid DeviceProperties = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    private static readonly Guid DriverProperties = new("A8B865DD-2E3D-4094-AD97-E593A70C75D6");

    private delegate int ReadBytes(byte* buffer, uint size, out uint type, out uint required);

    public static Device[] Scan(CancellationToken cancellation)
    {
        using var set = SetupDiGetClassDevsW(0, 0, 0, PresentAllClasses);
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

            var instance = ReadTracked("Device Instance ID", StringProperty,
                (byte* buffer, uint size, out uint type, out uint required) =>
                {
                    type = StringProperty;
                    var success = SetupDiGetDeviceInstanceIdW(set, info, (char*)buffer, size / 2, out var characters);
                    required = characters > MaxPropertyBytes / 2 ? MaxPropertyBytes + 1 : characters * 2;
                    return success;
                });

            var result = CM_Get_DevNode_Status(out var flags, out var problem, info.Node, 0);
            var gone = result == NoSuchDevNode || issues.Any(issue => issue.State == PropertyReadState.DeviceGone);
            devices.Add(new Device(friendlyName, description, manufacturer, deviceClass, DeviceStrings.ReadString(instance),
                hardware, compatible, new(result, result == 0 ? flags : null, problem, gone), key, provider, version, inf)
            {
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
                    if (type != expectedType)
                        return (PropertyReadState.InvalidType, 0, []);
                    if (required > bytes.Length || (required & 1) != 0)
                        return (PropertyReadState.InvalidData, 0, []);
                    return (PropertyReadState.Success, 0, bytes[..(int)required]);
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
