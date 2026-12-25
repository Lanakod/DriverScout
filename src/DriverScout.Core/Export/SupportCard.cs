using System.Text;
using System.Text.RegularExpressions;

namespace DriverScout.Core;

public enum TicketField { Name, Class, Manufacturer, Platform, Problem, Context, Hardware, Match, Driver, Identification, Advice, Source, Presence, Connection }

public static partial class SupportCard
{
    public static IReadOnlyDictionary<TicketField, (string Caption, string Value)> Fields(Device device,
        ComputerInfo computer, Labels labels, string version, DateTimeOffset? scannedAt, bool imported, bool stale = false, DiagnosticSnapshot? snapshot = null)
    {
        var entries = new Dictionary<TicketField, (string Caption, string Value)>();
        var unknown = labels.T("Нет данных", "Unavailable");
        void Field(TicketField field, string caption, string? value) =>
            entries[field] = (caption, string.IsNullOrWhiteSpace(value) ? unknown : value);

        var privateLocations = Reports.SensitiveLocations(device.Topology);
        bool ContainsLocation(string value) => privateLocations.Any(id => value.Contains(id, StringComparison.OrdinalIgnoreCase));

        string? Safe(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || ContainsLocation(value) || Sensitive().IsMatch(value) ||
                (device.InstanceId.Length > 0 && value.Contains(device.InstanceId, StringComparison.OrdinalIgnoreCase)) ||
                (device.DriverKey is { Length: > 0 } key && value.Contains(key, StringComparison.OrdinalIgnoreCase)) ||
                (Reports.SerialFromInstance(device.InstanceId) is { } serial && value.Contains(serial, StringComparison.OrdinalIgnoreCase)))
                return null;
            return value;
        }

        bool Allowed(string id) => !ContainsLocation(id) && Reports.IsShareableId(id, device.InstanceId, Reports.SerialFromInstance(device.InstanceId)) &&
            !id.Any(char.IsControl) && !id.Contains('/') && !id.Contains('@') && !id.Contains(':') &&
            (device.DriverKey is not { Length: > 0 } key || !id.Contains(key, StringComparison.OrdinalIgnoreCase));
        Field(TicketField.Name, labels.T("Устройство", "Device"), Safe(device.Name));
        Field(TicketField.Class, labels.T("Класс", "Class"), Safe(device.Class));
        Field(TicketField.Manufacturer, labels.T("Производитель", "Manufacturer"), Safe(device.Manufacturer));
        Field(TicketField.Platform, labels.T("Платформа", "Platform"),
            string.Join(' ', new[] { Safe(computer.Windows), Safe(computer.Architecture) }.Where(s => s is not null)));
        Field(TicketField.Problem, "Problem Code", device.IsAbsent ? device.Presence.Describe(labels) :
            (device.Status.ProblemCode?.ToString() ?? "—") + " · " + labels.Problem(device.Status));
        Field(TicketField.Presence, labels.T("Присутствие", "Presence"), device.Presence.Describe(labels));
        var connection = device.Topology is not { } link ? null : link.ParentOutside ?
            labels.T("Родитель вне снимка", "Parent outside snapshot") :
            link.ParentNodeId != null || !string.IsNullOrEmpty(link.ParentInstanceId) ?
                labels.T("Указан родитель PnP", "PnP parent reported") : labels.T("Родитель не указан", "Parent not recorded");
        Field(TicketField.Connection, labels.T("Подключение", "Connection"), connection);
        var diagnostic = device.Diagnostics;
        Field(TicketField.Context, "NTSTATUS", diagnostic is null ? null : (diagnostic with { StatusMessage = null }).StatusText(labels));
        Field(TicketField.Hardware, "Hardware IDs", string.Join(Environment.NewLine, device.HardwareIds.Where(Allowed)));
        Field(TicketField.Match, "MatchingDeviceId", diagnostic?.MatchingDeviceId is { } match && Allowed(match)
            ? $"{match} · {diagnostic.MatchText(device, labels)}" : null);
        Field(TicketField.Driver, labels.T("Драйвер", "Driver"), string.Join(" · ",
            new[] { Safe(device.DriverProvider), Safe(device.DriverVersion), Safe(device.DriverInf) }.Where(v => v is not null)));
        Field(TicketField.Identification, labels.T("Локальная база", "Local database"),
            device.Identification is { } info ? $"{info.ModelQuery ?? info.Vendor} · {info.Source} {info.Snapshot}" : null);
        Field(TicketField.Advice, labels.T("Сводка", "Summary"), device.IsAbsent ? device.Presence.Describe(labels) : labels.DiagnosticHint(device) ?? labels.State(device.Status.State));
        var source = imported ? labels.T("Отчёт", "Report") : labels.T("Локальный снимок", "Local snapshot");
        if (snapshot is not null)
            source += " · " + Reports.ScopeLine(snapshot, labels);
        Field(TicketField.Source, labels.T("Источник", "Source"), $"DriverScout {version} · {source} · " +
            (scannedAt?.ToString("O") ?? unknown) + (stale ? labels.T(" · Устарел", " · Stale") : ""));
        return entries;
    }

    public static string Render(IReadOnlyDictionary<TicketField, (string Caption, string Value)> fields,
        IEnumerable<TicketField> selected, bool markdown)
    {
        var text = new StringBuilder();
        foreach (var field in selected.Distinct())
        {
            var (name, value) = fields[field];
            if (markdown)
                text.Append("**").Append(name).AppendLine("**").AppendLine().Append("    ")
                    .AppendLine(value.ReplaceLineEndings("\n    ")).AppendLine();
            else
                text.Append(name).Append(": ").AppendLine(value);
        }
        return text.ToString().TrimEnd();
    }

    [GeneratedRegex(@"[\\/@:]|\b(?:[a-z0-9-]+\.)+(?:local|com|net|org|io|internal|corp|test)\b|\b(?:\d+\.){3}\d+\b|\b(?:serial|s/n|sn|token|key)\s*[=:]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sensitive();
}
