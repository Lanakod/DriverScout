using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DriverScout.Cli;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class TopologyCommandTests
{
    private static readonly ComputerInfo Host = new("Windows", "X64", "OEM", "Sample");
    private static readonly Labels English = new("en");

    private static Device Row(int index, int? parent = null, string? name = null) =>
        new(name ?? $"Device {index}", "", "", "USB", $"ROOT\\DEV\\PRIVATE-{index}", [], [], new(0, 0, 0))
        {
            Presence = Presence.Present,
            Topology = new(parent.HasValue ? $"ROOT\\DEV\\PRIVATE-{parent}" : null, ["SECRET-PATH"],
                "PRIVATE-INFO", Guid.Parse("12008899-1210-4000-ab00-111112345671"))
        };

    private static DiagnosticSnapshot Snapshot(params Device[] rows) =>
        new(Host, rows, ReportScope.All, true, true, DateTimeOffset.UtcNow, "test")
        {
            ScanCoverage = ScanCoverage.AllRegistered,
            SnapshotFreshness = SnapshotFreshness.Current
        };

    private static string Render(DiagnosticSnapshot snapshot, ReportFormat format = ReportFormat.Json, bool include = false) =>
        Reports.Render(format, Host, snapshot.Devices, [], English, include, new(ReportScope.All, Snapshot: snapshot));

    private static async Task<(int Exit, string Text)> Run(string[] args, Device[]? rows = null,
        CancellationToken token = default)
    {
        Device[] Local(CancellationToken _) => rows ?? throw new InvalidOperationException("Unexpected local scan");
        ComputerInfo Computer() => rows is null ? throw new InvalidOperationException("Unexpected local query") : Host;
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var result = await new Commands(output, errors, Local, Computer, "test",
            scanRegistered: _ => [.. Local(default), Row(99) with { Presence = Presence.NotPresent }]).RunAsync(args, token);
        return (result, output.ToString());
    }

    private static async Task<(int Exit, string Text)> Open(string report, params string[] args)
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, report);
            return await Run(["topology", "--input", file, .. args]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task RegisteredModeKeepsIndividualRowsAndExplicitAbsence()
    {
        var (code, json) = await Run(["topology", "--format", "json", "--include-non-present"], [Row(1), Row(2, 1)]);
        Assert.Equal(0, code);
        var root = JsonNode.Parse(json)!;
        Assert.Equal("allRegistered", (string?)root["scanCoverage"]);
        Assert.Equal(3, (int)root["total"]!);
        Assert.Equal(1, (int)root["nodes"]![1]!["parent"]!);
        Assert.Equal("notPresent", (string?)root["nodes"]![2]!["presence"]);
        Assert.DoesNotContain("PRIVATE", json);
        Assert.DoesNotContain("SECRET", json);
        Assert.DoesNotContain("12008899", json);
    }

    [Theory]
    [InlineData("--format", "csv")]
    [InlineData("--format", "xml")]
    [InlineData("--device", "Device")]
    [InlineData("--device", "not-a-match")]
    [InlineData("--depth", "-1")]
    [InlineData("--depth", "129")]
    [InlineData("--depth", "999999999999")]
    [InlineData("--device", "#3")]
    [InlineData("--bad", "1")]
    public async Task InvalidOrAmbiguousRequestsFailWithUsageCode(string key, string value) =>
        Assert.Equal(2, (await Run(["topology", key, value], [Row(1), Row(2)])).Exit);

    [Fact]
    public async Task ExplicitNodeIsRelativeRootAndDepthHasAHardLimit()
    {
        var (code, text) = await Run(["topology", "--device", "#2", "--depth", "1"],
            [Row(1), Row(2, 1), Row(3, 2), Row(4, 3)]);
        Assert.Equal(0, code);
        Assert.Contains("#2 Device 2", text);
        Assert.Contains("  #3 Device 3", text);
        Assert.DoesNotContain("Device 1", text);
        Assert.DoesNotContain("Device 4", text);
        Assert.Contains("hidden children=1", text);
    }

    [Fact]
    public async Task ReportsNeverRequireLocalFunctionsAndRetainAllRegisteredRows()
    {
        var report = Render(Snapshot(Row(1), Row(2, 1), Row(3) with { Presence = Presence.NotPresent }), include: true);
        var (exit, result) = await Open(report, "--format", "json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain("PRIVATE", result);
        Assert.DoesNotContain("SECRET", result);
        var nodes = JsonNode.Parse(result)!["nodes"]!.AsArray();
        Assert.Equal(3, nodes.Count);
        Assert.Equal(1, (int)nodes[1]!["parent"]!);
        Assert.Contains("PRIVATE-1", (await Open(report, "--include-instance-ids")).Text);
        Assert.Equal(2, (await Open(report, "--include-non-present")).Exit);
    }

    [Fact]
    public async Task MalformedAndTruncatedInputIsRejected()
    {
        Assert.Equal(3, (await Open("{")).Exit);
        Assert.Equal(3, (await Open(new string('[', 20) + new string(']', 20))).Exit);
        Assert.Equal(3, (await Open(new string(' ', ReportImport.MaxBytes + 1))).Exit);
    }

    [Fact]
    public async Task HostileCyclesAndDuplicateParentsStayDetached()
    {
        var report = JsonNode.Parse(Render(Snapshot(Row(1), Row(2), Row(3), Row(4), Row(5))))!;
        var rows = report["devices"]!.AsArray();
        rows[0]!["topology"]!["parentNodeId"] = 2;
        rows[1]!["topology"]!["parentNodeId"] = 1;
        rows[2]!["topology"]!["nodeId"] = 4;
        rows[4]!["topology"]!["parentNodeId"] = 4;
        var (exit, text) = await Open(report.ToJsonString(), "--format", "json");
        Assert.Equal(0, exit);
        var nodes = JsonNode.Parse(text)!["nodes"]!.AsArray();
        Assert.Equal(5, nodes.Count);
        Assert.All(nodes, node => Assert.Null(node!["parent"]));
        Assert.Equal("cycle", (string?)nodes[0]!["link"]);
        Assert.Equal("ambiguous", (string?)nodes[4]!["link"]);
    }

    [Fact]
    public async Task TenThousandDevicesAreBoundedByDepthAndCancellation()
    {
        var devices = Enumerable.Range(1, 10000).Select(i => Row(i, i == 1 ? null : 1)).ToArray();
        var (code, output) = await Run(["topology", "--depth", "0", "--format", "json"], devices);
        Assert.Equal(0, code);
        Assert.Equal(9999, (int)JsonNode.Parse(output)!["nodes"]![0]!["omittedChildren"]!);
        Assert.Equal(130, (await Run(["topology"], devices, new CancellationToken(true))).Exit);
    }

    [Theory]
    [InlineData(ReportFormat.Json)]
    [InlineData(ReportFormat.Text)]
    [InlineData(ReportFormat.Html)]
    [InlineData(ReportFormat.Csv)]
    public void EveryFormatHasRedactedConnectivityAndScope(ReportFormat format)
    {
        var row = Row(2, 1, "Device SECRET-PATH") with { Description = "PRIVATE-INFO" };
        var snapshot = Snapshot(Row(1), row);
        var output = Render(snapshot, format);
        Assert.DoesNotContain("SECRET-PATH", output);
        Assert.DoesNotContain("PRIVATE-", output);
        Assert.DoesNotContain("12008899", output);
        if (format == ReportFormat.Json)
        {
            var imported = ReportImport.Parse(Encoding.UTF8.GetBytes(output));
            var copy = ReportImport.Parse(Encoding.UTF8.GetBytes(Render(imported)));
            Assert.NotNull(new TopologyIndex(copy.Devices).Nodes[1].Parent);
            Assert.Equal(ScanCoverage.AllRegistered, copy.ScanCoverage);
        }
        else
        {
            Assert.Contains("parent #1", output);
            Assert.Contains("Present", output);
            Assert.Contains(format == ReportFormat.Csv ? "AllRegistered" : "All registered", output);
        }
    }

    [Fact]
    public void SensitiveParentAndLocationTextCannotRideAlongInSupportFields()
    {
        var device = Row(2, 1, "SECRET-PATH") with { HardwareIds = ["SECRET-PATH", "USB\\VID_0123&PID_1234"] };
        var snapshot = Snapshot(device) with { SnapshotFreshness = SnapshotFreshness.HardwareChanged };
        var fields = SupportCard.Fields(device, Host, English, "test", snapshot.ScannedAt, false, true, snapshot);
        var text = SupportCard.Render(fields, fields.Keys, false);
        Assert.DoesNotContain("SECRET-PATH", text);
        Assert.DoesNotContain("PRIVATE-", text);
        Assert.Contains("USB\\VID_0123&PID_1234", text);
        Assert.Contains("Stale", text);
        Assert.Contains("Present", text);
        Assert.Contains("PnP", text);
        Assert.DoesNotContain("SECRET-PATH", Render(snapshot));
    }

    [Fact]
    public void ReportScopeExcludesAncestorsWithoutRevealingParentNamesOrBreakingCounts()
    {
        var child = Row(2, 1);
        var snapshot = Snapshot(Row(1, name: "ConfidentialParent"), child, Row(3));
        foreach (var format in Enum.GetValues<ReportFormat>())
        {
            var result = Reports.Render(format, Host, snapshot.Devices, [], English,
                options: new(ReportScope.CurrentFilter, CurrentDevices: [child], Snapshot: snapshot));
            Assert.DoesNotContain("ConfidentialParent", result);
            if (format == ReportFormat.Json)
            {
                var report = ReportImport.Parse(Encoding.UTF8.GetBytes(result));
                Assert.False(report.IsComplete);
                Assert.True(Assert.Single(report.Devices).Topology!.ParentOutside);
            }
            else
                Assert.Contains("parent outside report", result);
        }
    }

    [Fact]
    public async Task LegacySnapshotWithNoLinksShowsUnresolvedRows()
    {
        var doc = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "report-v2.json"));
        var (code, json) = await Open(doc, "--format", "json");
        Assert.Equal(0, code);
        var listing = JsonNode.Parse(json)!;
        Assert.Equal("unknown", (string?)listing["scanCoverage"]);
        Assert.All(listing["nodes"]!.AsArray(), item =>
        {
            Assert.Null(item!["parent"]);
            Assert.Equal("unknown", (string?)item["presence"]);
        });
    }

    [Fact]
    public async Task NonUniqueLabelsHaveIndependentReportNumbersAndEscapedOutput()
    {
        var data = Enumerable.Range(1, 150).Select(i => Row(i, i == 1 ? null : 1, "Shared name")).ToArray();
        var (code, json) = await Open(Render(Snapshot(data)), "--device", "#150", "--format", "json");
        Assert.Equal(0, code);
        var node = Assert.Single(JsonNode.Parse(json)!["nodes"]!.AsArray());
        Assert.Equal(150, (int)node!["node"]!);
        Assert.Equal(0, (int)node["depth"]!);
        Assert.True((bool)JsonNode.Parse(json)!["sourceComplete"]!);
        Assert.False((bool)JsonNode.Parse(json)!["isComplete"]!);
        Assert.Equal(2, (await Run(["topology", "--include-instance-ids", "--include-instance-ids"], data)).Exit);
        var (_, text) = await Run(["topology"], [Row(1, name: "\u001b[31mName\nline")]);
        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Name\nline", text);
    }

    [Fact]
    public void PresenceCardsAndGroupedRowsCountOnlyActionableDevices()
    {
        Device[] devices =
        [
            Row(1) with { Status = new(0, DeviceStatus.HasProblem, 28) },
            Row(2) with { Status = new(0, DeviceStatus.HasProblem, 28), Presence = Presence.NotPresent },
            Row(3) with { Status = new(0, DeviceStatus.HasProblem, 28) },
            Row(4) with { Status = new(0, DeviceStatus.HasProblem, 22) },
            Row(5) with { Status = new(13, null, 0), Presence = Presence.Unknown }
        ];
        var counts = DeviceCounts.FromRows(devices);
        Assert.Equal(5, counts.Total);
        Assert.Equal(2, counts.MissingDriver);
        Assert.Equal(1, counts.Disabled);
        Assert.Equal(1, counts.StatusUnavailable);
        foreach (var filter in Enum.GetValues<DeviceFilter>())
        {
            var selected = devices.Where(d => d.Matches(filter)).ToArray();
            var groups = DeviceGroups.Create(selected).ToArray();
            Assert.Equal(selected.Length, groups.Sum(group => group.Devices.Count));
            Assert.All(groups, group => Assert.Single(group.Devices.Select(d => d.Presence).Distinct()));
            var snapshot = Snapshot(devices);
            var report = Reports.Render(ReportFormat.Json, Host, devices, [], English,
                options: new(ReportScope.CurrentFilter, CurrentDevices: selected, Snapshot: snapshot));
            Assert.Equal(selected.Length, ReportImport.Parse(Encoding.UTF8.GetBytes(report)).Devices.Count);
        }
    }

    [Fact]
    public void RepeatedInstanceIdsCannotChooseAnArbitraryTargetAfterRescan()
    {
        var before = Row(1);
        var refreshed = Row(1);
        var duplicate = refreshed with { Class = "Other class" };
        Assert.Same(refreshed, new TopologyIndex([refreshed]).Find(before.InstanceId)!.Device);
        var conflicted = new TopologyIndex([refreshed, duplicate]);
        Assert.Null(conflicted.Find(before.InstanceId));
        Assert.Same(duplicate, conflicted.Lookup(duplicate)!.Device);
    }

    [Fact]
    public void PartialReExportCannotBecomeCompleteOrProveFix()
    {
        var old = Row(1) with { Status = new(0, DeviceStatus.HasProblem, 28) };
        var partial = Snapshot(old) with { IsComplete = false, Scope = ReportScope.CurrentFilter };
        var imported = ReportImport.Parse(Encoding.UTF8.GetBytes(Render(partial)));
        Assert.False(imported.IsComplete);
        var comparison = SnapshotComparison.Compare(partial, Snapshot(Row(1)));
        Assert.Equal(0, comparison.Fixed);
        Assert.Contains(ComparisonWarning.Scope, comparison.Warnings);
        Assert.Equal(ChangeKind.Uncertain, Assert.Single(comparison.Changes).Kind);
        Assert.Contains("allRegistered", comparison.ToJson());
    }
}
