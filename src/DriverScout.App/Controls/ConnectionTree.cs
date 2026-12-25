using DriverScout.Core;

namespace DriverScout.App;

internal sealed class ConnectionTree : TreeView
{
    private const int Page = 80;
    private readonly Labels _labels;
    private readonly HashSet<TopologyNode> _included = [];
    private readonly HashSet<TopologyNode> _matches = [];
    private readonly HashSet<TopologyNode> _selectionPath = [];
    private readonly Dictionary<TopologyNode, TreeNode> _loaded = [];
    private sealed record Next(TopologyNode[] Items, int Offset);

    internal Device? SelectedDevice => (SelectedNode?.Tag as TopologyNode)?.Device;

    internal ConnectionTree(Labels labels)
    {
        _labels = labels;
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        HideSelection = false;
        AccessibleName = labels.T("Устройства по подключению", "Devices by connection");
        BeforeExpand += (_, e) =>
        {
            if (e.Node is not { } node || node.Nodes.Count != 1)
                return;
            if (node.Tag is TopologyNode item && node.Nodes[0].Tag is null)
            {
                node.Nodes.Clear();
                Append(node.Nodes, item.Children.Where(_included.Contains).ToArray(), 0);
            }
        };
        NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node is { } clicked)
                More(clicked);
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && SelectedNode is { } node)
            {
                if (!More(node))
                    node.Toggle();
                e.Handled = true;
            }
        };
    }

    private bool More(TreeNode node)
    {
        if (node.Tag is not Next next)
            return false;
        var collection = node.Parent?.Nodes ?? Nodes;
        node.Remove();
        Append(collection, next.Items, next.Offset);
        SelectedNode = collection[next.Offset];
        return true;
    }

    private void Append(TreeNodeCollection list, TopologyNode[] items, int offset)
    {
        // Pin a distant selection to the first page without materializing earlier pages.
        if (offset == 0 && items.Length > Page && _selectionPath.Count != 0)
        {
            var position = Array.FindIndex(items, Page, _selectionPath.Contains);
            if (position >= 0)
                (items[0], items[position]) = (items[position], items[0]);
        }
        var end = Math.Min(offset + Page, items.Length);
        for (int i = offset; i < end; i++)
        {
            var item = items[i];
            var device = item.Device;
            var context = _matches.Contains(item) ? "" : _labels.T("[Контекст] ", "[Context] ");
            var count = item.Problems == 0 ? "" : _labels.T($" · проблем в ветви: {item.Problems}", $" · problems in branch: {item.Problems}");
            var presence = device.Presence == Presence.Present ? "" : $"[{device.Presence.Describe(_labels)}] ";
            var state = device.IsAbsent || device.Status.State == DeviceState.Healthy ? "" : $"[{_labels.State(device.Status.State)}] ";
            var name = string.IsNullOrWhiteSpace(device.Name) ? device.Class : device.Name;
            var node = new TreeNode($"{context}{presence}{state}{name} · #{item.Number}{count}") { Tag = item };
            if (item.Children.Any(_included.Contains))
                node.Nodes.Add("…");
            list.Add(node);
            _loaded.Add(item, node);
        }
        if (end < items.Length)
            list.Add(new TreeNode(_labels.T("Ещё… (Enter)", "More… (Enter)")) { Tag = new Next(items, end) });
    }

    internal void Display(TopologyIndex index, IEnumerable<Device> matches, Device? previous)
    {
        BeginUpdate();
        try
        {
            Nodes.Clear();
            _included.Clear();
            _matches.Clear();
            _loaded.Clear();
            var filter = new HashSet<Device>(matches, ReferenceEqualityComparer.Instance);
            TopologyNode? first = null;
            TopologyNode? preferred = null;
            foreach (var node in index.Nodes)
            {
                if (!filter.Contains(node.Device))
                    continue;
                first ??= node;
                if (ReferenceEquals(previous, node.Device))
                    preferred = node;
                _matches.Add(node);
                for (var item = node; item != null && _included.Add(item); item = item.Parent) { }
            }

            _selectionPath.Clear();
            if ((preferred ?? first) is { } selected)
            {
                _selectionPath.Add(selected);
                _selectionPath.UnionWith(selected.Ancestors());
            }
            foreach (var group in index.Roots.Where(_included.Contains).GroupBy(node => node.Quality))
            {
                var heading = Nodes.Add(Reason(group.Key, _labels));
                Append(heading.Nodes, group.ToArray(), 0);
                heading.Expand();
            }
            if ((preferred ?? first) is { } target)
                Reveal(target);
        }
        finally { EndUpdate(); }
    }

    internal static string Reason(ParentQuality quality, Labels labels) => quality switch
    {
        ParentQuality.MixedPresence => labels.T("Связь с другим состоянием присутствия", "Different parent presence"),
        ParentQuality.Missing => labels.T("Родитель вне снимка", "Parent outside snapshot"),
        ParentQuality.Cycle => labels.T("Циклическая связь", "Cyclic link"),
        ParentQuality.DepthLimit => labels.T("Предел глубины", "Depth limit"),
        ParentQuality.Ambiguous => labels.T("Неоднозначная связь", "Ambiguous parent"),
        _ => labels.T("Родитель неизвестен", "Unknown parent")
    };

    internal void GoUp()
    {
        if (SelectedNode?.Parent is { Tag: TopologyNode } parent)
            SelectedNode = parent;
        Focus();
    }

    private void Reveal(TopologyNode target)
    {
        foreach (var item in target.Ancestors().Reverse().Append(target))
        {
            var current = _loaded[item];
            if (item == target)
            {
                SelectedNode = current;
                current.EnsureVisible();
                return;
            }
            current.Expand();
        }
    }
}
