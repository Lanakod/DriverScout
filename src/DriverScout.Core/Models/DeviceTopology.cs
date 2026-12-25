namespace DriverScout.Core;

public enum TopologyOrigin { Windows, Report }
public enum ParentQuality { Linked, Unknown, Missing, Ambiguous, Cycle, DepthLimit, MixedPresence }

public sealed record DeviceTopology(string? ParentInstanceId = null, string[]? LocationPaths = null,
    string? LocationInfo = null, Guid? ContainerId = null, string? EnumeratorName = null,
    Guid? BusTypeGuid = null, uint? BusNumber = null, uint? Address = null, uint? RemovalPolicy = null,
    TopologyOrigin Origin = TopologyOrigin.Windows, uint? NodeId = null, uint? ParentNodeId = null,
    bool ParentOutside = false);

public sealed class TopologyNode(Device device, int number)
{
    public Device Device { get; } = device;
    public int Number { get; } = number;
    public TopologyNode? Parent { get; internal set; }
    public ParentQuality Quality { get; internal set; }
    public int Problems { get; internal set; } = !device.IsAbsent && device.Status.State is DeviceState.Problem or DeviceState.MissingDriver or DeviceState.Disabled ? 1 : 0;
    internal List<TopologyNode> Branches { get; } = [];
    public IReadOnlyList<TopologyNode> Children => Branches;
    internal int Depth { get; set; }
    internal int Color { get; set; }

    public IEnumerable<TopologyNode> Ancestors()
    {
        for (var node = Parent; node != null; node = node.Parent)
            yield return node;
    }

    public IEnumerable<TopologyNode> Subtree()
    {
        var stack = new Stack<TopologyNode>();
        stack.Push(this);
        while (stack.TryPop(out var node))
        {
            yield return node;
            foreach (var child in node.Children.Reverse())
                stack.Push(child);
        }
    }

    internal void Detach(ParentQuality reason)
    {
        Parent = null;
        Quality = reason;
    }
}

public sealed class TopologyIndex
{
    public const int MaxDepth = 128;
    public TopologyNode[] Nodes { get; }
    public TopologyNode[] Roots { get; }
    private readonly Dictionary<string, TopologyNode?> _instances = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<Device, TopologyNode> _byDevice = new(ReferenceEqualityComparer.Instance);
    public TopologyNode? Lookup(Device device) => _byDevice.GetValueOrDefault(device);
    public TopologyNode? Find(string id) => _instances.GetValueOrDefault(id);

    public TopologyIndex(IEnumerable<Device> devices, CancellationToken cancellation = default)
    {
        Nodes = devices.Select((device, i) => new TopologyNode(device, i + 1)).ToArray();
        var local = new Dictionary<uint, TopologyNode?>();
        foreach (var node in Nodes)
        {
            cancellation.ThrowIfCancellationRequested();
            var device = node.Device;
            _byDevice[device] = node;
            if (!string.IsNullOrWhiteSpace(device.InstanceId) && !_instances.TryAdd(device.InstanceId, node))
                _instances[device.InstanceId] = null;
            if (device.Topology?.NodeId is uint id && !local.TryAdd(id, node))
                local[id] = null;
        }

        foreach (var node in Nodes)
        {
            var data = node.Device.Topology;
            if (data?.ParentNodeId is uint id)
                Connect(node, local.TryGetValue(id, out var parent), parent);
            else if (data?.ParentOutside == true)
                node.Detach(ParentQuality.Missing);
            else if (data?.Origin == TopologyOrigin.Windows && !string.IsNullOrWhiteSpace(data.ParentInstanceId))
                Connect(node, _instances.TryGetValue(data.ParentInstanceId, out var native), native);
            else
                node.Detach(ParentQuality.Unknown);
        }

        // Each node changes color at most twice. Discard every edge in a cycle.
        var path = new List<TopologyNode>();
        foreach (var start in Nodes)
        {
            cancellation.ThrowIfCancellationRequested();
            path.Clear();
            var current = start;
            while (current is { Color: 0 })
            {
                current.Color = 1;
                path.Add(current);
                current = current.Parent;
            }
            if (current is { Color: 1 })
                for (int i = path.Count - 1; i >= 0; i--)
                {
                    path[i].Detach(ParentQuality.Cycle);
                    if (path[i] == current)
                        break;
                }
            for (int i = path.Count - 1; i >= 0; i--)
            {
                var node = path[i];
                node.Color = 2;
                if (node.Parent is { } parent)
                {
                    if (parent.Device.Presence != node.Device.Presence)
                        node.Detach(ParentQuality.MixedPresence);
                    else if (parent.Depth >= MaxDepth)
                        node.Detach(ParentQuality.DepthLimit);
                    else
                    {
                        node.Depth = parent.Depth + 1;
                        parent.Branches.Add(node);
                    }
                }
            }
        }

        Roots = Nodes.Where(n => n.Parent == null).ToArray();
        var ordered = new List<TopologyNode>(Roots);
        for (int i = 0; i < ordered.Count; i++)
            ordered.AddRange(ordered[i].Children);
        for (int i = ordered.Count - 1; i >= 0; i--)
            if (ordered[i].Parent is { } parent)
                parent.Problems += ordered[i].Problems;
    }

    private static void Connect(TopologyNode child, bool found, TopologyNode? parent)
    {
        child.Parent = parent;
        child.Quality = parent != null ? ParentQuality.Linked : found ? ParentQuality.Ambiguous : ParentQuality.Missing;
    }
}
