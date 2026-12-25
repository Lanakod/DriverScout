using System.Text;
using System.Text.Json;
using DriverScout.Cli;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class DeepDiagnosticsTests
{
    private static readonly ComputerInfo Host = new("Windows 11", "X64", "OEM", "Sample");
    private static readonly Labels English = new("en");
    private const string Id = @"PCI\VEN_8086&DEV_15F3&SUBSYS_00038086&REV_01";
    private const string Instance = @"USB\VID_0BDA&PID_8153\SECRET123";
    private static readonly Device Example = new("Sample", "", "Manufacturer", "Net", Instance,
        [Id], [@"PCI\CC_0200"], new(0, DeviceStatus.HasProblem, 28), "PRIVATE-KEY", "Supplier", "1.2", "oem32.inf")
    {
        Identification = HardwareCatalog.Default.Identify([Id]),
        Diagnostics = new(0xC000000E, Id, uint.MaxValue, DateTimeOffset.UnixEpoch, "Driver", "Install.NT",
            "Bus", "DeviceService", "System text"),
        PropertyIssues = [new("DriverDate", PropertyReadState.InvalidType)]
    };

    private static LogAnalysis Analyze()
    {
        var log = $">>> [Device Install - {Instance}]\n>>> Section start 2026/12/02 11:15:12.123\n" +
            @"!!! C:\Users\PrivateUser\oem32.inf https://private.test/?token=PERSONAL 0xC000000E" +
            "\n<<< Section end 2026/12/02 11:16:00.001\n<<< [Exit status: FAILURE(0x00000005)]";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(log));
        return InstallationLog.Parse(stream, Instance, LogOrigin.Supplied, default);
    }

    [Fact]
    public void SchemaThreeRoundTripsWindowsPropertiesAndSanitizedHistory()
    {
        var log = Analyze();
        var report = Export(Example with { Installation = log.Summary with { ManualInstance = true } }, excerpt: true);
        Assert.DoesNotContain("PrivateUser", report);
        Assert.DoesNotContain("PERSONAL", report);
        Assert.DoesNotContain("SECRET123", report);
        Assert.DoesNotContain("PRIVATE-KEY", report);
        Assert.Contains("!!! 0xC000000E", report);
        var clone = Assert.Single(ReportImport.Parse(Encoding.UTF8.GetBytes(report)).Devices);
        Assert.Equal(Example.Diagnostics, clone.Diagnostics);
        Assert.Equal(Example.PropertyIssues, clone.PropertyIssues);
        Assert.Equal(DriverMatch.Hardware, clone.Diagnostics!.Match(clone));
        Assert.Equal(InstallOutcome.Failed, clone.Installation?.LastCompleted?.Outcome);
        Assert.Equal(5u, clone.Installation?.Last?.ExitCode);
        Assert.Equal(log.Summary.CheckedAt, clone.Installation?.CheckedAt);
        Assert.True(clone.Installation?.ManualInstance);
        Assert.Contains("Device identity is unconfirmed", string.Join(" ", clone.Installation!.Lines(English)));
        Assert.Equal(log.Summary.Last?.Started, clone.Installation?.Last?.Started);
        Assert.Equal(log.Summary.SanitizedExcerpt, clone.Installation?.SanitizedExcerpt);
        Assert.DoesNotContain("sanitizedExcerpt", Export(clone));
    }

    [Theory]
    [InlineData(ReportFormat.Html)]
    [InlineData(ReportFormat.Text)]
    [InlineData(ReportFormat.Csv)]
    [InlineData(ReportFormat.Json)]
    public void DefaultExportsExcludeLogExcerptAndSerialBearingMatches(ReportFormat format)
    {
        var log = Analyze();
        var row = Example with
        {
            Installation = log.Summary,
            Diagnostics = Example.Diagnostics! with { MatchingDeviceId = Instance, DriverDescription = "<script>alert(1)</script>" }
        };
        var report = Export(row, format);
        Assert.DoesNotContain("SECRET123", report);
        Assert.DoesNotContain("!!! 0xC000000E", report);
        Assert.DoesNotContain("sanitizedExcerpt", report);
        Assert.DoesNotContain("PERSONAL", report);
        Assert.DoesNotContain("PrivateUser", report);
        if (format == ReportFormat.Html)
            Assert.DoesNotContain("<script>", report);
        if (format != ReportFormat.Json)
            Assert.Contains("0xC000000E", report);
        Assert.Contains("!!! 0xC000000E", Export(row, format, true));
    }

    [Fact]
    public void ExportKeepsZeroAndUnknownSeparate()
    {
        var row = Example with { Diagnostics = new(0, DriverRank: 0) };
        var back = Assert.Single(ReportImport.Parse(Encoding.UTF8.GetBytes(Export(row))).Devices);
        Assert.Equal(0u, back.Diagnostics?.ProblemStatus);
        Assert.Equal(0u, back.Diagnostics?.DriverRank);
        Assert.Null(back.Diagnostics?.DriverDate);
        Assert.Equal(28u, back.Status.ProblemCode);
        var absent = Assert.Single(ReportImport.Parse(Encoding.UTF8.GetBytes(Export(row with { Diagnostics = null }))).Devices);
        Assert.Null(absent.Diagnostics);
        Assert.Null(absent.Installation);
    }

    [Theory]
    [InlineData("\"diagnostics\":{\"problemStatus\":-1}")]
    [InlineData("\"diagnostics\":{\"driverRank\":4294967296}")]
    [InlineData("\"diagnostics\":{\"driverDate\":\"bad\"}")]
    [InlineData("\"diagnostics\":{\"deviceService\":42}")]
    [InlineData("\"installation\":{\"origin\":\"local\",\"checkedAt\":\"2026-01-01T00:00:00Z\",\"state\":\"notFound\",\"limited\":false,\"sanitizedExcerpt\":[\"https://example.test/a\"]}")]
    public void RejectsUnsupportedDiagnosticValues(string item)
    {
        var json = "{\"schemaVersion\":3,\"source\":\"local\",\"scope\":\"all\",\"computer\":{},\"devices\":[" +
            "{\"name\":\"Sample\",\"hardwareIds\":[]," + item + "}]}";
        Assert.Throws<ReportImportException>(() => ReportImport.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("report-v1.json")]
    [InlineData("report-v2.json")]
    public async Task EarlierReportsRetainUnknownDiagnostics(string fixture)
    {
        var data = await ReportImport.ReadAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", fixture));
        Assert.All(data.Devices, d => { Assert.Null(d.Diagnostics); Assert.Null(d.Installation); });
    }

    [Fact]
    public void DecoderDistinguishesModelSubsystemAndUnmappedAudio()
    {
        using var pci = new StringReader("# Version: 2026.01.01\n8086  Vendor\n\t15f3  Ethernet\n\t\t8086 0003  Adapter\n");
        using var usb = new StringReader("# Version: usb-date\n0bda  USB Vendor\n\t8153  USB Product\n");
        var db = new HardwareCatalog(pci, usb);
        var exact = OfflineDecoder.Decode(Id, db);
        Assert.Equal("Adapter", exact.Match?.Subsystem);
        Assert.Contains("2026.01.01", exact.Describe(English));
        Assert.Contains(exact.Support, site => site.Name == "Intel");
        Assert.Equal("USB Product", OfflineDecoder.Decode(@"HID\VID_0BDA&PID_8153&MI_01", db).Match?.Model);
        Assert.Equal("USB Product", OfflineDecoder.Decode(@"USB\VID_0BDA&PID_8153", db).Match?.Model);
        Assert.Null(OfflineDecoder.Decode(@"HDAUDIO\FUNC_01&VEN_8086&DEV_15F3", db).Match);
        Assert.Null(OfflineDecoder.Decode(@"USB\VID_FFFF&PID_FFFF", db).Match);
        Assert.Throws<ArgumentException>(() => OfflineDecoder.Decode("X\0", db));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TicketAllowsOmissionAndDropsPathsInstanceAndEndpoints(bool markdown)
    {
        var row = Example with
        {
            Description = @"C:\Users\Joe",
            Manufacturer = "https://example.test/?secret=42",
            HardwareIds = [Id, Instance, @"USB\VID_0001&PID_0002&SN_SECRET123"],
            Installation = Analyze().Summary
        };
        var sections = SupportCard.Fields(row, Host with { Model = "ADMINPC" }, English, "0.1.5", DateTimeOffset.UnixEpoch, true);
        var ticket = SupportCard.Render(sections, sections.Keys.Where(k => k != TicketField.Name), markdown);
        foreach (var value in new[] { "Sample", "SECRET123", "PRIVATE-KEY", "://", "ADMINPC", "Joe", "PERSONAL" })
            Assert.DoesNotContain(value, ticket);
        Assert.Contains("0xC000000E", ticket);
        Assert.Contains("1970-01-01", ticket);
        Assert.Contains("0.1.5", ticket);
        Assert.Contains("oem32.inf", ticket);
        Assert.Contains("Report", ticket);
        Assert.Contains(Id, ticket);
    }

    [Fact]
    public void PreviewShowsActualProviderTargetAndAuthority()
    {
        var target = new SearchTarget("Windows 7", "x86");
        var thirdParty = new SearchProvider("private", "Example", "https://custom.example/?q={id}", ProviderCategory.ThirdParty);
        var hardware = new SearchId(Id, IdKind.Full);
        var preview = Assert.IsType<QueryPreview>(QueryPreview.Create(thirdParty, hardware, target));
        Assert.True(preview.Custom);
        Assert.Equal("custom.example", preview.Domain);
        Assert.Equal(Id + " Windows 7 x86", preview.Query);
        Assert.Equal(thirdParty.BuildSearch(hardware, target), preview.Url);
        Assert.Equal(Id, preview.HardwareId);
        Assert.Contains("CUSTOM DESTINATION", preview.Describe(English));
        Assert.Null(QueryPreview.Create(thirdParty with { Template = "http://example.test/{id}" }, hardware, target));
        var catalog = SearchProvider.BuiltIn.Single(p => p.Key == "catalog");
        var raw = Assert.IsType<QueryPreview>(QueryPreview.Create(catalog, hardware, target));
        Assert.Equal(Id, raw.Query);
        Assert.Empty(raw.Target);
        Assert.False(raw.Custom);
        Assert.Null(catalog.BuildSearch(new(Instance, IdKind.Full), target));
        Assert.Null(QueryPreview.Create(catalog, new("Device name", IdKind.Name), target));
    }

    [Theory]
    [InlineData(DeviceOrder.Name)]
    [InlineData(DeviceOrder.Class)]
    [InlineData(DeviceOrder.Manufacturer)]
    [InlineData(DeviceOrder.State)]
    [InlineData(DeviceOrder.ProblemCode)]
    [InlineData(DeviceOrder.Count)]
    public void SortingIsStableAndPreservesGroupMembership(DeviceOrder order)
    {
        var high = Example with { FriendlyName = "Z", Class = "Z", Manufacturer = "Z", Status = new(0, DeviceStatus.HasProblem, 43) };
        Device[] source = [high, high with { InstanceId = "second" }, Example with { FriendlyName = "A", Manufacturer = "A" }];
        var groups = DeviceGroups.Create(source).ToArray();
        var asc = DeviceGroups.Sort(groups, order, false).ToArray();
        var desc = DeviceGroups.Sort(groups, order, true).ToArray();
        Assert.Equal(2, asc.Length);
        Assert.Single(asc[0].Devices);
        Assert.Equal(2, desc[0].Devices.Count);
        Assert.Same(high, source[0]);
        Assert.Same(high, desc[0].Devices[0]);
        Assert.Equal("second", desc[0].Devices[1].InstanceId);
        Assert.Equal(groups, DeviceGroups.Sort(groups, DeviceOrder.Original, false));
    }

    [Fact]
    public void ReadOnlySessionNeitherCreatesNorModifiesSettings()
    {
        var dir = Directory.CreateTempSubdirectory("DriverScout-settings-");
        try
        {
            var path = Path.Combine(dir.FullName, "driverscout.json");
            var settings = new Settings { NoSaveSettings = true };
            settings.Save(path);
            Assert.Empty(dir.GetFiles());
            File.WriteAllText(path, "{\"language\":\"en\"}");
            var loaded = Settings.Load(path, out _);
            loaded.NoSaveSettings = true;
            loaded.Language = "ru";
            loaded.Save(path);
            Assert.Equal("{\"language\":\"en\"}", File.ReadAllText(path));
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task CliDecodeIsOfflineAndDiagnosticsReadsLogsOnlyWhenRequested()
    {
        var reads = 0;
        var scans = 0;
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var commands = new Commands(output, errors, _ => { scans++; return [Example]; }, () => Host, "0.1.5",
            (_, _, _, _) => { reads++; return Task.FromResult(Analyze()); });
        Assert.Equal(0, await commands.RunAsync(["decode", "--id", Id + "\n" + @"USB\VID_0BDA&PID_8153", "--format", "json"]));
        using var decoded = JsonDocument.Parse(output.ToString());
        Assert.Equal(2, decoded.RootElement.GetArrayLength());
        Assert.Equal(0, scans);
        output.GetStringBuilder().Clear();
        Assert.Equal(0, await commands.RunAsync(["diagnostics", "--instance-id", Instance, "--format", "json"]));
        Assert.Equal(0, reads);
        Assert.DoesNotContain("SECRET123", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(0, await commands.RunAsync(["diagnostics", "--instance-id", Instance, "--setupapi-log", "--format", "json"]));
        Assert.Equal(1, reads);
        Assert.DoesNotContain("sanitizedExcerpt", output.ToString());
        Assert.Contains("installation", output.ToString());
        Assert.Equal(2, await commands.RunAsync(["diagnostics", "--instance-id", Instance, "--setupapi-log", "--input", "report.json"]));
        Assert.Equal(2, scans);
        Assert.Empty(errors.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1));
    }

    private static string Export(Device device, ReportFormat format = ReportFormat.Json, bool excerpt = false) =>
        Reports.Render(format, Host, [device], [], English, options: new(ReportScope.All, IncludeLogExcerpt: excerpt));
}
