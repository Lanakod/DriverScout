using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DriverScout.Core;

namespace DriverScout.Windows;

/// <summary>One cfgmgr32 registration. No instance strings or event buffers escape the callback.</summary>
public sealed unsafe partial class PnpNotifications : IDisposable
{
    // cfgmgr32.h: four DWORDs followed by a union whose largest member is WCHAR[200].
    [StructLayout(LayoutKind.Sequential)]
    private struct Filter
    {
        internal uint Size;
        internal uint Flags;
        internal uint Type;
        internal uint Reserved;
        internal fixed char InstanceId[200];
    }

    private static readonly ConcurrentDictionary<nint, HardwareSession> Targets = new();
    private static long _counter;
    private readonly nint _cookie = (nint)Interlocked.Increment(ref _counter);
    private nint _registration;

    private PnpNotifications() { }

    public static PnpNotifications? Start(HardwareSession session, out uint? result)
    {
        result = null;
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2))
            return null;

        var registration = new PnpNotifications();
        if (!Targets.TryAdd(registration._cookie, session))
            return null;
        try
        {
            var filter = new Filter
            {
                Size = (uint)sizeof(Filter),
                Flags = 2, // CM_NOTIFY_FILTER_FLAG_ALL_DEVICE_INSTANCES
                Type = 2 // CM_NOTIFY_FILTER_TYPE_DEVICEINSTANCE
            };
            result = CM_Register_Notification(in filter, registration._cookie, &Callback, out var handle);
            if (result != 0 || handle == 0)
                return null;
            registration._registration = handle;
            return registration;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
        finally
        {
            if (registration._registration == 0)
                Targets.TryRemove(registration._cookie, out _);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Callback(nint notification, nint context, uint action, nint data, uint length)
    {
        try
        {
            HardwareAction? kind = action switch
            {
                7 => HardwareAction.Enumerated,
                8 => HardwareAction.Started,
                9 => HardwareAction.Removed,
                _ => null
            };
            if (kind.HasValue && Targets.TryGetValue(context, out var target))
                target.Record(kind.Value);
        }
        catch (Exception) { /* No managed exceptions across the Windows callback boundary. */ }
        return 0; // ERROR_SUCCESS, never veto a request
    }

    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _registration, 0);
        if (handle == 0)
            return;
        // The cookie is never dereferenced. Even a late notification cannot use a freed GCHandle.
        Targets.TryRemove(_cookie, out _);
        _ = CM_Unregister_Notification(handle);
    }

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Register_Notification(in Filter filter, nint context,
        delegate* unmanaged[Stdcall]<nint, nint, uint, nint, uint, uint> callback, out nint registration);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Unregister_Notification(nint registration);
}
