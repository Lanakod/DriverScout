using System.Text;
using System.Text.Json.Nodes;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class TopologyTests
{
    private static Device Row(string id, string? parent = null, bool problem = false) =>
        new("Same", "", "", "USB", id, ["USB\\VID_1234&PID_1234"], [], new(0, problem ? DeviceStatus.HasProblem : 0, 28))
        { Topology = new(parent) };

    private static string Export(Device[] rows, bool sensitive = false, ReportScope scope = ReportScope.All) =>
        Reports.Render(ReportFormat.Json, new("Windows 11", "X64", "OEM", "Sample"), rows, [], new("en"),
            sensitive, new(scope));

    private static Device[] Import(string json) => ReportImport.Parse(Encoding.UTF8.GetBytes(json)).Devices.ToArray();

    [Fact]
    public void ParentFirstOrLastAndIndependentRoots()
    {
        var index = new TopologyIndex([Row("c", "B", true), Row("A"), Row("b", "a"), Row("D")]);
        var root = index.Find("a")!;
        Assert.Equal(2, index.Roots.Length);
        Assert.Equal("b", Assert.Single(root.Children).Device.InstanceId);
        Assert.Equal(["b", "A"], index.Find("C")!.Ancestors().Select(n => n.Device.InstanceId));
        Assert.Equal(3, root.Subtree().Count());
        Assert.Equal(1, root.Problems);
        Assert.Equal(0, index.Find("D")!.Problems);
    }

    [Fact]
    public void DuplicateIdsAndSharedContainersNeverSupplyAParent()
    {
        var data = new DeviceTopology(ContainerId: Guid.NewGuid());
        var index = new TopologyIndex([Row("A") with { Topology = data }, Row("a") with { Topology = data },
            Row("X", "A"), Row("Y", "absent"), Row("")]);
        Assert.Null(index.Find("a"));
        Assert.Equal(5, index.Roots.Length);
        Assert.Equal(ParentQuality.Ambiguous, index.Find("X")!.Quality);
        Assert.Equal(ParentQuality.Missing, index.Find("Y")!.Quality);
        Assert.Equal(ParentQuality.Unknown, index.Nodes[4].Quality);
    }

    [Fact]
    public void RejectsSelfAndLongerCyclesButRetainsIndependentChildren()
    {
        var index = new TopologyIndex([Row("a", "b"), Row("b", "a"), Row("c", "C"), Row("d", "b")]);
        Assert.Equal(3, index.Roots.Length);
        Assert.All(index.Roots, root => Assert.Equal(ParentQuality.Cycle, root.Quality));
        Assert.Same(index.Find("b"), index.Find("d")!.Parent);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(5000)]
    public void DeepAndWideSnapshotsRemainTraversable(int size)
    {
        var chain = new TopologyIndex(Enumerable.Range(1, size).Reverse().Select(i => Row(i.ToString(), (i - 1).ToString())));
        Assert.Equal(size, chain.Roots.Sum(n => n.Subtree().Count()));
        Assert.True(chain.Find(size.ToString())!.Ancestors().Count() <= TopologyIndex.MaxDepth);
        if (size > TopologyIndex.MaxDepth + 1)
            Assert.Contains(chain.Roots, node => node.Quality == ParentQuality.DepthLimit);
        var wide = new TopologyIndex(Enumerable.Range(1, size).Select(i => Row(i.ToString(), i == 1 ? null : "1", true)));
        Assert.Equal(size, Assert.Single(wide.Roots).Problems);
    }

    [Fact]
    public void NativeGuidRequiresExactTypeAndSize()
    {
        var id = Guid.NewGuid();
        Assert.Equal(id, PropertyData.ReadGuid(id.ToByteArray()));
        Assert.Null(PropertyData.ReadGuid(new byte[15]));
        Assert.Equal(PropertyReadState.InvalidType, PropertyData.Validate(PropertyData.GuidType, 7, new byte[16]));
        Assert.Equal(PropertyReadState.InvalidData, PropertyData.Validate(PropertyData.GuidType, PropertyData.GuidType, new byte[17]));
        Assert.Equal(PropertyReadState.Success, PropertyData.Validate(PropertyData.GuidType, PropertyData.GuidType, id.ToByteArray()));
    }

    [Fact]
    public void PrivateFieldsRequireOptInAndLinksSurviveRedaction()
    {
        var container = Guid.NewGuid();
        var data = new DeviceTopology("SECRET-ID", ["SECRET-PATH"], "SECRET-LOCATION", container, "USB",
            Guid.NewGuid(), 0, uint.MaxValue, 2);
        Device[] rows = [Row("SECRET-ID"), Row("SECRET-CHILD") with { Topology = data }];
        var safe = Export(rows);
        Assert.DoesNotContain("SECRET", safe);
        Assert.DoesNotContain(container.ToString(), safe);
        var snapshot = Import(safe);
        Assert.All(snapshot, d => Assert.Empty(d.InstanceId));
        var index = new TopologyIndex(Import(Export(snapshot)));
        Assert.Same(index.Nodes[0], index.Nodes[1].Parent);
        var restored = Import(Export(rows, true))[1].Topology!;
        Assert.Equal(data.LocationPaths, restored.LocationPaths);
        Assert.Equal(data with
        {
            Origin = TopologyOrigin.Report,
            NodeId = 2,
            ParentNodeId = 1,
            LocationPaths = restored.LocationPaths
        }, restored);
    }

    [Fact]
    public void FilteredParentRemainsOutsideSnapshot()
    {
        var child = Assert.Single(Import(Export([Row("root"), Row("child", "root", true)], scope: ReportScope.Actionable)));
        Assert.True(child.Topology!.ParentOutside);
        Assert.Equal(ParentQuality.Missing, new TopologyIndex([child]).Nodes[0].Quality);
    }

    [Fact]
    public void ImportedInstanceTextCannotOverrideLocalLinks()
    {
        var report = JsonNode.Parse(Export([Row("a"), Row("b", "a")], true))!;
        var items = report["devices"]!.AsArray();
        var child = items[1]!["topology"]!;
        child["origin"] = "windows";
        child.AsObject().Remove("parentNodeId");
        Assert.Null(new TopologyIndex(Import(report.ToJsonString())).Nodes[1].Parent);
        child["parentNodeId"] = 1;
        child["nodeId"] = 1;
        Assert.Equal(ParentQuality.Ambiguous, new TopologyIndex(Import(report.ToJsonString())).Nodes[1].Quality);
        child["nodeId"] = 2;
        items[0]!["topology"]!["parentNodeId"] = 2;
        Assert.Equal(2, new TopologyIndex(Import(report.ToJsonString())).Roots.Length);
    }

    [Theory]
    [InlineData("busTypeGuid", "false")]
    [InlineData("containerId", "\"bad\"")]
    [InlineData("nodeId", "0")]
    [InlineData("parentNodeId", "10001")]
    [InlineData("locationPaths", "[1]")]
    [InlineData("busNumber", "-1")]
    public void MalformedTopologyIsRejected(string key, string json)
    {
        var report = JsonNode.Parse(Export([Row("example")]))!;
        report["devices"]![0]!["topology"]![key] = JsonNode.Parse(json);
        Assert.Throws<ReportImportException>(() => Import(report.ToJsonString()));
    }

    [Fact]
    public void OlderRowsRemainWithoutTopology()
    {
        var row = Assert.Single(Import(Export([Row("legacy") with { Topology = null }])));
        Assert.Null(row.Topology);
        Assert.Null(new TopologyIndex([row]).Nodes[0].Parent);
    }
}
