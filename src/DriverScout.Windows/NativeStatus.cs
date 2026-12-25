using System.Runtime.InteropServices;

namespace DriverScout.Windows;

internal static unsafe partial class NativeStatus
{
    // Use the already mapped NT message table; Win32 codes have a different meaning.
    private static readonly nint NtDll = GetModuleHandleW("ntdll.dll");

    internal static string? Message(uint status)
    {
        if (NtDll == 0)
            return null;
        const uint fromModule = 0x800, ignoreInserts = 0x200;
        var buffer = stackalloc char[2048];
        var length = FormatMessageW(fromModule | ignoreInserts, NtDll, status, 0, buffer, 2048, 0);
        return length == 0 ? null : new string(buffer, 0, (int)length).ReplaceLineEndings(" ").Trim();
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetModuleHandleW(string name);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint FormatMessageW(uint flags, nint module, uint code, uint language, char* buffer, uint size, nint arguments);
}
