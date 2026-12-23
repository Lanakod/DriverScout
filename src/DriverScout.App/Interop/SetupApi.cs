using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DriverScout.App;

internal static unsafe partial class SetupApi
{
    internal const uint PresentAllClasses = 0x06;
    internal const int InsufficientBuffer = 122;
    internal const int NoMoreItems = 259;

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInfo
    {
        internal uint Size;
        internal Guid ClassGuid;
        internal uint Node;
        internal nuint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid format, uint id)
    {
        private readonly Guid _format = format;
        private readonly uint _id = id;
    }

    internal sealed class DeviceSet : SafeHandleMinusOneIsInvalid
    {
        public DeviceSet() : base(ownsHandle: true) { }
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle) != 0;
    }

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial DeviceSet SetupDiGetClassDevsW(nint classGuid, nint enumerator, nint window, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiEnumDeviceInfo(DeviceSet set, uint index, ref DeviceInfo info);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiGetDeviceRegistryPropertyW(DeviceSet set, in DeviceInfo info, uint property,
        out uint type, byte* buffer, uint size, out uint required);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiGetDevicePropertyW(DeviceSet set, in DeviceInfo info, in PropertyKey key,
        out uint type, byte* buffer, uint size, out uint required, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiGetDeviceInstanceIdW(DeviceSet set, in DeviceInfo info, char* buffer,
        uint size, out uint required);

    [LibraryImport("setupapi.dll")]
    private static partial int SetupDiDestroyDeviceInfoList(nint set);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Get_DevNode_Status(out uint flags, out uint problem, uint node, uint reserved);
}
