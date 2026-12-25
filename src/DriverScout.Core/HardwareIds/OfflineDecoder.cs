namespace DriverScout.Core;

public enum MatchPrecision { Unknown, Vendor, Product, Subsystem }

public sealed record DecodedHardware(string Id, string Bus, HardwareIdentity? Match, IReadOnlyList<SupportSite> Support)
{
    public MatchPrecision Precision => Match switch
    {
        { Subsystem: not null } => MatchPrecision.Subsystem,
        { Model: not null } => MatchPrecision.Product,
        { Vendor: not null } => MatchPrecision.Vendor,
        _ => MatchPrecision.Unknown
    };

    public string Describe(Labels labels)
    {
        var scope = Precision switch
        {
            MatchPrecision.Subsystem => labels.T("Подсистема", "Subsystem"),
            MatchPrecision.Product => labels.T("Модель по паре ID", "Product ID pair"),
            MatchPrecision.Vendor => labels.T("Только производитель", "Vendor only"),
            _ => labels.T("Нет совпадения", "No database match")
        };
        if (Bus == "HID" && Match is not null)
            scope += labels.T(" · По VID/PID USB, проверьте шину", " · USB VID/PID lookup, verify the bus");
        return string.Join(Environment.NewLine, new[] { $"{Bus} · {Id}", scope, Match?.Vendor, Match?.Model,
            Match?.Subsystem, Match is null ? null : $"{Match.Source} · {Match.Snapshot}" }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Concat(Support.Select(site => $"{labels.Support(site)}: {site.Url}")));
    }
}

public static class OfflineDecoder
{
    public static DecodedHardware Decode(string input, HardwareCatalog? catalog = null)
    {
        var id = input.Trim();
        if (id.Length == 0 || id.Length > ReportImport.MaxStringLength || id.Any(char.IsControl))
            throw new ArgumentException("Invalid hardware ID.");
        var bus = id.Split('\\', 2)[0].ToUpperInvariant();
        var key = bus == "HID" && id.StartsWith(@"HID\VID_", StringComparison.OrdinalIgnoreCase) ? @"USB\" + id[4..] : id;
        var match = (catalog ?? HardwareCatalog.Default).Identify([key]);
        // HDAUDIO vendor/device numbers identify codecs, not PCI products.
        var sample = new Device("", "", "", "", "", [key], [], new(null, null, 0));
        return new(id, bus is "PCI" or "USB" or "HID" or "HDAUDIO" ? bus : "—",
            match, OfficialSupport.Find(sample, new("", "", "", "")));
    }
}
