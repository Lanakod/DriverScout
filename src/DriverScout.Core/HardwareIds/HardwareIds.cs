using System.Text.RegularExpressions;

namespace DriverScout.Core;

public enum IdKind { Full, WithoutRevision, VendorDevice, Compatible, Name, Model, Computer }
public sealed record SearchId(string Value, IdKind Kind)
{
    public bool IsHardwareIdentifier => Kind is IdKind.Full or IdKind.WithoutRevision or IdKind.VendorDevice or IdKind.Compatible;
}

public static partial class HardwareIds
{
    public static IReadOnlyList<SearchId> Options(IEnumerable<string> hardwareIds,
        IEnumerable<string>? compatibleIds = null, string? name = null, string? model = null, string? computer = null)
    {
        var result = new List<SearchId>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var originals = hardwareIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
        void Add(string id, IdKind kind)
        {
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                result.Add(new(id, kind));
        }

        foreach (var id in originals)
            Add(id, IdKind.Full);

        foreach (var id in originals)
        {
            if (Derive(id) is not { } shorter)
                continue;
            Add(shorter.WithoutRevision, IdKind.WithoutRevision);
            Add(shorter.VendorDevice, IdKind.VendorDevice);
        }

        foreach (var id in compatibleIds ?? [])
            Add(id, IdKind.Compatible);

        if (originals.Length == 0 && name is not null)
            Add(name, IdKind.Name);
        if (model is not null)
            Add(model, IdKind.Model);
        if (computer is not null)
            Add(computer, IdKind.Computer);

        return result;
    }

    public static SearchId? Preferred(IReadOnlyList<SearchId> options, IdKind kind)
    {
        if (kind is IdKind.WithoutRevision or IdKind.VendorDevice)
        {
            foreach (var original in options.Where(id => id.Kind == IdKind.Full))
            {
                if (Derive(original.Value) is not { } shorter)
                    continue;
                var value = kind == IdKind.WithoutRevision ? shorter.WithoutRevision : shorter.VendorDevice;
                if (!value.Equals(original.Value, StringComparison.OrdinalIgnoreCase))
                    return options.First(id => id.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
            }
        }

        return options.FirstOrDefault(id => id.Kind == kind) ??
            options.FirstOrDefault(id => id.Kind == IdKind.Name) ?? options.FirstOrDefault();
    }

    internal static string RevisionIndependent(string id) => Derive(id)?.WithoutRevision ?? id;

    private static (string WithoutRevision, string VendorDevice)? Derive(string id)
    {
        var pci = Pci().Match(id);
        if (pci.Success)
            return (PciRevision().Replace(id, ""), pci.Value);
        var match = UsbOrHid().Match(id);
        if (!match.Success)
            match = HdAudio().Match(id);
        return match.Success ? (FourDigitRevision().Replace(id, ""), match.Value) : null;
    }

    [GeneratedRegex(@"^PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?=&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pci();

    [GeneratedRegex(@"^(?:USB|HID)\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}(?=&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UsbOrHid();

    [GeneratedRegex(@"^HDAUDIO\\FUNC_[0-9A-F]{2}&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}(?=&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HdAudio();

    [GeneratedRegex(@"&REV_[0-9A-F]{2}(?=&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PciRevision();

    [GeneratedRegex(@"&REV_[0-9A-F]{4}(?=&|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FourDigitRevision();
}
