using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum ReportFormat { Text, Csv, Json, Html }
public enum ReportScope { MissingDriver, Actionable, AllProblems, CurrentFilter, All }

public sealed record ReportOptions(ReportScope Scope = ReportScope.Actionable, string? AppVersion = null,
    DateTimeOffset? ScannedAt = null, SearchTarget? Target = null, IReadOnlyList<Device>? CurrentDevices = null,
    DiagnosticSnapshot? Snapshot = null, bool DeduplicateLinks = false);

public static class Reports
{
    private sealed record Link(string Name, string Url, ProviderCategory Category);
    private sealed record SearchGroup(string Identifier, IdKind Kind, Link[] Links);
    private sealed record Row(string Name, string Description, string Manufacturer, string Class, uint? ProblemCode,
        string Problem, DeviceState State, string? Hint, string[] HardwareIds, string[] CompatibleIds,
        SearchId[] ShortenedIds, HardwareIdentity? Identification, IReadOnlyList<SupportSite> OfficialSources,
        string? InstanceId, SearchGroup[] Searches);
    private sealed record Summary(int Total, int MissingDriver, int OtherProblems, int Disabled, int StatusUnavailable);

    public static string Render(ReportFormat format, ComputerInfo computer, IEnumerable<Device> devices,
        IEnumerable<SearchProvider> providers, Labels labels, bool includeInstanceId = false, ReportOptions? options = null)
    {
        options ??= new();
        var target = options.Target ?? SearchTarget.Resolve(computer);
        var enabled = providers.Where(p => p.Enabled).ToArray();
        var uniqueLinks = options.DeduplicateLinks ? new HashSet<string>(StringComparer.Ordinal) : null;
        var rows = Select(devices, options).Select(device =>
            MakeRow(device, computer, target, enabled, labels, includeInstanceId, format is ReportFormat.Html or ReportFormat.Json,
                uniqueLinks)).ToArray();
        var summary = new Summary(rows.Length,
            rows.Count(row => row.State == DeviceState.MissingDriver), rows.Count(row => row.State == DeviceState.Problem),
            rows.Count(row => row.State == DeviceState.Disabled), rows.Count(row => row.State == DeviceState.Unknown));

        return format switch
        {
            ReportFormat.Json => JsonSerializer.Serialize(new
            {
                SchemaVersion = 3,
                Source = options.Snapshot?.Imported == true ? "imported" : "local",
                IsComplete = options.Scope == ReportScope.All && options.Snapshot?.IsComplete == true,
                ScanCompleted = options.Snapshot?.ScanCompleted,
                OriginalScope = options.Snapshot?.Imported == true ? (ReportScope?)options.Snapshot.EffectiveOriginalScope : null,
                OriginalAppVersion = options.Snapshot?.Imported == true ? options.Snapshot.EffectiveOriginalVersion : null,
                AppVersion = options.AppVersion,
                ScannedAt = options.ScannedAt,
                options.Scope,
                Computer = computer,
                Target = target,
                Summary = summary,
                Devices = rows
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
            }),
            ReportFormat.Csv => Csv(computer, rows, includeInstanceId, options, target),
            ReportFormat.Html => Html(computer, rows, labels, options, target, summary),
            _ => Text(computer, rows, labels, options, target, summary)
        };
    }

    private static IEnumerable<Device> Select(IEnumerable<Device> devices, ReportOptions options) => options.Scope switch
    {
        ReportScope.MissingDriver => devices.Where(device => device.Status.Matches(DeviceFilter.MissingDriver)),
        ReportScope.AllProblems => devices.Where(device => device.Status.Matches(DeviceFilter.AllProblems)),
        ReportScope.CurrentFilter => options.CurrentDevices ?? [],
        ReportScope.All => devices,
        _ => devices.Where(device => device.Status.Matches(DeviceFilter.Actionable))
    };

    private static Row MakeRow(Device device, ComputerInfo computer, SearchTarget target, SearchProvider[] providers,
        Labels labels, bool includeInstanceId, bool includeSearches, HashSet<string>? uniqueLinks)
    {
        var name = string.IsNullOrWhiteSpace(device.Name) ? labels.T("Неизвестное устройство", "Unknown device") : device.Name;
        var choices = HardwareIds.Options(device.HardwareIds, device.CompatibleIds, device.Name,
            device.Identification?.ModelQuery, computer.ModelQuery);
        var shortened = choices.Where(id => id.Kind is IdKind.WithoutRevision or IdKind.VendorDevice).ToArray();
        var official = OfficialSupport.Find(device, computer)
            .Where(site => uniqueLinks?.Add(site.Url) != false).ToArray();
        var searches = new List<SearchGroup>();
        if (includeSearches)
        {
            var seen = uniqueLinks ?? new HashSet<string>(StringComparer.Ordinal);
            foreach (var choice in choices.GroupBy(choice => choice.Kind)
                .SelectMany(group => group.Take(group.Key == IdKind.Full ? 2 : 1)))
            {
                var links = (from provider in providers
                             let url = provider.BuildSearch(choice, target)
                             where url is not null && seen.Add(url.AbsoluteUri)
                             select new Link(labels.Provider(provider), url.AbsoluteUri, provider.Category)).ToArray();
                if (links.Length > 0)
                    searches.Add(new(choice.Value, choice.Kind, links));
            }
        }

        return new(name, device.Description, device.Manufacturer, device.Class, device.Status.ProblemCode,
            labels.Problem(device.Status), device.Status.State, labels.DiagnosticHint(device), device.HardwareIds,
            device.CompatibleIds, shortened, device.Identification, official,
            includeInstanceId && device.InstanceId.Length > 0 ? device.InstanceId : null, searches.ToArray());
    }

    private static string Csv(ComputerInfo computer, Row[] rows, bool includeInstanceId, ReportOptions options, SearchTarget target)
    {
        const string headers = "AppVersion,ScannedAt,TargetOS,TargetArchitecture,Windows,Architecture,ComputerManufacturer,ComputerModel,Name,Description,Manufacturer,Class,ProblemCode,Problem,Hint,HardwareIds,ShortenedIds,CompatibleIds,DatabaseVendor,DatabaseModel,DatabaseSubsystem,VendorId,DeviceId,SubsystemId,DatabaseSource,DatabaseSnapshot,OfficialSources";
        var csv = new StringBuilder(headers + (includeInstanceId ? ",InstanceId" : "") + "\r\n");
        foreach (var row in rows)
        {
            var match = row.Identification;
            List<string> cells = [options.AppVersion ?? "", options.ScannedAt?.ToString("O") ?? "", target.Windows ?? "",
                target.Architecture ?? "", computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model,
                row.Name, row.Description, row.Manufacturer, row.Class, row.ProblemCode?.ToString() ?? "", row.Problem,
                row.Hint ?? "", string.Join("\n", row.HardwareIds), string.Join("\n", row.ShortenedIds.Select(id => id.Value)),
                string.Join("\n", row.CompatibleIds), match?.Vendor ?? "", match?.Model ?? "", match?.Subsystem ?? "",
                match?.VendorId ?? "", match?.DeviceId ?? "", match?.SubsystemId ?? "", match?.Source ?? "", match?.Snapshot ?? "",
                string.Join("\n", row.OfficialSources.Select(site => $"{site.Name} {site.Url}"))];
            if (includeInstanceId)
                cells.Add(row.InstanceId ?? "");
            csv.AppendJoin(',', cells.Select(EscapeCsv)).Append("\r\n");
        }
        return csv.ToString();
    }

    private static string EscapeCsv(string value)
    {
        if (value.Length > 0 && (value[0] is '\t' or '\r' or '\n' ||
            value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'))
            value = "'" + value;
        return '"' + value.Replace("\"", "\"\"") + '"';
    }

    private static string Text(ComputerInfo computer, Row[] rows, Labels labels, ReportOptions options,
        SearchTarget target, Summary summary)
    {
        var report = new StringBuilder("DriverScout ").AppendLine(options.AppVersion ?? "")
            .AppendLine(Metadata(computer, labels, options, target)).AppendLine(SummaryLine(summary, labels));
        if (rows.Length == 0)
            report.AppendLine(labels.T("В выбранной области нет устройств.", "No devices in the selected scope."));
        foreach (var row in rows)
        {
            report.AppendLine().AppendLine(row.Name).AppendLine(row.Description)
                .AppendLine($"{row.Manufacturer} / {row.Class}").AppendLine($"{row.ProblemCode} · {row.Problem}");
            if (row.Hint is not null)
                report.AppendLine(row.Hint);
            if (row.Identification is { } match)
                report.AppendLine(labels.T("Совпадение базы", "Database match")).AppendLine(IdentityLine(match));
            report.AppendLine("Hardware IDs").AppendLine(string.Join("\n", row.HardwareIds))
                .AppendLine(labels.T("Сокращённые ID", "Shortened IDs")).AppendLine(string.Join("\n", row.ShortenedIds.Select(id => id.Value)))
                .AppendLine("Compatible IDs").AppendLine(string.Join("\n", row.CompatibleIds));
            foreach (var site in row.OfficialSources)
                report.AppendLine($"{SupportLabel(site, labels)}: {site.Url}");
            if (row.InstanceId is not null)
                report.Append("Device Instance ID  ").AppendLine(row.InstanceId);
        }

        return report.AppendLine().AppendLine("Lanakod · https://lanakod.com").ToString();
    }

    private static string Html(ComputerInfo computer, Row[] rows, Labels labels, ReportOptions options, SearchTarget target,
        Summary summary)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
        var html = new StringBuilder("<!doctype html><html lang=\"")
            .Append(labels.English ? "en" : "ru")
            .Append("\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("""
                <title>DriverScout</title><style>
                :root{color-scheme:light dark;--surface:#fff;--line:#cbd5e1;--page:#f4f6fb;--fg:#172234;--bad:#a32435;--warn:#795300;--good:#17613b}
                @media(prefers-color-scheme:dark){:root{--surface:#181c24;--line:#414a59;--page:#111318;--fg:#f3f4f6;--bad:#ff9da7;--warn:#fbbf24;--good:#66dc9e}}
                body{font:1rem/1.5 system-ui;max-width:70rem;margin:1.75rem auto;padding:0 1rem;background:var(--page);color:var(--fg)}
                article,header{background:var(--surface);border:1px solid var(--line);border-radius:.5rem;padding:1rem;margin:1rem 0}
                .problem{font-weight:600}.missingdriver{color:var(--warn)}.problem.problem-state{color:var(--bad)}.healthy{color:var(--good)}
                pre,code,a{white-space:pre-wrap;overflow-wrap:anywhere}pre{padding:.75rem;border:1px solid var(--line);font-size:.875rem}
                details>summary{cursor:pointer;margin:.5rem 0}li{margin:.25rem 0}footer{margin:1rem 0}
                </style><header><h1>DriverScout
                """).Append(' ').Append(E(options.AppVersion)).Append("</h1><p>").Append(E(Metadata(computer, labels, options, target)))
            .Append("</p><strong>").Append(E(SummaryLine(summary, labels))).Append("</strong><p>")
            .Append(E(labels.Advice)).Append("</p></header>");
        if (rows.Length == 0)
            html.Append("<p>").Append(E(labels.T("В выбранной области нет устройств.", "No devices in the selected scope."))).Append("</p>");
        foreach (var row in rows)
        {
            var state = row.State == DeviceState.Problem ? "problem-state" : row.State.ToString().ToLowerInvariant();
            html.Append("<article><h2>").Append(E(row.Name)).Append("</h2><p>").Append(E(row.Description))
                .Append("</p><p>").Append(E($"{row.Manufacturer} / {row.Class}")).Append("</p><p class=\"problem ")
                .Append(state).Append("\">").Append(E($"{row.ProblemCode} · {row.Problem}".TrimStart(' ', '·'))).Append("</p>");
            if (row.Hint is not null)
                html.Append("<p>").Append(E(row.Hint)).Append("</p>");
            if (row.Identification is { } match)
                html.Append("<p><strong>").Append(E(labels.T("Совпадение базы", "Database match"))).Append("</strong> · ")
                    .Append(E(IdentityLine(match))).Append("</p>");
            if (row.OfficialSources.Count > 0)
            {
                html.Append("<h3>").Append(E(labels.T("Официальная поддержка", "Official support"))).Append("</h3><ul>");
                foreach (var site in row.OfficialSources)
                    AppendLink(SupportLabel(site, labels), site.Url);
                html.Append("</ul>");
            }
            AppendIds("Hardware IDs", row.HardwareIds);
            AppendIds(labels.T("Сокращённые ID", "Shortened IDs"), row.ShortenedIds.Select(id => id.Value));
            AppendIds("Compatible IDs", row.CompatibleIds);
            if (row.InstanceId is not null)
                AppendIds("Device Instance ID", [row.InstanceId]);
            if (row.Searches.Length > 0)
                html.Append("<h3>").Append(E(labels.T("Поисковые ссылки", "Search links"))).Append("</h3>");
            foreach (var search in row.Searches)
            {
                html.Append("<details><summary>").Append(E(labels.Kind(search.Kind))).Append(" · <code>")
                    .Append(E(search.Identifier)).Append("</code></summary>");
                foreach (var group in search.Links.GroupBy(link => link.Category).OrderBy(g => g.Key == ProviderCategory.Official ? 0 : 1))
                {
                    var title = group.Key switch
                    {
                        ProviderCategory.Official => labels.T("Официальные источники", "Official sources"),
                        ProviderCategory.ThirdParty => labels.T("Сторонние каталоги", "Third-party catalogs"),
                        _ => labels.T("Поисковики", "Search engines")
                    };
                    html.Append("<strong>").Append(E(title)).Append("</strong><ul>");
                    foreach (var link in group)
                        AppendLink(link.Name, link.Url);
                    html.Append("</ul>");
                }
                html.Append("</details>");
            }

            html.Append("</article>");
        }
        return html.Append("<footer>Maxim Malakhov (Lanakod) · <a rel=\"noreferrer\" href=\"https://lanakod.com\">lanakod.com</a></footer></html>").ToString();

        void AppendIds(string title, IEnumerable<string> ids)
        {
            var values = string.Join("\n", ids);
            if (values.Length > 0)
                html.Append("<h3>").Append(E(title)).Append("</h3><pre>").Append(E(values)).Append("</pre>");
        }

        void AppendLink(string name, string url) =>
            html.Append("<li><a rel=\"noreferrer\" href=\"").Append(E(url)).Append("\">").Append(E(name)).Append("</a></li>");
    }

    private static string SupportLabel(SupportSite site, Labels labels) =>
        (site.Scope == SupportScope.Computer ? labels.T("Поддержка OEM", "OEM support") :
            labels.T("Поддержка компонента", "Component support")) + " · " + site.Name;

    private static string IdentityLine(HardwareIdentity match) => string.Join(" · ", new[]
    {
        match.Vendor, match.Model, match.Subsystem, match.Source, match.Snapshot, $"Vendor ID {match.VendorId}",
        match.DeviceId is { } device ? $"Device ID {device}" : null,
        match.SubsystemId is { } subsystem ? $"SUBSYS {subsystem}" : null
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    private static string SummaryLine(Summary summary, Labels labels) =>
        labels.T($"В отчёте: {summary.Total} · Без драйвера: {summary.MissingDriver} · Другие проблемы: {summary.OtherProblems} · Отключены: {summary.Disabled} · Статус недоступен: {summary.StatusUnavailable}",
            $"Included devices: {summary.Total} · Missing driver: {summary.MissingDriver} · Other problems: {summary.OtherProblems} · Disabled: {summary.Disabled} · Status unavailable: {summary.StatusUnavailable}");

    private static string Metadata(ComputerInfo computer, Labels labels, ReportOptions options, SearchTarget target) =>
        string.Join(" · ", new[] { computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model,
            options.Snapshot?.Imported == true ? labels.T("Импортированный снимок", "Imported snapshot") : "",
            options.ScannedAt is { } time ? $"{labels.T("Сканирование", "Scanned")} {time:O}" : "",
            $"{labels.T("Целевая ОС и архитектура", "Target OS and architecture")}: " +
                (target.Display.Length > 0 ? target.Display : labels.T("не указаны", "unspecified"))
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
}
