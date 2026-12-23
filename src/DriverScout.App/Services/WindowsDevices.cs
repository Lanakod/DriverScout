using System.ComponentModel;
using System.Runtime.InteropServices;
using DriverScout.Core;
using Microsoft.Win32;
using static DriverScout.App.SetupApi;

namespace DriverScout.App;

internal static unsafe class WindowsDevices
{
    private enum RegistryProperty : uint
    {
        Description = 0, HardwareIds = 1, CompatibleIds = 2,
        Class = 7, DriverKey = 9, Manufacturer = 11, FriendlyName = 12
    }

    private const int RegistryString = 1;
    private const int RegistryMultiString = 7;
    private const int DevicePropertyString = 0x12;
    private const uint MaxPropertyBytes = 1024 * 1024;
    private static readonly Guid DriverProperties = new("A8B865DD-2E3D-4094-AD97-E593A70C75D6");
    private static readonly PropertyKey DriverVersion = new(DriverProperties, 3);
    private static readonly PropertyKey DriverInf = new(DriverProperties, 5);
    private static readonly PropertyKey DriverProvider = new(DriverProperties, 9);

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
                throw new Win32Exception(error);
            }

            byte[] RegistryValue(RegistryProperty property, uint expectedType) =>
                Read((byte* buffer, uint size, out uint type, out uint required) =>
                    SetupDiGetDeviceRegistryPropertyW(set, info, (uint)property, out type, buffer, size, out required),
                    expectedType);

            string RegistryText(RegistryProperty property) =>
                DeviceStrings.ReadString(RegistryValue(property, RegistryString));

            string DriverProperty(PropertyKey key) =>
                DeviceStrings.ReadString(Read((byte* buffer, uint size, out uint type, out uint required) =>
                    SetupDiGetDevicePropertyW(set, info, key, out type, buffer, size, out required, 0),
                    DevicePropertyString));

            var instance = Read((byte* buffer, uint size, out uint type, out uint required) =>
            {
                type = RegistryString;
                var success = SetupDiGetDeviceInstanceIdW(set, info, (char*)buffer, size / 2, out var characters);
                required = characters > MaxPropertyBytes / 2 ? MaxPropertyBytes + 1 : characters * 2;
                return success;
            }, RegistryString);

            var result = CM_Get_DevNode_Status(out var flags, out var problem, info.Node, 0);
            devices.Add(new(
                RegistryText(RegistryProperty.FriendlyName), RegistryText(RegistryProperty.Description),
                RegistryText(RegistryProperty.Manufacturer), RegistryText(RegistryProperty.Class),
                DeviceStrings.ReadString(instance),
                DeviceStrings.ReadMultiString(RegistryValue(RegistryProperty.HardwareIds, RegistryMultiString)),
                DeviceStrings.ReadMultiString(RegistryValue(RegistryProperty.CompatibleIds, RegistryMultiString)),
                new(result, flags, problem), RegistryText(RegistryProperty.DriverKey),
                DriverProperty(DriverProvider), DriverProperty(DriverVersion), DriverProperty(DriverInf)));
        }
    }

    private static byte[] Read(ReadBytes read, uint expectedType)
    {
        byte[] bytes = [];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            fixed (byte* buffer = bytes)
            {
                if (read(buffer, (uint)bytes.Length, out var type, out var required) != 0)
                    return type == expectedType && required <= bytes.Length ? bytes[..(int)required] : [];
                if (Marshal.GetLastPInvokeError() != InsufficientBuffer ||
                    required <= bytes.Length || required > MaxPropertyBytes)
                    return [];
                bytes = new byte[required];
            }
        }

        return [];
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
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // OEM fields are optional.
        }

        return new($"{name} · {version.Major}.{version.Minor}.{version.Build}",
            RuntimeInformation.OSArchitecture.ToString(), manufacturer, model);
    }
}
