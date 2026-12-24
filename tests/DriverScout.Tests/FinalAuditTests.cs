using System.Text;
using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class FinalAuditTests
{
    private static readonly Labels English = new("en");
    private static readonly ComputerInfo Computer = new("Windows 11", "X64", "Acer", "Test PC");
    private const string Pci = @"PCI\VEN_8086&DEV_15F3";
    private static readonly Device Device = new("Ethernet controller", "Ethernet controller", "Intel", "Net",
        @"PCI\VEN_8086&DEV_15F3\4&100", [Pci], [@"PCI\CC_0200"], new(0, DeviceStatus.HasProblem, 28, false));

    [Fact]
    public void SchemaThreeRoundTripsObservedDiagnosticsAndPreservesAbsence()
    {
        var native = Device with
        {
            DriverKey = @"{CLASS}\0001",
            DriverProvider = "Vendor",
            DriverVersion = "",
            DriverInf = "oem1.inf",
            PropertyIssues = [new("Hardware IDs", PropertyReadState.ApiError, unchecked((int)0xE000020B)),
                new("Driver version", PropertyReadState.InvalidType)]
        };
        var unavailable = Device with
        {
            Status = new(13, null, 0, Disappeared: true),
            PropertyIssues = []
        };
        var snapshot = Snapshot([native, unavailable]);
        var content = Render(ReportFormat.Json, snapshot, includeIds: true, includeKey: true);
        using var document = JsonDocument.Parse(content);
        var first = document.RootElement.GetProperty("devices")[0];
        Assert.Equal(0x400u, first.GetProperty("dnStatus").GetUInt32());
        Assert.Equal(0u, first.GetProperty("configRet").GetUInt32());
        Assert.False(first.GetProperty("disappeared").GetBoolean());
        var imported = Parse(content);
        AssertNative(imported);
        AssertNative(Parse(Render(ReportFormat.Json, imported, includeIds: true, includeKey: true)));

        void AssertNative(DiagnosticSnapshot result)
        {
            var row = result.Devices[0];
            Assert.Equal(native.InstanceId, row.InstanceId);
            Assert.Equal(native.DriverKey, row.DriverKey);
            Assert.Equal(native.DriverProvider, row.DriverProvider);
            Assert.Equal("", row.DriverVersion);
            Assert.Equal(native.DriverInf, row.DriverInf);
            Assert.Equal(native.PropertyIssues, row.PropertyIssues);
            Assert.Equal(0u, row.Status.Result);
            Assert.Equal(DeviceStatus.HasProblem, row.Status.Flags);
            Assert.False(row.Status.Disappeared);
            Assert.Equal(28u, row.Status.ProblemCode);
            var gone = result.Devices[1];
            Assert.Equal(DeviceState.Unknown, gone.Status.State);
            Assert.Equal(13u, gone.Status.Result);
            Assert.Null(gone.Status.Flags);
            Assert.True(gone.Status.Disappeared);
            Assert.NotNull(gone.PropertyIssues);
            Assert.Empty(gone.PropertyIssues);
            Assert.Null(gone.DriverVersion);
            Assert.Null(gone.Status.ProblemCode);
        }
    }

    [Theory]
    [InlineData("report-v1.json", 1)]
    [InlineData("report-v2.json", 2)]
    public async Task EarlierReportsDoNotAcquireUnobservedDiagnostics(string name, int schemaVersion)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", name);
        var snapshot = await ReportImport.ReadAsync(path);
        Assert.Equal(schemaVersion, snapshot.SchemaVersion);
        Assert.All(snapshot.Devices, AssertNativeAbsent);
        Assert.All(Parse(Render(ReportFormat.Json, snapshot)).Devices, AssertNativeAbsent);
    }

    [Fact]
    public void PreviousSchemaThreeRowsKeepExplicitStatusWithoutNativeFields()
    {
        var snapshot = Parse("""
            {"schemaVersion":3,"source":"local","scope":"all","isComplete":true,"scanCompleted":true,
             "computer":{},"devices":[{"name":"Sample","state":"healthy","hardwareIds":[]},
                {"name":"USB","state":"unknown","hardwareIds":[]}]}
            """);
        Assert.True(snapshot.IsComplete);
        Assert.False(snapshot.IsStale);
        Assert.Equal(DeviceState.Healthy, snapshot.Devices[0].Status.State);
        Assert.Equal(DeviceState.Unknown, snapshot.Devices[1].Status.State);
        Assert.All(snapshot.Devices, AssertNativeAbsent);
    }

    [Theory]
    [InlineData("\"dnStatus\":\"0x400\"")]
    [InlineData("\"configRet\":-1")]
    [InlineData("\"disappeared\":1")]
    [InlineData("\"propertyIssues\":[{\"property\":\"Name\",\"state\":\"unknown\"}]")]
    [InlineData("\"propertyIssues\":[{\"property\":\"Name\",\"state\":\"missing\",\"error\":\"1168\"}]")]
    [InlineData("\"configRet\":13,\"state\":\"healthy\"")]
    public void RejectsInvalidNativeDiagnostics(string field)
    {
        var data = "{\"schemaVersion\":3,\"source\":\"local\",\"scope\":\"all\",\"computer\":{},\"devices\":[" +
            "{\"name\":\"Sample\",\"hardwareIds\":[]," + field + "}]}";
        Assert.Equal(ImportFailure.Format, Assert.Throws<ReportImportException>(() => Parse(data)).Failure);
    }

    [Fact]
    public void UnknownRequiresReviewEvenWhenOtherDevicesAreHealthy()
    {
        var native = new DeviceStatus(0, null, 0);
        Assert.Equal(DeviceState.Unknown, native.State);
        var counts = DeviceCounts.From([DeviceState.Healthy, DeviceState.Unknown, DeviceState.Unknown]);
        Assert.Equal(2, counts.StatusUnavailable);
        Assert.True(counts.NeedsStatusReview);
        Assert.False(DeviceCounts.From([DeviceState.Healthy]).NeedsStatusReview);
        Assert.False(DeviceCounts.From([DeviceState.MissingDriver, DeviceState.Unknown]).NeedsStatusReview);
    }

    [Fact]
    public void FailedRescanRetainsLatestSuccessAndBaseline()
    {
        var history = new LocalScanHistory();
        var baseline = Snapshot([Device]);
        var success = baseline with { ScannedAt = DateTimeOffset.UnixEpoch.AddMinutes(2) };
        var attempt = new FailedScan(DateTimeOffset.UnixEpoch.AddMinutes(5), ScanFailureReason.WindowsApi, 5);
        history.RecordFailure(attempt);
        Assert.Null(history.Current);
        Assert.Null(history.Baseline);
        history.RecordSuccess(baseline);
        history.RecordSuccess(success);
        history.RecordFailure(attempt);
        Assert.Same(baseline, history.Baseline);
        Assert.Same(success, history.Latest);
        Assert.False(success.IsStale);
        var current = Assert.IsType<DiagnosticSnapshot>(history.Current);
        Assert.Same(success.Devices, current.Devices);
        Assert.Equal(success.ScannedAt, current.ScannedAt);
        Assert.Equal(attempt, current.FailedAttempt);
        history.RecordSuccess(success with { ScannedAt = attempt.AttemptedAt.AddMinutes(1) });
        Assert.False(history.Current!.IsStale);
        Assert.Same(baseline, history.Baseline);
    }

    [Fact]
    public void StaleExportsKeepSuccessfulTimeAndFailedAttemptAcrossFormatsAndReexport()
    {
        var failure = new FailedScan(DateTimeOffset.UnixEpoch.AddMinutes(12), ScanFailureReason.WindowsApi, 5);
        var snapshot = Snapshot([]) with { FailedAttempt = failure };
        var data = Reports.Render(ReportFormat.Json, Computer, snapshot.Devices, [], English,
            options: new(ReportScope.All, ScannedAt: failure.AttemptedAt, Snapshot: snapshot));
        var imported = Parse(data);
        Assert.Equal(snapshot.ScannedAt, imported.ScannedAt);
        Assert.Equal(failure, imported.FailedAttempt);
        Assert.Equal(failure, Parse(Render(ReportFormat.Json, imported)).FailedAttempt);
        foreach (var format in new[] { ReportFormat.Text, ReportFormat.Html, ReportFormat.Csv })
        {
            var report = Render(format, snapshot);
            Assert.Contains("Windows API error (0x00000005)", report);
            Assert.Contains("1970-01-01T00:12", report);
            Assert.Contains("1970-01-01T00:00", report);
        }
        var comparison = SnapshotComparison.Compare(Snapshot([]), snapshot);
        Assert.Contains(ComparisonWarning.StaleSnapshot, comparison.Warnings);
    }

    [Theory]
    [InlineData(ReportFormat.Json)]
    [InlineData(ReportFormat.Html)]
    [InlineData(ReportFormat.Text)]
    [InlineData(ReportFormat.Csv)]
    public void SharingExcludesKnownSerialsDriverKeyAndCustomEndpoints(ReportFormat format)
    {
        var row = Device with
        {
            Description = "USB serial SHARING-SERIAL",
            InstanceId = @"USB\VID_0403&PID_6001\SHARING-SERIAL",
            DriverKey = @"{DRIVER}\0001",
            HardwareIds = [Pci, @"FTDIBUS\VID_0403+PID_6001+SHARING-SERIAL", @"USB\VID_0403&PID_6001\SHARING-SERIAL"],
            CompatibleIds = [@"USB\CLASS_00&SERIAL_SHARING-SERIAL"]
        };
        SearchProvider[] providers = [.. SearchProvider.BuiltIn,
            new("google", "Google", "https://internal.example/?q={id}&secret=TOP-SECRET", ProviderCategory.Search)];
        var snapshot = Snapshot([row]);
        var report = Render(format, snapshot, providers: providers);
        Assert.DoesNotContain("SHARING-SERIAL", report);
        Assert.DoesNotContain("{DRIVER}", report);
        Assert.DoesNotContain("internal.example", report);
        Assert.DoesNotContain("TOP-SECRET", report);
        if (format is ReportFormat.Json or ReportFormat.Html)
            Assert.Contains("www.google.com", report);
        var full = Render(format, snapshot, includeIds: true, includeKey: true, includeCustom: true, providers: providers);
        Assert.Contains("SHARING-SERIAL", full);
        Assert.Contains("{DRIVER}", full);
        if (format is ReportFormat.Json or ReportFormat.Html)
            Assert.Contains("secret=TOP-SECRET", full);
    }

    [Theory]
    [InlineData("dEfAuLt StRiNg")]
    [InlineData("SYSTEM manufacturer")]
    [InlineData("To be filled by OEM.")]
    [InlineData("N/A")]
    [InlineData("Unknown")]
    public void SmbiosPlaceholdersAreCaseAndPunctuationInsensitive(string placeholder)
    {
        Assert.Null((Computer with { Model = placeholder }).ModelQuery);
        var host = Computer with { Manufacturer = placeholder };
        Assert.Null(host.ModelQuery);
        Assert.DoesNotContain(OfficialSupport.Find(Device, host), x => x.Scope == SupportScope.Computer);
    }

    [Fact]
    public void VendorLookupSkipsUnknownIdentifiersAndLabelsVerifiedPageKinds()
    {
        var sample = Device with
        {
            HardwareIds = [@"PCI\VEN_FFFF&DEV_0000", Pci]
        };
        var sources = OfficialSupport.Find(sample, Computer with { Manufacturer = "  aCeR, InC. " });
        var acer = Assert.Single(sources, s => s.Scope == SupportScope.Computer);
        Assert.Equal(SupportPageKind.DriverCatalog, acer.Kind);
        Assert.Equal("https://www.acer.com/us-en/support/drivers-and-manuals", acer.Url);
        Assert.Contains(sources, source => source.Name == "Intel");
        var asmedia = Assert.Single(OfficialSupport.Find(sample with
        {
            HardwareIds = [@"PCI\VEN_FFFF&DEV_0000"],
            CompatibleIds = [@"USB\VID_FFFF&PID_0000", @"USB\VID_174C&PID_1234"]
        }, Computer with { Manufacturer = "" }));
        Assert.Equal(SupportPageKind.Contact, asmedia.Kind);
        Assert.StartsWith("Contact", English.Support(asmedia));
        var mediatek = Assert.Single(OfficialSupport.Find(sample with { HardwareIds = [@"PCI\VEN_14C3&DEV_0000"] },
            Computer with { Manufacturer = "" }));
        Assert.Equal(SupportPageKind.Support, mediatek.Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatchingImportedInstanceIdsDoNotProveARepair(bool sameModel)
    {
        var before = Snapshot([Device]) with { Imported = true };
        var after = Snapshot([Device with { Status = new(0, 0, 0) }]) with
        { Imported = true, Computer = sameModel ? Computer : Computer with { Model = "Other machine" } };
        var comparison = SnapshotComparison.Compare(before, after);
        Assert.Equal(0, comparison.Fixed);
        Assert.Contains(ComparisonWarning.ImportedIdentity, comparison.Warnings);
        var match = Assert.Single(comparison.Changes);
        Assert.Equal(MatchEvidence.InstanceId, match.Evidence);
        Assert.Equal(ChangeKind.Uncertain, match.Kind);
    }

    [Fact]
    public void PartialSnapshotAbsenceCannotConfirmDisappearanceOrRepair()
    {
        var before = Snapshot([Device]);
        var after = Snapshot([]) with { IsComplete = false, Scope = ReportScope.Actionable };
        var comparison = SnapshotComparison.Compare(before, after);
        Assert.Equal(0, comparison.Fixed);
        Assert.Equal(1, comparison.BeforeMissing);
        Assert.Equal(0, comparison.AfterMissing);
        Assert.Equal(ChangeKind.Uncertain, Assert.Single(comparison.Changes).Kind);
        Assert.Contains(ComparisonWarning.Scope, comparison.Warnings);
    }

    private static void AssertNativeAbsent(Device device)
    {
        Assert.Null(device.Status.Result);
        Assert.Null(device.Status.Flags);
        Assert.Null(device.Status.Disappeared);
        Assert.Null(device.PropertyIssues);
        Assert.Null(device.DriverInf);
        Assert.Null(device.DriverKey);
    }

    private static DiagnosticSnapshot Snapshot(Device[] devices) =>
        new(Computer, devices, ReportScope.All, true, true, DateTimeOffset.UnixEpoch, "0.1.4");

    private static string Render(ReportFormat format, DiagnosticSnapshot snapshot, bool includeIds = false,
        bool includeKey = false, bool includeCustom = false, SearchProvider[]? providers = null) =>
        Reports.Render(format, snapshot.Computer, snapshot.Devices, providers ?? [], English, includeIds,
            new(ReportScope.All, "0.1.4", Snapshot: snapshot, IncludeDriverKey: includeKey, IncludeCustomProviders: includeCustom));

    private static DiagnosticSnapshot Parse(string json) => ReportImport.Parse(Encoding.UTF8.GetBytes(json));
}
