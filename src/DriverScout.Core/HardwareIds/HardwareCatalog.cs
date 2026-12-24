using System.Globalization;
using System.IO.Compression;

namespace DriverScout.Core;

public sealed record HardwareIdentity(string Source, string Snapshot, string VendorId, string? DeviceId,
    string? SubsystemId, string? Vendor, string? Model, string? Subsystem)
{
    public string? ModelQuery => (Subsystem ?? Model) is { } model
        ? string.Join(' ', new[] { Vendor, model }.Where(value => !string.IsNullOrWhiteSpace(value))) : null;
}

public sealed class HardwareCatalog
{
    private sealed class Database(string name)
    {
        internal readonly string Name = name;
        internal string Snapshot = "";
        internal readonly Dictionary<ushort, string> Vendors = [];
        internal readonly Dictionary<(ushort, ushort), string> Products = [];
        internal readonly Dictionary<(ushort, ushort, uint), string> Subsystems = [];
    }

    private static readonly Lazy<HardwareCatalog> Embedded = new(LoadEmbedded);
    private readonly Database _pci;
    private readonly Database _usb;

    public HardwareCatalog(TextReader pci, TextReader usb)
    {
        _pci = Parse("pci.ids", pci);
        _usb = Parse("usb.ids", usb);
    }

    // Call once on the scan worker rather than when a row is rendered.
    public static HardwareCatalog Default => Embedded.Value;

    public static Device[] Enrich(IEnumerable<Device> devices, CancellationToken cancellation = default) =>
        devices.Select(device =>
        {
            cancellation.ThrowIfCancellationRequested();
            return device with { Identification = Default.Identify(device.HardwareIds) };
        }).ToArray();

    public HardwareIdentity? Identify(IEnumerable<string> identifiers)
    {
        HardwareIdentity? best = null;
        var bestRank = 0;
        foreach (var id in identifiers)
        {
            if (!HardwareKey.TryParse(id, out var key))
                continue;
            var database = key.Bus == HardwareBus.Pci ? _pci : _usb;
            var vendor = database.Vendors.GetValueOrDefault(key.Vendor);
            var product = key.Product is { } code ? database.Products.GetValueOrDefault((key.Vendor, code)) : null;
            var subsystem = key.Product is { } device && key.PciSubsystem is { } sub
                ? database.Subsystems.GetValueOrDefault((key.Vendor, device, sub)) : null;
            var rank = subsystem is not null ? 3 : product is not null ? 2 : vendor is not null ? 1 : 0;
            if (rank <= bestRank)
                continue;
            best = new(database.Name, database.Snapshot, key.Vendor.ToString("X4"), key.Product?.ToString("X4"),
                key.PciSubsystem?.ToString("X8"), vendor, product, subsystem);
            bestRank = rank;
            if (rank == 3)
                break;
        }

        return best;
    }

    private static HardwareCatalog LoadEmbedded()
    {
        static StreamReader Open(string resource)
        {
            var stream = typeof(HardwareCatalog).Assembly.GetManifestResourceStream("DriverScout.Data." + resource)
                ?? throw new InvalidOperationException($"Missing hardware database resource: {resource}");
            return new(new GZipStream(stream, CompressionMode.Decompress));
        }
        using var pci = Open("pci.ids.gz");
        using var usb = Open("usb.ids.gz");
        return new(pci, usb);
    }

    private static Database Parse(string name, TextReader input)
    {
        var database = new Database(name);
        ushort? vendor = null;
        ushort? product = null;
        while (input.ReadLine() is { } line)
        {
            var fields = line.AsSpan().Trim();
            if (fields.IsEmpty)
                continue;
            if (fields[0] == '#')
            {
                var header = fields[1..].TrimStart();
                if (header.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
                    database.Snapshot = header["Version:".Length..].Trim().ToString();
                else if (database.Snapshot.Length == 0 && header.StartsWith("Date:", StringComparison.OrdinalIgnoreCase))
                    database.Snapshot = header["Date:".Length..].Trim().ToString();
                continue;
            }
            if (line.StartsWith("C ", StringComparison.Ordinal))
                break; // Class, subclass and protocol IDs use a separate namespace.

            var indent = line.Length - line.AsSpan().TrimStart('\t').Length;
            if (indent == 0)
            {
                vendor = null;
                product = null;
                if (ReadId(ref fields, out var id) && !fields.IsEmpty)
                {
                    vendor = id;
                    database.Vendors.TryAdd(id, fields.ToString());
                }
            }
            else if (indent == 1)
            {
                product = null;
                if (vendor is { } parent && ReadId(ref fields, out var id) && !fields.IsEmpty)
                {
                    product = id;
                    database.Products.TryAdd((parent, id), fields.ToString());
                }
            }
            else if (indent == 2 && name == "pci.ids" && vendor is { } parent && product is { } device &&
                ReadId(ref fields, out var subVendor) && ReadId(ref fields, out var subDevice) && !fields.IsEmpty)
            {
                // In pci.ids the subsystem vendor is first. Windows SUBSYS puts the device in the high word.
                var subsystem = (uint)subDevice << 16 | subVendor;
                database.Subsystems.TryAdd((parent, device, subsystem), fields.ToString());
            }
        }
        return database;
    }

    private static bool ReadId(ref ReadOnlySpan<char> fields, out ushort value)
    {
        value = 0;
        if (fields.Length < 5 || !char.IsWhiteSpace(fields[4]) ||
            !ushort.TryParse(fields[..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
            return false;
        fields = fields[4..].TrimStart();
        return true;
    }
}
