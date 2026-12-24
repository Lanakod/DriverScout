namespace DriverScout.Core;

public enum SupportScope { Computer, Component }
public sealed record SupportSite(string Name, string Url, SupportScope Scope);

public static class OfficialSupport
{
    private sealed record Vendor(SupportSite Site, ushort[] Pci, ushort[] Usb);
    private sealed record Oem(SupportSite Site, string[] Names);

    private static readonly Vendor[] Components =
    [
        Part("Intel", "https://www.intel.com/content/www/us/en/download-center/home.html", [0x8086], [0x8087]),
        Part("AMD", "https://www.amd.com/en/support/download/drivers.html", [0x1002, 0x1022], [0x0438]),
        Part("NVIDIA", "https://www.nvidia.com/en-us/drivers/", [0x10DE], [0x0955]),
        Part("Realtek", "https://www.realtek.com/Download/", [0x10EC], [0x0BDA]),
        Part("Qualcomm", "https://www.qualcomm.com/support", [0x168C, 0x17CB], [0x05C6]),
        Part("MediaTek", "https://www.mediatek.com/sustainability/global-presence/customer-services", [0x14C3], [0x0E8D]),
        Part("Broadcom", "https://www.broadcom.com/support/download-search", [0x14E4], [0x0A5C]),
        Part("Marvell", "https://www.marvell.com/support/downloads.html", [0x11AB], [0x1286]),
        Part("ASMedia", "https://www.asmedia.com.tw/contactus.html", [0x1B21], [0x174C]),
        Part("VIA", "https://www.viatech.com/en/support/drivers/", [0x1106], [0x040D]),
        Part("Creative", "https://support.creative.com/", [0x1102], [0x041E])
    ];

    private static readonly Oem[] Computers =
    [
        System("Lenovo", "https://pcsupport.lenovo.com/us/en/", "Lenovo Group Limited"),
        System("Dell", "https://www.dell.com/support/home/", "Dell Inc.", "Dell Computer Corporation"),
        System("HP", "https://support.hp.com/us-en/drivers", "HP Inc.", "Hewlett-Packard", "Hewlett Packard"),
        System("ASUS", "https://www.asus.com/support/download-center/", "ASUSTeK COMPUTER INC."),
        System("Gigabyte", "https://www.gigabyte.com/Support", "Gigabyte Technology Co., Ltd."),
        System("MSI", "https://www.msi.com/support/download", "Micro-Star International Co., Ltd.", "Micro-Star International"),
        System("Acer", "https://www.acer.com/us-en/gateway/support/drivers-and-manuals", "Acer Inc."),
        System("Samsung", "https://www.samsung.com/support/", "Samsung Electronics Co., Ltd.", "Samsung Electronics"),
        System("Microsoft", "https://support.microsoft.com/en-us/surface/", "Microsoft Corporation"),
        System("Fujitsu", "https://support.ts.fujitsu.com/", "Fujitsu Limited", "Fujitsu Technology Solutions"),
        System("Dynabook", "https://support.dynabook.com/drivers", "Dynabook Inc.", "Toshiba", "Toshiba Corporation")
    ];

    public static IReadOnlyList<SupportSite> Find(Device device, ComputerInfo computer)
    {
        var manufacturer = Normalize(computer.Manufacturer);
        var oem = Computers.FirstOrDefault(entry => entry.Names.Contains(manufacturer, StringComparer.Ordinal));
        var component = Component(device.HardwareIds) ?? Component(device.CompatibleIds);
        var sites = new List<SupportSite>(2);
        if (oem is not null)
            sites.Add(oem.Site);
        if (component is not null && component.Site.Url != oem?.Site.Url)
            sites.Add(component.Site);
        return sites;
    }

    private static Vendor? Component(IEnumerable<string> identifiers)
    {
        foreach (var id in identifiers)
        {
            if (HardwareKey.TryParse(id, out var key))
                return Components.FirstOrDefault(entry => (key.Bus == HardwareBus.Pci ? entry.Pci : entry.Usb).Contains(key.Vendor));
        }
        return null;
    }

    private static Vendor Part(string name, string url, ushort[] pci, ushort[] usb) =>
        new(new(name, url, SupportScope.Component), pci, usb);

    private static Oem System(string name, string url, params string[] aliases) =>
        new(new(name, url, SupportScope.Computer), [Normalize(name), .. aliases.Select(Normalize)]);

    private static string Normalize(string name) =>
        new(name.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
