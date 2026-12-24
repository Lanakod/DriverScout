using System.Text;
using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class RemoteDiagnosticsTests
{
    private static readonly ComputerInfo Host = new("Windows 11", "X64", "OEM", "Sample");
    private static readonly Labels English = new("en");
    private const string Pci = @"PCI\VEN_8086&DEV_15F3&SUBSYS_00038086&REV_01";
    private const string Usb = @"USB\VID_0BDA&PID_8153&MI_01";
    private static readonly Device Sample = DeviceFor("PRIVATE-INSTANCE", 28);

    private static Device DeviceFor(string id, uint? code, params string[] ids) =>
        new("Controller", "Controller description", "Original manufacturer", "Net", id, ids.Length == 0 ? [Pci] : ids,
            [], code is { } problem ? new(0, DeviceStatus.HasProblem, problem) : new(0, 0, 0));

    private static DiagnosticSnapshot Snapshot(Device[] devices, bool complete = true, bool imported = false) =>
        new(Host, devices, complete ? ReportScope.All : ReportScope.AllProblems, complete, true,
            DateTimeOffset.UnixEpoch, "0.1.4", imported);

    [Fact]
    public async Task LegacyReportKeepsObservedCodeWithoutInventingNativeData()
    {
        var report = await ReportImport.ReadAsync(Fixture("report-v1.json"), CancellationToken.None);
        var row = Assert.Single(report.Devices);
        Assert.Equal(1, report.SchemaVersion);
        Assert.Equal(ReportScope.AllProblems, report.Scope);
        Assert.False(report.IsComplete);
        Assert.Null(report.ScanCompleted);
        Assert.Null(report.ScannedAt);
        Assert.Null(report.AppVersion);
        Assert.Equal(28u, row.Status.ProblemCode);
        Assert.Null(row.Status.Flags);
        Assert.Null(row.Status.Result);
        Assert.Empty(row.InstanceId);
        Assert.Null(row.DriverProvider);
        Assert.NotNull(row.Identification);
    }

    [Fact]
    public async Task V2UsesHostMetadataAndPreservesKnownAndUnknownStates()
    {
        var report = await ReportImport.ReadAsync(Fixture("report-v2.json"), CancellationToken.None);
        Assert.Equal(2, report.SchemaVersion);
        Assert.True(report.IsComplete);
        Assert.Equal("Windows 7 x86", SearchTarget.Resolve(report.Computer).Display);
        Assert.Equal(new[] { DeviceState.MissingDriver, DeviceState.Healthy, DeviceState.Unknown },
            report.Devices.Select(device => device.Status.State));
        Assert.Null(report.Devices[2].Status.ProblemCode);
        var links = DeviceGroups.SearchLinks(report.Devices.Take(1),
            SearchProvider.BuiltIn.Single(p => p.Key == "google"), SearchTarget.Resolve(report.Computer));
        Assert.Contains("Windows%207%20x86", Assert.Single(links).AbsoluteUri);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RoundTripPreservesCoverageAndMakesInstanceIdOptIn(bool complete, bool include)
    {
        var snapshot = Snapshot([Sample], complete);
        var result = Export(snapshot, include);
        var report = Parse(result);
        Assert.Equal(3, report.SchemaVersion);
        Assert.Equal(complete, report.IsComplete);
        Assert.Equal(include ? Sample.InstanceId : "", Assert.Single(report.Devices).InstanceId);
        Assert.Equal(snapshot.ScannedAt, report.ScannedAt);
        Assert.Equal(Sample.Status.Result, report.Devices[0].Status.Result);
        Assert.Equal(Sample.Status.Flags, report.Devices[0].Status.Flags);
        var reexport = Parse(Export(report, false));
        Assert.Equal(complete, reexport.IsComplete);
        Assert.Equal(report.EffectiveOriginalScope, reexport.EffectiveOriginalScope);
        Assert.Empty(reexport.Devices[0].InstanceId);
    }

    [Theory]
    [InlineData("[]", ImportFailure.Format)]
    [InlineData("{", ImportFailure.Format)]
    [InlineData("{\"schemaVersion\":100}", ImportFailure.Version)]
    [InlineData("{\"schemaVersion\":\"2\"}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":{}}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":[{\"name\":\"x\",\"hardwareIds\":[7]}]}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":[{\"name\":\"x\",\"hardwareIds\":[],\"problemCode\":28,\"state\":\"healthy\"}]}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":[{\"name\":\"x\",\"hardwareIds\":[],\"state\":\"unexpected\"}]}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":[],\"devices\":[]}", ImportFailure.Format)]
    [InlineData("{\"computer\":{},\"devices\":[{\"name\":\"x\\u0000y\",\"hardwareIds\":[]}]}", ImportFailure.Format)]
    public void RejectsMalformedOrUnsupportedReports(string json, ImportFailure failure) =>
        Assert.Equal(failure, Assert.Throws<ReportImportException>(() => Parse(json)).Failure);

    [Fact]
    public async Task RejectsOversizeDeepAndOverspecifiedReports()
    {
        Assert.Equal(ImportFailure.Size,
            Assert.Throws<ReportImportException>(() => ReportImport.Parse(new byte[ReportImport.MaxBytes + 1])).Failure);
        var folder = Directory.CreateTempSubdirectory("driverscout-length-");
        try
        {
            var path = Path.Combine(folder.FullName, "oversize.json");
            using (var file = File.Create(path))
                file.SetLength(ReportImport.MaxBytes + 1L);
            var error = await Assert.ThrowsAsync<ReportImportException>(() => ReportImport.ReadAsync(path, CancellationToken.None));
            Assert.Equal(ImportFailure.Size, error.Failure);
        }
        finally { folder.Delete(true); }

        var many = "[" + string.Join(',', Enumerable.Repeat("\"X\"", ReportImport.MaxIdsPerList + 1)) + "]";
        Assert.Equal(ImportFailure.Limit, Assert.Throws<ReportImportException>(() =>
            Parse("{\"computer\":{},\"devices\":[{\"name\":\"X\",\"hardwareIds\":" + many + "}]}")).Failure);
        Assert.Equal(ImportFailure.Limit, Assert.Throws<ReportImportException>(() =>
            Parse("{\"computer\":{},\"devices\":[{\"name\":\"" + new string('x', ReportImport.MaxStringLength + 1) + "\",\"hardwareIds\":[]}]}")).Failure);
        Assert.Equal(ImportFailure.Format, Assert.Throws<ReportImportException>(() =>
            Parse("{\"computer\":{},\"devices\":[],\"ignored\":" + new string('[', 20) + new string(']', 20) + "}")).Failure);
        var tokens = new string('0', 2_000_001).Replace("00", "0,");
        Assert.Equal(ImportFailure.Limit, Assert.Throws<ReportImportException>(() =>
            Parse("{\"computer\":{},\"devices\":[],\"ignored\":[" + tokens + "]}")).Failure);
        var rows = string.Join(',', Enumerable.Repeat("{\"name\":\"x\",\"hardwareIds\":[]}", ReportImport.MaxDevices + 1));
        Assert.Equal(ImportFailure.Limit, Assert.Throws<ReportImportException>(() => Parse("{\"computer\":{},\"devices\":[" + rows + "]}")).Failure);
    }

    [Fact]
    public void IgnoresRemoteLinksAndIdentificationAndEscapesUntrustedText()
    {
        var report = Parse("""
            {"computer":{},"devices":[{"name":"<img src=x onerror=alert(1)>","hardwareIds":[],"problemCode":28,
            "instanceId":"SECRET-SERIAL","driverProvider":"injected","identification":{"vendor":"Untrusted vendor"},
            "links":[{"url":"javascript:alert(1)"}],"officialSources":[{"url":"https://malicious.test"}]}]}
            """);
        var device = Assert.Single(report.Devices);
        Assert.Null(device.Identification);
        Assert.Null(device.DriverProvider);
        var html = Reports.Render(ReportFormat.Html, report.Computer, report.Devices, SearchProvider.BuiltIn, English,
            options: new(ReportScope.All, Snapshot: report));
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("malicious.test", html);
        Assert.DoesNotContain("<img src=", html);
        Assert.Contains("&lt;img", html);
        Assert.DoesNotContain("SECRET-SERIAL", html);

        var reexport = Parse(Export(report, false));
        Assert.Null(reexport.EffectiveOriginalVersion);
        Assert.False(reexport.IsComplete);
    }

    [Fact]
    public void ComparesLocalInstancesWithoutTreatingDisappearanceAsFixed()
    {
        var before = Snapshot([DeviceFor("fixed", 28), DeviceFor("lost", 28), DeviceFor("disabled", null),
            DeviceFor("new", null), DeviceFor("changed", 10), DeviceFor("persisted", 43), DeviceFor("unknown", 28)]);
        var current = Snapshot([DeviceFor("fixed", null), DeviceFor("disabled", 22), DeviceFor("new", 28),
            DeviceFor("changed", 52), DeviceFor("persisted", 43), DeviceFor("new-device", 28),
            DeviceFor("unknown", null) with { Status = new DeviceStatus(13, 0, 0) }]) with
        { ScannedAt = DateTimeOffset.UnixEpoch.AddMinutes(2) };
        var diff = SnapshotComparison.Compare(before, current);
        Assert.Equal(1, diff.Fixed);
        Assert.Equal(2, diff.NewProblems);
        Assert.Equal(3, diff.BeforeMissing);
        Assert.Equal(2, diff.AfterMissing);
        Assert.Equal(current.ScannedAt, diff.AfterTime);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.Disappeared && change.BeforeCode == 28);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.ProblemCodeChanged && change.BeforeCode == 10 && change.AfterCode == 52);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.StillProblem);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.Disabled);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.Appeared);
        Assert.Contains(diff.Changes, change => change.Kind == ChangeKind.StatusUnavailable);
        Assert.DoesNotContain("new-device", diff.ToJson());
    }

    [Fact]
    public void ReportsWithAmbiguousOrUnverifiedHardwareNeverConfirmAFix()
    {
        var old = Snapshot([DeviceFor("", 28), DeviceFor("", 28)], imported: true);
        var now = Snapshot([DeviceFor("", null)], imported: true);
        var diff = SnapshotComparison.Compare(old, now);
        Assert.Equal(0, diff.Fixed);
        Assert.Equal(3, diff.Changes.Count);
        Assert.All(diff.Changes, change => Assert.Equal(ChangeKind.Uncertain, change.Kind));
        var probable = SnapshotComparison.Compare(old with { Devices = [old.Devices[0]] }, now);
        Assert.Equal(MatchEvidence.Hardware, Assert.Single(probable.Changes).Evidence);
        Assert.Equal(ChangeKind.Uncertain, probable.Changes[0].Kind);
    }

    [Fact]
    public void PartialAndDifferentReportsWarnWithoutInferringAbsence()
    {
        var old = Snapshot([Sample], imported: true);
        var now = Snapshot([], complete: false, imported: true) with { Computer = new("Windows 7", "X86", "OEM2", "Model2") };
        var diff = SnapshotComparison.Compare(old, now);
        Assert.Contains(ComparisonWarning.OperatingSystem, diff.Warnings);
        Assert.Contains(ComparisonWarning.ComputerModel, diff.Warnings);
        Assert.Contains(ComparisonWarning.Scope, diff.Warnings);
        Assert.Contains(ComparisonWarning.ImportedIdentity, diff.Warnings);
        Assert.Equal(0, diff.Fixed);
        Assert.Equal(ChangeKind.Uncertain, Assert.Single(diff.Changes).Kind);
    }

    [Fact]
    public void GroupingKeepsContextsDistinctAndBulkLinksAreDeduplicated()
    {
        var pci1 = DeviceFor("1", 28, Pci, @"PCI\VEN_8086&DEV_15F3");
        var pci2 = DeviceFor("2", 28, @"pci\ven_8086&dev_15f3", Pci.Replace("REV_01", "REV_02"));
        var pci3 = DeviceFor("3", 28, Pci.Replace("SUBSYS_00038086", "SUBSYS_00048086"), @"PCI\VEN_8086&DEV_15F3");
        var usb1 = DeviceFor("4", 28, Usb);
        var usb2 = DeviceFor("5", 28, Usb.Replace("MI_01", "MI_02"));
        var sameHardwareOtherState = DeviceFor("6", 43, Usb);
        var groups = DeviceGroups.Create([pci1, pci2, pci3, usb1, usb2, sameHardwareOtherState]).ToArray();
        Assert.Equal(new[] { 2, 1, 1, 1, 1 }, groups.Select(group => group.Devices.Count));
        var provider = SearchProvider.BuiltIn.Single(provider => provider.Key == "catalog");
        var link = Assert.Single(DeviceGroups.SearchLinks([usb1, sameHardwareOtherState], provider, SearchTarget.Resolve(Host)));
        Assert.Equal(provider.Build(Usb), link);
    }

    [Fact]
    public void BatchHtmlEmitsEachUrlAtMostOnce()
    {
        Device[] devices = [Sample, Sample with { InstanceId = "Other" }];
        var html = Reports.Render(ReportFormat.Html, Host, devices, SearchProvider.BuiltIn, English,
            options: new(ReportScope.All, DeduplicateLinks: true));
        Assert.Equal(2, html.Split("<article>", StringSplitOptions.None).Length - 1);
        var links = System.Text.RegularExpressions.Regex.Matches(html, "href=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(links.Length, links.Distinct().Count());
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    private static DiagnosticSnapshot Parse(string json) => ReportImport.Parse(Encoding.UTF8.GetBytes(json));
    private static string Export(DiagnosticSnapshot snapshot, bool include) =>
        Reports.Render(ReportFormat.Json, snapshot.Computer, snapshot.Devices, [], English, include,
            new(ReportScope.All, "0.1.4", snapshot.ScannedAt, Snapshot: snapshot));
}
