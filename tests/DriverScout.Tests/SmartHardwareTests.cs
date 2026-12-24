using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class SmartHardwareTests
{
    private static readonly ComputerInfo Computer = new("Windows 11", "X64", "Dell Inc.", "Test PC");
    private const string Pci = @"PCI\VEN_8086&DEV_15F3&SUBSYS_00038086&REV_03";
    private const string Usb = @"USB\VID_0BDA&PID_8153&MI_01";
    private static readonly Device Sample = new("Original name", "Original description", "Original vendor", "Net",
        "PRIVATE-SERIAL", [Pci, Usb], [@"PCI\CC_0200"], new(0, DeviceStatus.HasProblem, 28));

    [Fact]
    public void CatalogUsesExactSubsystemAndNeverGuessesAProduct()
    {
        using var pci = new StringReader("# Version: test\n8086  Vendor\n\t15f3  Ethernet\n\t\t8086 0003  Adapter\nbad-vendor\n\t0002  Invalid\nC 02  Class\n\t0004  Invalid\n");
        using var usb = new StringReader("# Version: sample\n0bda  USB Vendor\n\t8153  USB Product\n");
        var catalog = new HardwareCatalog(pci, usb);
        var match = Assert.IsType<HardwareIdentity>(catalog.Identify([Pci]));
        Assert.Equal(("Vendor", "Ethernet", "Adapter", "00038086"), (match.Vendor, match.Model, match.Subsystem, match.SubsystemId));
        Assert.Equal("Vendor Adapter", match.ModelQuery);
        Assert.Equal("test", match.Snapshot);
        Assert.Null(catalog.Identify([Pci.Replace("00038086", "00048086")])?.Subsystem);
        Assert.Null(catalog.Identify([@"PCI\VEN_8086&DEV_0002"])?.Model);
        Assert.Null(catalog.Identify([@"PCI\VEN_8086&DEV_0004"])?.Model);
        Assert.Equal("USB Product", catalog.Identify([Usb])?.Model);
        Assert.Equal("Vendor", catalog.Identify([@"PCI\VEN_8086"])?.Vendor);
        Assert.Null(catalog.Identify([@"USB\DEVICE_DESCRIPTOR_FAILURE", @"PCI\VEN_80861&DEV_15F3"]));
    }

    [Fact]
    public void BundledSnapshotsExposeTheirProvenance()
    {
        var pci = Assert.IsType<HardwareIdentity>(HardwareCatalog.Default.Identify([Pci]));
        Assert.Equal("pci.ids", pci.Source);
        Assert.Contains("I225-V", pci.Subsystem);
        var usb = Assert.IsType<HardwareIdentity>(HardwareCatalog.Default.Identify([Usb]));
        Assert.Equal("usb.ids", usb.Source);
        Assert.Contains("RTL8153", usb.Model);
        Assert.Matches(@"\d{4}\.\d{2}\.\d{2}", pci.Snapshot);
        Assert.Matches(@"\d{4}\.\d{2}\.\d{2}", usb.Snapshot);
    }

    [Theory]
    [InlineData(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0892&SUBSYS_10438445&REV_1003",
        @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0892&SUBSYS_10438445", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0892")]
    [InlineData(@"HID\VID_0BDA&PID_8153&REV_0100&MI_02&COL01",
        @"HID\VID_0BDA&PID_8153&MI_02&COL01", @"HID\VID_0BDA&PID_8153")]
    public void AccurateOptionKeepsFunctionInterfaceAndCollection(string original, string accurate, string generic)
    {
        var options = HardwareIds.Options([original], [@"USB\Class_03"], model: "Part", computer: "Dell Test PC");
        Assert.Equal(new[] { original, accurate, generic, @"USB\Class_03", "Part", "Dell Test PC" },
            options.Select(option => option.Value));
        Assert.Equal(new[] { IdKind.Full, IdKind.WithoutRevision, IdKind.VendorDevice, IdKind.Compatible, IdKind.Model, IdKind.Computer },
            options.Select(option => option.Kind));
    }

    [Fact]
    public void IdentifierOnlyProvidersKeepRawIdsWhenAnExplicitTargetIsSet()
    {
        var target = SearchTarget.Resolve(Computer, TargetOs.Windows81, TargetArchitecture.Arm64);
        var original = new SearchId(Pci, IdKind.Full);
        var model = new SearchId("Ethernet & audio", IdKind.Model);
        foreach (var provider in SearchProvider.BuiltIn.Where(p => p.Key is "catalog" or "driver-ru"))
        {
            Assert.Equal(provider.Build(Pci), provider.BuildSearch(original, target));
            Assert.Null(provider.BuildSearch(model, target));
        }

        Assert.Equal("Windows 8.1 arm64", target.Display);
        Assert.Equal("Windows 11 x64", SearchTarget.Resolve(Computer).Display);
        Assert.Equal("Windows Server", SearchTarget.Resolve(Computer, TargetOs.WindowsServer, TargetArchitecture.None).Display);
        Assert.Empty(SearchTarget.Resolve(Computer, TargetOs.None, TargetArchitecture.None).Display);
        var google = SearchProvider.BuiltIn.Single(p => p.Key == "google");
        Assert.Equal(google.Build("Ethernet & audio Windows 8.1 arm64"), google.BuildSearch(model, target));
        Assert.Equal(google.Build(Pci), google.BuildSearch(original, SearchTarget.Unspecified));
    }

    [Fact]
    public void OfficialSourcesAreScopedAndRejectUnrecognizedVendors()
    {
        var sources = OfficialSupport.Find(Sample, Computer);
        Assert.Contains(sources, site => site.Name == "Dell" && site.Scope == SupportScope.Computer);
        Assert.Contains(sources, site => site.Name == "Intel" && site.Scope == SupportScope.Component);
        var usb = Sample with { HardwareIds = [@"USB\VID_174C&PID_1234"] };
        var site = Assert.Single(OfficialSupport.Find(usb, Computer with { Manufacturer = "Dell impersonator" }));
        Assert.Equal("ASMedia", site.Name);
        Assert.StartsWith("https://", site.Url);
        Assert.Empty(OfficialSupport.Find(Sample with { HardwareIds = [@"USB\DEVICE_DESCRIPTOR_FAILURE"] },
            Computer with { Manufacturer = "" }));
    }

    [Theory]
    [InlineData(ReportScope.MissingDriver, 1)]
    [InlineData(ReportScope.Actionable, 2)]
    [InlineData(ReportScope.AllProblems, 3)]
    [InlineData(ReportScope.CurrentFilter, 1)]
    [InlineData(ReportScope.All, 5)]
    public void ReportsRespectScopesIncludingUnavailableStatus(ReportScope scope, int count)
    {
        var unknown = Sample with { Status = new(0, DeviceStatus.HasProblem, 28, Disappeared: true) };
        Device[] devices = [Sample, Sample with { Status = new(0, DeviceStatus.HasProblem, 10) },
            Sample with { Status = new(0, DeviceStatus.HasProblem, 22) }, unknown, Sample with { Status = new(0, 0, 0) }];
        using var report = JsonDocument.Parse(Reports.Render(ReportFormat.Json, Computer, devices,
            SearchProvider.BuiltIn, new("en"), options: new(scope, CurrentDevices: [unknown])));
        var rows = report.RootElement.GetProperty("devices");
        Assert.Equal(count, rows.GetArrayLength());
        if (scope == ReportScope.CurrentFilter)
        {
            Assert.Equal("unknown", rows[0].GetProperty("state").GetString());
            Assert.False(rows[0].TryGetProperty("problemCode", out _));
        }
    }

    [Fact]
    public void RichReportsKeepProvenanceAndEscapeNewFields()
    {
        var identification = HardwareCatalog.Default.Identify([Pci])! with { Model = "<img onerror=alert(1)>", Vendor = "=formula" };
        var device = Sample with { Identification = identification };
        var scanned = DateTimeOffset.Parse("2026-12-24T11:00:00Z");
        var options = new ReportOptions(AppVersion: "0.1.3", ScannedAt: scanned);
        string Render(ReportFormat format) =>
            Reports.Render(format, Computer, [device], SearchProvider.BuiltIn, new("en"), options: options);
        using var json = JsonDocument.Parse(Render(ReportFormat.Json));
        var root = json.RootElement;
        Assert.Equal(2, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("0.1.3", root.GetProperty("appVersion").GetString());
        Assert.Equal(scanned, root.GetProperty("scannedAt").GetDateTimeOffset());
        Assert.Equal("Windows 11", root.GetProperty("target").GetProperty("windows").GetString());
        var row = root.GetProperty("devices")[0];
        Assert.Equal("Original name", row.GetProperty("name").GetString());
        Assert.Equal("pci.ids", row.GetProperty("identification").GetProperty("source").GetString());
        Assert.Equal(2, row.GetProperty("officialSources").GetArrayLength());
        var urls = row.GetProperty("searches").EnumerateArray().SelectMany(group => group.GetProperty("links").EnumerateArray())
            .Select(link => link.GetProperty("url").GetString()).ToArray();
        Assert.Equal(urls.Length, urls.Distinct().Count());
        Assert.True(urls.Length > SearchProvider.BuiltIn.Count);
        Assert.False(row.TryGetProperty("instanceId", out _));
        var html = Render(ReportFormat.Html);
        Assert.Contains("&lt;img onerror=alert(1)&gt;", html);
        Assert.DoesNotContain("<img onerror=", html);
        Assert.DoesNotContain("PRIVATE-SERIAL", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains(Pci.Replace("&", "&amp;"), html);
        Assert.Contains(Usb.Replace("&", "&amp;"), html);
        Assert.Contains("\"'=formula\"", Render(ReportFormat.Csv));
    }

    [Theory]
    [InlineData(1168, PropertyReadState.Missing)]
    [InlineData(433, PropertyReadState.DeviceGone)]
    [InlineData(1167, PropertyReadState.DeviceGone)]
    [InlineData(unchecked((int)0xE000020B), PropertyReadState.DeviceGone)]
    [InlineData(5, PropertyReadState.ApiError)]
    [InlineData(13, PropertyReadState.ApiError)]
    public void NativePropertyClassificationDistinguishesAbsenceAndReadErrors(int code, PropertyReadState expected) =>
        Assert.Equal(expected, PropertyIssue.FromWindowsError(code));
}
