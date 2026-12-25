using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DriverScout.Cli;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class PresenceTests
{
    private static readonly ComputerInfo Host = new("Windows 11", "X64", "OEM", "Sample");
    private static readonly Labels English = new("en");

    private static Device Row(Presence presence, string id = "ROOT\\TEST\\HIDDEN-ID", uint code = 0) =>
        new("Test", "", "", "USB", id, [], [], new(0, code == 0 ? 0 : DeviceStatus.HasProblem, code))
        { Presence = presence, PresenceSource = PresenceSource.IsPresent };

    private static DiagnosticSnapshot Snapshot(params Device[] rows) =>
        new(Host, rows, ReportScope.All, true, true, DateTimeOffset.UnixEpoch, "test")
        { ScanCoverage = ScanCoverage.AllRegistered };

    private static string Render(DiagnosticSnapshot snapshot) =>
        Reports.Render(ReportFormat.Json, Host, snapshot.Devices, [], English, options: new(ReportScope.All, Snapshot: snapshot));

    private static DiagnosticSnapshot Read(string text) => ReportImport.Parse(Encoding.UTF8.GetBytes(text));

    [Theory]
    [InlineData(true, true, null, false, Presence.Present)]
    [InlineData(true, false, null, false, Presence.NotPresent)]
    [InlineData(true, null, 0, false, Presence.Present)]
    [InlineData(true, null, 13, false, Presence.Unknown)]
    [InlineData(true, null, 51, false, Presence.Unknown)]
    [InlineData(true, null, null, false, Presence.Unknown)]
    [InlineData(false, null, null, false, Presence.Present)]
    [InlineData(false, false, null, true, Presence.Unknown)]
    [InlineData(true, true, null, true, Presence.Unknown)]
    public void PresenceNeedsPositiveEvidence(bool registered, bool? value, int? locate, bool removed, Presence expected)
    {
        var result = PresenceEvidence.Resolve(registered, value, (uint?)locate, removed);
        Assert.Equal(expected, result.Value);
        Assert.Equal(removed, result.Disappeared);
    }

    [Fact]
    public void StrictDevpropBoolean()
    {
        Assert.True(PropertyData.Boolean([255]));
        Assert.False(PropertyData.Boolean([0]));
        Assert.Null(PropertyData.Boolean([]));
        Assert.Null(PropertyData.Boolean([1]));
        Assert.Null(PropertyData.Boolean([255, 0]));
        Assert.Equal(PropertyReadState.InvalidType, PropertyData.Validate(PropertyData.BooleanType, 7, [0]));
        Assert.Equal(PropertyReadState.InvalidData, PropertyData.Validate(PropertyData.BooleanType, PropertyData.BooleanType, [1]));
    }

    [Fact]
    public void StatusAndAvailabilityAreIndependent()
    {
        var disabled = Row(Presence.Present, code: 22);
        var absent = Row(Presence.NotPresent, code: 28);
        Assert.Equal(DeviceState.Disabled, disabled.Status.State);
        Assert.True(disabled.Matches(DeviceFilter.Disabled));
        Assert.False(absent.Matches(DeviceFilter.Actionable));
        Assert.False(absent.Matches(DeviceFilter.MissingDriver));
        Assert.False(absent.Matches(DeviceFilter.AllProblems));
        Assert.True(absent.Matches(DeviceFilter.All));
        Assert.Equal(28u, absent.Status.ProblemCode);
        Assert.Equal(Presence.Unknown, Row(Presence.Unknown, code: 45).Presence);
        Assert.Equal(new PresenceCounts(1, 1, 1), PresenceCounts.From([disabled, absent, Row(Presence.Unknown)]));
        using var report = JsonDocument.Parse(Render(Snapshot(absent)));
        Assert.Equal(0, report.RootElement.GetProperty("summary").GetProperty("missingDriver").GetInt32());
    }

    [Fact]
    public void TopologySeparatesPastAndLiveEdges()
    {
        var child = Row(Presence.NotPresent, "b", 28) with { Topology = new("A") };
        var forest = new TopologyIndex([Row(Presence.Present, "A"), child]);
        Assert.Equal(ParentQuality.MixedPresence, forest.Nodes[1].Quality);
        Assert.Null(forest.Nodes[1].Parent);
        Assert.All(forest.Nodes, node => Assert.Equal(0, node.Problems));
    }

    [Fact]
    public void ADisconnectedDeviceIsNeverAFix()
    {
        var before = Snapshot(Row(Presence.Present, code: 28));
        var after = Snapshot(Row(Presence.NotPresent));
        var diff = SnapshotComparison.Compare(before, after);
        Assert.Equal(0, diff.Fixed);
        Assert.Equal(ChangeKind.Disappeared, Assert.Single(diff.Changes).Kind);
        Assert.Equal(ChangeKind.Appeared, Assert.Single(SnapshotComparison.Compare(after, before).Changes).Kind);
        var imported = SnapshotComparison.Compare(before, after with { Imported = true });
        Assert.Equal(0, imported.Fixed);
        Assert.DoesNotContain(imported.Changes, change => change.Kind == ChangeKind.Disappeared);
    }

    [Fact]
    public void DifferentCoverageCannotProveAResolution()
    {
        var before = Snapshot(Row(Presence.Present, code: 28));
        var after = Snapshot(Row(Presence.Present)) with { ScanCoverage = ScanCoverage.PresentOnly };
        var diff = SnapshotComparison.Compare(before, after);
        Assert.Contains(ComparisonWarning.Scope, diff.Warnings);
        Assert.Equal(0, diff.Fixed);
        Assert.Equal(ChangeKind.Uncertain, Assert.Single(diff.Changes).Kind);
    }

    [Fact]
    public void PrivacyAndFreshnessRoundTrip()
    {
        var snapshot = Snapshot(Row(Presence.NotPresent)) with
        {
            SnapshotFreshness = SnapshotFreshness.HardwareChanged,
            LastHardwareChangeAt = DateTimeOffset.UtcNow
        };
        var json = Render(snapshot);
        Assert.DoesNotContain("HIDDEN-ID", json);
        Assert.DoesNotContain("events", json);
        var copy = Read(json);
        Assert.Equal(snapshot.LastHardwareChangeAt, copy.LastHardwareChangeAt);
        Assert.Equal(snapshot.ScanCoverage, copy.ScanCoverage);
        Assert.True(copy.IsStale);
        var device = Assert.Single(copy.Devices);
        Assert.Equal(Presence.NotPresent, device.Presence);
        Assert.Equal(PresenceSource.IsPresent, device.PresenceSource);
        Assert.True(Read(Render(copy)).IsStale);
    }

    [Fact]
    public void AbsentFieldsInOlderSchemaThreeAreUnknown()
    {
        var json = JsonNode.Parse(Render(Snapshot(Row(Presence.Present))))!.AsObject();
        json.Remove("scanCoverage");
        json.Remove("snapshotFreshness");
        var device = json["devices"]![0]!.AsObject();
        device.Remove("presence");
        device.Remove("presenceSource");
        var copy = Read(json.ToJsonString());
        Assert.Equal(ScanCoverage.Unknown, copy.ScanCoverage);
        Assert.Equal(SnapshotFreshness.Unknown, copy.SnapshotFreshness);
        Assert.Equal(Presence.Unknown, Assert.Single(copy.Devices).Presence);
        device["presence"] = 2;
        Assert.Throws<ReportImportException>(() => Read(json.ToJsonString()));
    }

    [Fact]
    public async Task CliRequiresExplicitCoverageAndPreservesScope()
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        int registered = 0, live = 0;
        var cli = new Commands(output, errors, _ => { live++; return [Row(Presence.Present)]; },
            () => Host, "test", scanRegistered: _ =>
            {
                registered++;
                return [Row(Presence.Present), Row(Presence.NotPresent, "B", 28)];
            });
        Assert.Equal(0, await cli.RunAsync(["scan", "--all", "--format", "json"]));
        Assert.Equal(ScanCoverage.PresentOnly, Read(output.ToString()).ScanCoverage);
        Assert.Equal(0, registered);
        output.GetStringBuilder().Clear();
        Assert.Equal(0, await cli.RunAsync(["scan", "--all", "--include-non-present", "--fail-on-missing", "--format", "json"]));
        var snapshot = Read(output.ToString());
        Assert.Equal(ScanCoverage.AllRegistered, snapshot.ScanCoverage);
        Assert.Equal(2, snapshot.Devices.Count);
        Assert.Equal(1, registered);
        Assert.Equal(1, live);
        Assert.Empty(errors.ToString());
    }
}
