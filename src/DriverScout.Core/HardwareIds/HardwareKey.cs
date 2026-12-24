using System.Globalization;

namespace DriverScout.Core;

public enum HardwareBus { Pci, Usb }

public readonly record struct HardwareKey(HardwareBus Bus, ushort Vendor, ushort? Product, uint? PciSubsystem)
{
    public static bool TryParse(string value, out HardwareKey key)
    {
        key = default;
        var pci = value.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase);
        if (!pci && !value.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            return false;

        var fields = value[4..].Split('&');
        var vendorPrefix = pci ? "VEN_" : "VID_";
        if (!TryField(fields[0], vendorPrefix, 4, out var vendor))
            return false;

        var productPrefix = pci ? "DEV_" : "PID_";
        ushort? product = fields.Length > 1 && TryField(fields[1], productPrefix, 4, out var productValue)
            ? (ushort)productValue : null;
        uint? subsystem = null;
        if (pci && product.HasValue)
        {
            foreach (var field in fields.Skip(2))
            {
                if (TryField(field, "SUBSYS_", 8, out var parsed))
                {
                    subsystem = parsed;
                    break;
                }
            }
        }

        key = new(pci ? HardwareBus.Pci : HardwareBus.Usb, (ushort)vendor, product, subsystem);
        return true;
    }

    private static bool TryField(string value, string prefix, int length, out uint number)
    {
        number = 0;
        return value.Length == prefix.Length + length &&
            value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(value.AsSpan(prefix.Length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number);
    }
}
