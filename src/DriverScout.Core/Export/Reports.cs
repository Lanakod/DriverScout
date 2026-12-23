using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum ReportFormat { Text, Csv, Json, Html }

public static class Reports
{
    private sealed record Link(string Name, string Url);
    private sealed record Row(string Name, string Description, string Manufacturer, string Class, uint? ProblemCode,
        string Problem, string[] HardwareIds, string[] CompatibleIds, string? InstanceId, Link[] Links);

    public static string Render(ReportFormat format, ComputerInfo computer, IEnumerable<Device> devices,
        IEnumerable<SearchProvider> providers, Labels labels, bool includeInstanceId = false)
    {
        var enabled = providers.Where(p => p.Enabled).ToArray();
        var rows = devices.Where(d => d.Status.Matches(DeviceFilter.AllProblems)).Select(device =>
        {
            var name = string.IsNullOrWhiteSpace(device.Name) ? labels.T("Неизвестное устройство", "Unknown device") : device.Name;
            var options = HardwareIds.Options(device.HardwareIds, device.CompatibleIds, device.Name);
            var links = (from id in options.Take(1)
                         from provider in enabled
                         let url = provider.Build(id.Value)
                         where url is not null
                         select new Link(labels.Provider(provider), url.AbsoluteUri)).ToArray();
            return new Row(name, device.Description, device.Manufacturer, device.Class, device.Status.ProblemCode,
                labels.Problem(device.Status), device.HardwareIds, device.CompatibleIds,
                includeInstanceId ? device.InstanceId : null, links);
        }).ToArray();

        return format switch
        {
            ReportFormat.Json => JsonSerializer.Serialize(new { Computer = computer, Devices = rows },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                }),
            ReportFormat.Csv => Csv(computer, rows, includeInstanceId),
            ReportFormat.Html => Html(computer, rows, labels),
            _ => Text(computer, rows, labels)
        };
    }

    private static string Csv(ComputerInfo computer, Row[] rows, bool includeInstanceId)
    {
        var headers = "Windows,Architecture,ComputerManufacturer,ComputerModel,Name,Description,Manufacturer,Class,ProblemCode,Problem,HardwareIds,CompatibleIds";
        var csv = new StringBuilder(headers + (includeInstanceId ? ",InstanceId" : "") + "\r\n");
        foreach (var row in rows)
        {
            List<string> cells = [computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model,
                row.Name, row.Description, row.Manufacturer, row.Class, row.ProblemCode?.ToString() ?? "", row.Problem,
                string.Join("\n", row.HardwareIds), string.Join("\n", row.CompatibleIds)];
            if (includeInstanceId)
                cells.Add(row.InstanceId ?? "");
            csv.AppendJoin(',', cells.Select(EscapeCsv)).Append("\r\n");
        }
        return csv.ToString();
    }

    private static string EscapeCsv(string value)
    {
        // Keep spreadsheet programs from interpreting device-supplied text as formulas.
        if (value.Length > 0 && (value[0] is '\t' or '\r' or '\n' ||
            value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'))
            value = "'" + value;
        return '"' + value.Replace("\"", "\"\"") + '"';
    }

    private static string Text(ComputerInfo computer, Row[] rows, Labels labels)
    {
        var report = new StringBuilder("DriverScout\n").AppendLine(SystemLine(computer));
        if (rows.Length == 0)
            report.AppendLine(labels.T("Проблемные устройства отсутствуют.", "No problem devices."));
        foreach (var row in rows)
        {
            report.AppendLine().AppendLine(row.Name).AppendLine(row.Description)
                .AppendLine($"{row.Manufacturer} / {row.Class}").AppendLine($"{row.ProblemCode} · {row.Problem}")
                .AppendLine("Hardware IDs").AppendLine(string.Join("\n", row.HardwareIds))
                .AppendLine("Compatible IDs").AppendLine(string.Join("\n", row.CompatibleIds));
            if (row.InstanceId is not null)
                report.Append("Device Instance ID  ").AppendLine(row.InstanceId);
        }

        return report.ToString();
    }

    private static string Html(ComputerInfo computer, Row[] rows, Labels labels)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        var html = new StringBuilder("<!doctype html><html lang=\"")
            .Append(labels.English ? "en" : "ru")
            .Append("\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<title>DriverScout</title><style>:root{color-scheme:light dark}body{font:1rem system-ui;max-width:65rem;margin:2rem auto;padding:0 1rem}article{border-top:1px solid gray}pre{white-space:pre-wrap;overflow-wrap:anywhere}li{margin:.25rem 0}</style>")
            .Append("<h1>DriverScout</h1><p>").Append(E(SystemLine(computer))).Append("</p><p>")
            .Append(E(labels.Advice)).Append("</p>");
        if (rows.Length == 0)
            html.Append("<p>").Append(labels.T("Проблемные устройства отсутствуют.", "No problem devices.")).Append("</p>");
        foreach (var row in rows)
        {
            html.Append("<article><h2>").Append(E(row.Name)).Append("</h2><p>").Append(E(row.Description))
                .Append("</p><p>").Append(E($"{row.Manufacturer} / {row.Class} · {row.ProblemCode} · {row.Problem}"))
                .Append("</p><h3>Hardware IDs</h3><pre>").Append(E(string.Join("\n", row.HardwareIds)))
                .Append("</pre><h3>Compatible IDs</h3><pre>").Append(E(string.Join("\n", row.CompatibleIds))).Append("</pre>");
            if (row.InstanceId is not null)
                html.Append("<h3>Device Instance ID</h3><pre>").Append(E(row.InstanceId)).Append("</pre>");
            html.Append("<ul>");
            foreach (var link in row.Links)
                html.Append("<li><a rel=\"noreferrer\" href=\"").Append(E(link.Url)).Append("\">")
                    .Append(E(link.Name)).Append("</a></li>");
            html.Append("</ul></article>");
        }

        return html.Append("</html>").ToString();
    }

    private static string SystemLine(ComputerInfo computer) =>
        string.Join(" · ", new[] { computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
}
