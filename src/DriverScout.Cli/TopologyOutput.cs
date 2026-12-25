using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DriverScout.Core;

namespace DriverScout.Cli;

internal static class TopologyOutput
{
    private sealed record Entry(int Node, int? Parent, int Depth, string Name, Presence Presence,
        DeviceState State, ParentQuality Link, int ProblemsInBranch, int OmittedChildren, string? InstanceId);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static string Sanitize(string value) =>
        new(value.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format
            ? ' ' : c).ToArray());

    internal static string Render(DiagnosticSnapshot snapshot, string? filter, int limit, bool sensitive,
        ReportFormat format, CancellationToken token)
    {
        var index = new TopologyIndex(snapshot.Devices, token);
        IEnumerable<TopologyNode> roots = index.Roots;
        if (filter != null)
        {
            // The input can contain duplicate display names. Never silently pick one.
            var matches = index.Nodes.Where(node => filter.StartsWith('#') ? filter == $"#{node.Number}" :
                node.Device.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                node.Device.HardwareIds.Any(id => id.Contains(filter, StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
            if (matches.Length != 1)
                throw new ArgumentException(matches.Length == 0 ? "Device not found." : "Ambiguous device. Choose #N from the unfiltered listing.");
            roots = matches;
        }

        var rows = new List<Entry>();
        var pending = new Stack<(TopologyNode Node, int Depth)>();
        foreach (var root in roots.Reverse())
            pending.Push((root, 0));
        while (pending.TryPop(out var item))
        {
            token.ThrowIfCancellationRequested();
            var node = item.Node;
            var device = node.Device;
            var truncated = item.Depth == limit ? node.Children.Count : 0;
            rows.Add(new(node.Number, item.Depth == 0 ? null : node.Parent?.Number, item.Depth,
                Reports.DisplayName(device, sensitive), device.Presence, device.Status.State, node.Quality,
                node.Problems, truncated, sensitive && device.InstanceId.Length > 0 ? Sanitize(device.InstanceId) : null));
            if (item.Depth < limit)
                for (int i = node.Children.Count - 1; i >= 0; i--)
                    pending.Push((node.Children[i], item.Depth + 1));
        }

        if (format == ReportFormat.Json)
            return JsonSerializer.Serialize(new
            {
                imported = snapshot.Imported,
                snapshot.ScanCoverage,
                snapshot.Scope,
                sourceComplete = snapshot.IsComplete,
                isComplete = snapshot.IsComplete && rows.Count == index.Nodes.Length,
                snapshot.SnapshotFreshness,
                snapshot.LastHardwareChangeAt,
                snapshot.ScannedAt,
                total = index.Nodes.Length,
                shown = rows.Count,
                nodes = rows
            }, Json) + Environment.NewLine;

        var result = new StringBuilder().Append(snapshot.Imported ? "Report" : "Local")
            .Append($" | {snapshot.ScanCoverage} | {snapshot.Scope} | {snapshot.SnapshotFreshness} | ")
            .AppendLine($"{(snapshot.IsComplete && rows.Count == index.Nodes.Length ? "complete" : "partial")} | {rows.Count}/{index.Nodes.Length}");
        foreach (var entry in rows)
        {
            token.ThrowIfCancellationRequested();
            result.Append(' ', entry.Depth * 2).Append($"#{entry.Node} {entry.Name} [{entry.Presence}, {entry.State}]");
            if (entry.Depth == 0)
                result.Append($" ({entry.Link})");
            if (entry.ProblemsInBranch > 0)
                result.Append($" problems={entry.ProblemsInBranch}");
            if (entry.OmittedChildren > 0)
                result.Append($" hidden children={entry.OmittedChildren}");
            if (entry.InstanceId is not null)
                result.Append(" · ").Append(entry.InstanceId);
            result.AppendLine();
        }
        return result.ToString();
    }
}
