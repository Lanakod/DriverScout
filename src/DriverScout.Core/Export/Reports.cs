using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum ReportFormat { Text, Csv, Json, Html }
public enum ReportScope { MissingDriver, Actionable, AllProblems, CurrentFilter, All }

public sealed record ReportOptions(ReportScope Scope = ReportScope.Actionable, string? AppVersion = null,
    DateTimeOffset? ScannedAt = null, SearchTarget? Target = null, IReadOnlyList<Device>? CurrentDevices = null,
    DiagnosticSnapshot? Snapshot = null, bool DeduplicateLinks = false, bool IncludeDriverKey = false,
    bool IncludeCustomProviders = false, bool IncludeLogExcerpt = false)
{
    internal DateTimeOffset? ScanTime => Snapshot is { } snapshot ? snapshot.ScannedAt : ScannedAt;
}

public static class Reports
{
    private sealed record Link(string Name, string Url, ProviderCategory Category);
    private sealed record SearchGroup(string Identifier, IdKind Kind, Link[] Links);
    private sealed record Row(string Name, string Description, string Manufacturer, string Class, uint? ProblemCode,
        string Problem, DeviceState State, string? Hint, string[] HardwareIds, string[] CompatibleIds,
        SearchId[] ShortenedIds, HardwareIdentity? Identification, IReadOnlyList<SupportSite> OfficialSources,
        string? InstanceId, SearchGroup[] Searches, string? DriverProvider, string? DriverVersion, string? DriverInf,
        string? DriverKey, uint? DnStatus, uint? ConfigRet, bool? Disappeared, PropertyIssue[]? PropertyIssues,
        WindowsDiagnostics? Diagnostics, InstallHistory? Installation, [property: JsonIgnore] string[]? DiagnosticDetails)
    {
        public Presence Presence { get; init; }
        public PresenceSource PresenceSource { get; init; }
        public DeviceTopology? Topology { get; init; }
    }

    public static string Render(ReportFormat format, ComputerInfo computer, IEnumerable<Device> devices,
        IEnumerable<SearchProvider> providers, Labels labels, bool includeInstanceId = false, ReportOptions? options = null)
    {
        options ??= new();
        var target = options.Target ?? SearchTarget.Resolve(computer);
        var enabled = providers.Where(p => p.Enabled && (options.IncludeCustomProviders || IsBuiltIn(p))).ToArray();
        var uniqueLinks = options.DeduplicateLinks ? new HashSet<string>(StringComparer.Ordinal) : null;
        var selected = Select(devices, options).ToArray();
        var rows = selected.Select(device =>
            MakeRow(device, computer, target, enabled, labels, includeInstanceId, options.IncludeDriverKey,
                format is ReportFormat.Html or ReportFormat.Json, uniqueLinks, options.IncludeLogExcerpt)).ToArray();
        if (selected.Any(d => d.Topology is not null))
        {
            // Number only the selected rows. Filtered parents must not reveal their original IDs.
            var index = new TopologyIndex(selected);
            foreach (var node in index.Nodes)
            {
                if (node.Device.Topology is not { } data)
                    continue;
                var position = node.Number - 1;
                rows[position] = rows[position] with
                {
                    Topology = data with
                    {
                        Origin = TopologyOrigin.Report,
                        NodeId = (uint)node.Number,
                        ParentNodeId = (uint?)node.Parent?.Number,
                        ParentOutside = node.Quality == ParentQuality.Missing,
                        ParentInstanceId = includeInstanceId ? data.ParentInstanceId : null,
                        ContainerId = includeInstanceId ? data.ContainerId : null,
                        LocationInfo = includeInstanceId ? data.LocationInfo : null,
                        LocationPaths = includeInstanceId ? data.LocationPaths : null,
                        EnumeratorName = data.EnumeratorName is { } bus && IsPublicEnumerator(bus) ? bus :
                            includeInstanceId ? data.EnumeratorName : null
                    }
                };
            }
        }
        var summary = DeviceCounts.FromRows(selected);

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
                ScannedAt = options.ScanTime,
                ScanCoverage = options.Snapshot?.ScanCoverage ?? ScanCoverage.Unknown,
                SnapshotFreshness = options.Snapshot?.FailedAttempt is not null ? SnapshotFreshness.ScanFailed :
                    options.Snapshot?.SnapshotFreshness ?? SnapshotFreshness.Unknown,
                options.Snapshot?.LastHardwareChangeAt,
                options.Snapshot?.FailedAttempt,
                options.Scope,
                Computer = computer,
                Target = target,
                Summary = summary,
                PresenceCounts = PresenceCounts.From(selected),
                Devices = rows
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
            }),
            ReportFormat.Csv => Csv(computer, rows, includeInstanceId, options, target, labels),
            ReportFormat.Html => Html(computer, rows, labels, options, target, summary),
            _ => Text(computer, rows, labels, options, target, summary)
        };
    }

    internal static bool IsPublicEnumerator(string value) => value.ToUpperInvariant() is
        "PCI" or "USB" or "ACPI" or "HID" or "BTH" or "BTHENUM" or "ROOT" or "SWD" or "HDAUDIO" or "USBSTOR";

    private static IEnumerable<Device> Select(IEnumerable<Device> devices, ReportOptions options) => options.Scope switch
    {
        ReportScope.MissingDriver => devices.Where(device => device.Matches(DeviceFilter.MissingDriver)),
        ReportScope.AllProblems => devices.Where(device => device.Matches(DeviceFilter.AllProblems)),
        ReportScope.CurrentFilter => options.CurrentDevices ?? [],
        ReportScope.All => devices,
        _ => devices.Where(device => device.Matches(DeviceFilter.Actionable))
    };

    internal static bool IsBuiltIn(SearchProvider provider) => SearchProvider.BuiltIn.Any(builtIn =>
        builtIn.Key == provider.Key && builtIn.Name == provider.Name &&
        builtIn.Template == provider.Template && builtIn.Category == provider.Category);

    private static Row MakeRow(Device device, ComputerInfo computer, SearchTarget target, SearchProvider[] providers,
        Labels labels, bool includeInstanceId, bool includeDriverKey, bool includeSearches, HashSet<string>? uniqueLinks, bool includeLogExcerpt)
    {
        var serial = includeInstanceId ? null : SerialFromInstance(device.InstanceId);
        var locations = includeInstanceId ? [] : SensitiveLocations(device.Topology);
        bool Allowed(string id) => IsShareableId(id, device.InstanceId, serial) &&
            !locations.Any(secret => id.Contains(secret, StringComparison.OrdinalIgnoreCase));
        string? Redact(string? value)
        {
            if (value is null)
                return null;
            foreach (var secret in locations)
                value = value.Replace(secret, "[redacted]", StringComparison.OrdinalIgnoreCase);
            if (!includeInstanceId && device.InstanceId.Length > 0)
                value = value.Replace(device.InstanceId, "[redacted]", StringComparison.OrdinalIgnoreCase);
            if (serial is not null)
                value = value.Replace(serial, "[redacted]", StringComparison.OrdinalIgnoreCase);
            if (!includeDriverKey && device.DriverKey is { Length: > 0 } key)
                value = value.Replace(key, "[redacted]", StringComparison.OrdinalIgnoreCase);
            return value;
        }
        var name = string.IsNullOrWhiteSpace(device.Name) ? labels.T("Неизвестное устройство", "Unknown device") : Redact(device.Name)!;
        var hardware = includeInstanceId ? device.HardwareIds : device.HardwareIds.Where(Allowed).ToArray();
        var compatible = includeInstanceId ? device.CompatibleIds : device.CompatibleIds.Where(Allowed).ToArray();
        var choices = HardwareIds.Options(hardware, compatible, name, Redact(device.Identification?.ModelQuery), Redact(computer.ModelQuery));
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

        var diagnostics = device.Diagnostics is { } data ? data with
        {
            MatchingDeviceId = data.MatchingDeviceId is { } id && (includeInstanceId || IsShareableId(id, device.InstanceId, serial))
                ? Redact(id) : null,
            DriverDescription = Redact(data.DriverDescription),
            DriverInfSection = Redact(data.DriverInfSection),
            BusReportedDeviceDescription = Redact(data.BusReportedDeviceDescription),
            DeviceService = Redact(data.DeviceService),
            StatusMessage = Redact(data.StatusMessage)
        } : null;
        var history = device.Installation is { } analysis ? analysis with
        {
            SanitizedExcerpt = includeLogExcerpt ? analysis.SanitizedExcerpt?.Where(InstallationLog.IsSanitized)
                .Take(InstallationLog.MaxLines).ToArray() : null
        } : null;
        var diagnosticsText = (diagnostics?.Lines(device with { HardwareIds = hardware, CompatibleIds = compatible }, labels) ?? [])
            .Concat(history?.Lines(labels) ?? []).Concat(history?.SanitizedExcerpt ?? []).ToArray();
        return new(name, Redact(device.Description)!, Redact(device.Manufacturer)!, Redact(device.Class)!, device.Status.ProblemCode,
            device.IsAbsent ? labels.T("Отсутствует", "Not present") : labels.Problem(device.Status),
            device.Status.State, device.IsAbsent ? null : labels.DiagnosticHint(device), hardware,
            compatible, shortened, device.Identification, official,
            includeInstanceId && device.InstanceId.Length > 0 ? device.InstanceId : null, searches.ToArray(),
            Redact(device.DriverProvider), Redact(device.DriverVersion), Redact(device.DriverInf),
            includeDriverKey ? device.DriverKey : null, device.Status.Flags, device.Status.Result,
            device.Status.Disappeared, device.PropertyIssues?.Select(issue => issue with { Property = Redact(issue.Property)! }).ToArray(),
            diagnostics, history, diagnosticsText.Length == 0 ? null : diagnosticsText)
        {
            Presence = device.Presence,
            PresenceSource = device.PresenceSource
        };
    }

    internal static string[] SensitiveLocations(DeviceTopology? data)
    {
        if (data is null)
            return [];
        return new[] { data.ContainerId?.ToString(), data.ContainerId?.ToString("N"), data.LocationInfo, data.ParentInstanceId }
            .Concat(data.LocationPaths ?? []).OfType<string>().Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
    }

    public static string DisplayName(Device device, bool sensitive)
    {
        // Console output must never interpret control sequences from a supplied report.
        var name = new string(device.Name.Take(256).Select(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? ' ' : c).ToArray()).Trim();
        if (name.Length == 0)
            return "Device";
        if (sensitive)
            return name;
        var data = device.Topology;
        if (name.IndexOfAny(['\\', '/', '#', '@', ':', '{', '}']) >= 0 || Guid.TryParse(name, out _) ||
            new[] { device.InstanceId, SerialFromInstance(device.InstanceId), device.DriverKey }.Concat(SensitiveLocations(data))
                .Any(id => !string.IsNullOrEmpty(id) && name.Contains(id, StringComparison.OrdinalIgnoreCase)))
            return "Device";
        return name;
    }

    internal static string? SerialFromInstance(string instance)
    {
        var parts = instance.Split('\\');
        if (parts.Length != 3)
            return null;
        if (parts[0].Equals("FTDIBUS", StringComparison.OrdinalIgnoreCase))
        {
            var fields = parts[1].Split('+');
            return fields.Length == 3 && fields[2].Length >= 4 ? fields[2] : null;
        }
        return (parts[0].Equals("USB", StringComparison.OrdinalIgnoreCase) ||
            parts[0].Equals("USBSTOR", StringComparison.OrdinalIgnoreCase)) &&
            parts[2].Length >= 4 && !parts[2].Contains('&') ? parts[2] : null;
    }

    internal static bool IsShareableId(string id, string instanceId, string? serial)
    {
        var first = id.IndexOf('\\');
        return !id.Equals(instanceId, StringComparison.OrdinalIgnoreCase) &&
            (first < 0 || !id.AsSpan(first + 1).Contains('\\')) &&
            !(id.StartsWith("FTDIBUS\\", StringComparison.OrdinalIgnoreCase) && id.Count(c => c == '+') >= 2) &&
            !id.Contains("&SERIAL_", StringComparison.OrdinalIgnoreCase) &&
            !id.Contains("&SERIAL=", StringComparison.OrdinalIgnoreCase) &&
            !id.Contains("&SN_", StringComparison.OrdinalIgnoreCase) &&
            (serial is null || !id.Contains(serial, StringComparison.OrdinalIgnoreCase));
    }

    private static string Csv(ComputerInfo computer, Row[] rows, bool includeInstanceId, ReportOptions options, SearchTarget target, Labels labels)
    {
        const string headers = "AppVersion,ScannedAt,TargetOS,TargetArchitecture,Windows,Architecture,ComputerManufacturer,ComputerModel,Name,Description,Manufacturer,Class,ProblemCode,Problem,Hint,HardwareIds,ShortenedIds,CompatibleIds,DatabaseVendor,DatabaseModel,DatabaseSubsystem,VendorId,DeviceId,SubsystemId,DatabaseSource,DatabaseSnapshot,OfficialSources,DriverProvider,DriverVersion,DriverInf,DNStatus,CONFIGRET,Disappeared,Stale,LastAttemptAt,ScanFailure,WindowsDiagnostics,Presence,PresenceSource,ScanCoverage,SnapshotFreshness,LastHardwareChangeAt,Connection,Scope,IsComplete";
        var csv = new StringBuilder(headers + (includeInstanceId ? ",InstanceId" : "") +
            (options.IncludeDriverKey ? ",DriverKey" : "") + "\r\n");
        var failure = options.Snapshot?.FailedAttempt;
        foreach (var row in rows)
            Append(row);
        if (rows.Length == 0 && options.Snapshot?.IsStale == true)
            Append(null);

        void Append(Row? row)
        {
            var match = row?.Identification;
            List<string> cells = [options.AppVersion ?? "", options.ScanTime?.ToString("O") ?? "",
                target.Windows ?? "", target.Architecture ?? "", computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model,
                row?.Name ?? "", row?.Description ?? "", row?.Manufacturer ?? "", row?.Class ?? "",
                row?.ProblemCode?.ToString() ?? "", row?.Problem ?? "", row?.Hint ?? "", string.Join("\n", row?.HardwareIds ?? []),
                string.Join("\n", row?.ShortenedIds.Select(id => id.Value) ?? []), string.Join("\n", row?.CompatibleIds ?? []),
                match?.Vendor ?? "", match?.Model ?? "", match?.Subsystem ?? "", match?.VendorId ?? "", match?.DeviceId ?? "",
                match?.SubsystemId ?? "", match?.Source ?? "", match?.Snapshot ?? "",
                string.Join("\n", row?.OfficialSources.Select(site => $"{labels.Support(site)} {site.Url}") ?? []),
                row?.DriverProvider ?? "", row?.DriverVersion ?? "", row?.DriverInf ?? "", Hex(row?.DnStatus) ?? "",
                Hex(row?.ConfigRet) ?? "", row?.Disappeared?.ToString() ?? "", options.Snapshot?.IsStale == true ? "true" : "false",
                failure?.AttemptedAt.ToString("O") ?? "", failure?.Describe(labels) ?? "", string.Join("\n", row?.DiagnosticDetails ?? []),
                row?.Presence.Describe(labels) ?? "", row?.PresenceSource.ToString() ?? "",
                options.Snapshot?.ScanCoverage.ToString() ?? "", options.Snapshot?.SnapshotFreshness.ToString() ?? "",
                options.Snapshot?.LastHardwareChangeAt?.ToString("O") ?? "", row is null ? "" : Connection(row.Topology, labels), options.Scope.ToString(),
                options.Scope == ReportScope.All && options.Snapshot?.IsComplete == true ? "true" : "false"];
            if (includeInstanceId)
                cells.Add(row?.InstanceId ?? "");
            if (options.IncludeDriverKey)
                cells.Add(row?.DriverKey ?? "");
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
        SearchTarget target, DeviceCounts summary)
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
                report.AppendLine($"{labels.Support(site)}: {site.Url}");
            foreach (var diagnostic in DriverData(row, labels))
                report.AppendLine(diagnostic);
            if (row.InstanceId is not null)
                report.Append("Device Instance ID  ").AppendLine(row.InstanceId);
        }

        return report.AppendLine().AppendLine("Lanakod · https://lanakod.com").ToString();
    }

    private static string Html(ComputerInfo computer, Row[] rows, Labels labels, ReportOptions options, SearchTarget target,
        DeviceCounts summary)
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
                .meta,pre,code,a{white-space:pre-wrap;overflow-wrap:anywhere}pre{padding:.75rem;border:1px solid var(--line);font-size:.875rem}
                details>summary{cursor:pointer;margin:.5rem 0}li{margin:.25rem 0}footer{margin:1rem 0}
                </style><header><h1>DriverScout
                """).Append(' ').Append(E(options.AppVersion)).Append("</h1><p class=\"meta\">").Append(E(Metadata(computer, labels, options, target)))
            .Append("</p><strong>").Append(E(SummaryLine(summary, labels))).Append("</strong><p>")
            .Append(E(labels.Advice)).Append("</p></header>");
        if (rows.Length == 0)
            html.Append("<p>").Append(E(labels.T("В выбранной области нет устройств.", "No devices in the selected scope."))).Append("</p>");
        foreach (var row in rows)
        {
            var state = row.Presence == Presence.NotPresent ? "absent" : row.State == DeviceState.Problem ? "problem-state" : row.State.ToString().ToLowerInvariant();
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
                    AppendLink(labels.Support(site), site.Url);
                html.Append("</ul>");
            }
            AppendIds(labels.T("Сведения о драйвере", "Driver diagnostics"), DriverData(row, labels));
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

    private static string? Hex(uint? value) => value is { } number ? $"0x{number:X8}" : null;

    private static IEnumerable<string> DriverData(Row row, Labels labels)
    {
        (string Name, string? Value)[] fields =
        [
            (labels.T("Поставщик драйвера", "Driver provider"), row.DriverProvider),
            (labels.T("Версия драйвера", "Driver version"), row.DriverVersion),
            ("INF", row.DriverInf),
            (labels.T("Ключ драйвера", "Driver key"), row.DriverKey),
            ("DN Status", Hex(row.DnStatus)),
            ("CONFIGRET", Hex(row.ConfigRet))
        ];
        return fields.Where(field => !string.IsNullOrEmpty(field.Value)).Select(field => $"{field.Name} · {field.Value}")
            .Append($"{labels.T("Присутствие", "Presence")} · {row.Presence.Describe(labels)} ({row.PresenceSource})")
            .Append(Connection(row.Topology, labels))
            .Concat(row.DiagnosticDetails ?? []);
    }

    private static string IdentityLine(HardwareIdentity match) => string.Join(" · ", new[]
    {
        match.Vendor, match.Model, match.Subsystem, match.Source, match.Snapshot, $"Vendor ID {match.VendorId}",
        match.DeviceId is { } device ? $"Device ID {device}" : null,
        match.SubsystemId is { } subsystem ? $"SUBSYS {subsystem}" : null
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    private static string SummaryLine(DeviceCounts summary, Labels labels) =>
        labels.T($"В отчёте: {summary.Total} · Без драйвера: {summary.MissingDriver} · Другие проблемы: {summary.OtherProblems} · Отключены: {summary.Disabled} · Статус недоступен: {summary.StatusUnavailable}",
            $"Included devices: {summary.Total} · Missing driver: {summary.MissingDriver} · Other problems: {summary.OtherProblems} · Disabled: {summary.Disabled} · Status unavailable: {summary.StatusUnavailable}");

    internal static string Connection(DeviceTopology? topology, Labels labels)
    {
        if (topology is null)
            return labels.T("Нет данных о подключении", "Connection not recorded");
        var link = topology.ParentNodeId is { } parent ? labels.T($"родитель #{parent}", $"parent #{parent}") :
            topology.ParentOutside ? labels.T("родитель вне отчёта", "parent outside report") :
            labels.T("родитель не определён", "parent unresolved");
        return $"#{topology.NodeId} · {link}";
    }

    internal static string ScopeLine(DiagnosticSnapshot snapshot, Labels labels)
    {
        var scope = snapshot.Scope == ReportScope.All && snapshot.IsComplete
            ? labels.T("Полный снимок", "Complete snapshot") : labels.T("Частичный снимок", "Partial snapshot");
        var coverage = snapshot.ScanCoverage switch
        {
            ScanCoverage.AllRegistered => labels.T("Все зарегистрированные", "All registered"),
            ScanCoverage.PresentOnly => labels.T("Только присутствующие", "Present only"),
            _ => labels.T("Охват неизвестен", "Coverage unknown")
        };
        var freshness = snapshot.IsStale ? labels.T("Данные устарели", "Stale") :
            snapshot.SnapshotFreshness == SnapshotFreshness.Current ? labels.T("Актуально при записи", "Current at capture") :
            snapshot.SnapshotFreshness == SnapshotFreshness.Scanning ? labels.T("Сканирование", "Scanning") :
            labels.T("Актуальность неизвестна", "Freshness unknown");
        return $"{scope} · {coverage} · {freshness}";
    }

    private static string Metadata(ComputerInfo computer, Labels labels, ReportOptions options, SearchTarget target) =>
        string.Join(" · ", new[] { computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model,
            options.Snapshot?.Imported == true ? labels.T("Импортированный снимок", "Imported snapshot") : "",
            options.ScanTime is { } time ? $"{labels.T("Сканирование", "Scanned")} {time:O}" : "",
            options.Snapshot is { } scan ? ScopeLine(scan with { Scope = options.Scope }, labels) : null,
            options.Snapshot?.LastHardwareChangeAt is { } signal ? $"{labels.T("Изменение PnP", "PnP change")} {signal:O}" : null,
            options.Snapshot?.FailedAttempt?.DescribeStale(options.ScanTime, labels),
            $"{labels.T("Целевая ОС и архитектура", "Target OS and architecture")}: " +
                (target.Display.Length > 0 ? target.Display : labels.T("не указаны", "unspecified"))
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
}
