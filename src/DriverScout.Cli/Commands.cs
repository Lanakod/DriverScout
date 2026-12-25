using System.ComponentModel;
using System.Text;
using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Cli;

public sealed class Commands(TextWriter output, TextWriter errors, Func<CancellationToken, Device[]> scan,
    Func<ComputerInfo> computer, string version,
    Func<string, string?, bool, CancellationToken, Task<LogAnalysis>>? readLog = null,
    Func<CancellationToken, Device[]>? scanRegistered = null)
{
    private static readonly Labels English = new("en");

    private const string Help = """
        DriverScout CLI
        --help | --version | --licenses
        scan [--missing | --problems | --all] [--include-non-present] [--format txt|csv|json|html] [--output FILE|-]
             [--include-instance-ids] [--include-driver-key] [--fail-on-missing]
        topology [--input REPORT.json] [--device NAME|#N] [--depth 0..128] [--include-non-present]
                 [--include-instance-ids] [--format txt|json] [--output FILE|-]
        search --id ID [--format txt|json]
        decode --id ID [--format txt|json]
        diagnostics --instance-id ID [--input REPORT.json] [--setupapi-log | --log-file PATH]
                    [--include-log-excerpt] [--format txt|json] [--output FILE|-]
        inspect --input REPORT.json [--details] [--format txt|json]
        compare --before OLD.json --after NEW.json [--format txt|json]
        scan/search: [--os auto|win7|win8|win81|win10|win11|server|none]
                     [--arch auto|x86|x64|arm64|none]
                     [--provider google|yandex|duckduckgo|bing|catalog|driver-ru]
        Exit codes: 0 success, 1 execution, 2 arguments, 3 reading, 4 writing,
                    5 scanning, 6 missing drivers with --fail-on-missing, 130 cancelled.
        """;

    public async Task<int> RunAsync(string[] args, CancellationToken cancellation = default)
    {
        try
        {
            var command = args.Length == 0 ? "--help" : args[0];
            if (args.Length == 1 && command == "--version")
                return await Write(version + Environment.NewLine, null, 0, cancellation);
            if (command == "--help" && args.Length <= 1)
                return await Write(Help + Environment.NewLine, null, 0, cancellation);

            var options = Parse(command, args.Skip(1).ToArray());
            return command switch
            {
                "scan" => await Scan(options, cancellation),
                "topology" => await Topology(options, cancellation),
                "search" => await Search(options, cancellation),
                "decode" => await Decode(options, cancellation),
                "diagnostics" => await Diagnostics(options, cancellation),
                "inspect" => await Inspect(options, cancellation),
                "compare" => await Compare(options, cancellation),
                _ => throw new ArgumentException("Unknown command. Use --help.")
            };
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return await Error(130, "Cancelled.");
        }
        catch (ArgumentException ex)
        {
            return await Error(2, ex.Message);
        }
        catch (ReportImportException ex)
        {
            return await Error(3, ex.Describe(English));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return await Error(3, "Could not read the report: " + ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return await Error(1, ex.Message);
        }
    }

    private async Task<int> Topology(Dictionary<string, string?> options, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var limit = TopologyIndex.MaxDepth;
        if (options.TryGetValue("--depth", out var value) &&
            (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out limit) || limit > TopologyIndex.MaxDepth))
            throw new ArgumentException($"Depth must be 0..{TopologyIndex.MaxDepth}.");

        var registered = options.ContainsKey("--include-non-present");
        DiagnosticSnapshot snapshot;
        if (options.TryGetValue("--input", out var path))
        {
            if (registered)
                throw new ArgumentException("--include-non-present is for local enumeration. Reports retain their own coverage.");
            snapshot = await ReportImport.ReadAsync(path!, token);
        }
        else
        {
            var start = DateTimeOffset.UtcNow;
            try
            {
                var reader = registered ? scanRegistered ?? throw new IOException("Registered device scan unavailable.") : scan;
                snapshot = new(computer(), reader(token), ReportScope.All, true, true, start, version)
                {
                    ScanCoverage = registered ? ScanCoverage.AllRegistered : ScanCoverage.PresentOnly
                };
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                return await Error(5, "Scan failed: " + ex.Message);
            }
        }

        var result = TopologyOutput.Render(snapshot, options.GetValueOrDefault("--device"), limit,
            options.ContainsKey("--include-instance-ids"), Format(options), token);
        return await Write(result, options.GetValueOrDefault("--output"), 0, token);
    }

    private async Task<int> Scan(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var scope = options.ContainsKey("--missing") ? ReportScope.MissingDriver :
            options.ContainsKey("--problems") ? ReportScope.AllProblems :
            options.ContainsKey("--all") ? ReportScope.All : ReportScope.Actionable;
        var format = Format(options);
        var providers = Providers(options);
        var host = computer();
        var target = Target(options, host);
        var scannedAt = DateTimeOffset.UtcNow;
        Device[] devices;
        try
        {
            devices = options.ContainsKey("--include-non-present")
                ? (scanRegistered ?? throw new IOException("Registered device scan unavailable."))(cancellation)
                : scan(cancellation);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return await Error(5, "Scan failed: " + ex.Message);
        }

        devices = HardwareCatalog.Enrich(devices, cancellation);

        var snapshot = new DiagnosticSnapshot(host, devices, ReportScope.All, true, true, scannedAt, version)
        {
            ScanCoverage = options.ContainsKey("--include-non-present") ? ScanCoverage.AllRegistered : ScanCoverage.PresentOnly
        };
        var text = Reports.Render(format, host, devices, providers, English, options.ContainsKey("--include-instance-ids"),
            new(scope, version, scannedAt, target, Snapshot: snapshot, IncludeDriverKey: options.ContainsKey("--include-driver-key")));
        var exit = options.ContainsKey("--fail-on-missing") && devices.Any(d => d.Matches(DeviceFilter.MissingDriver)) ? 6 : 0;
        return await Write(text, options.GetValueOrDefault("--output"), exit, cancellation);
    }

    private async Task<int> Search(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var id = Required(options, "--id");
        if (id.Length > ReportImport.MaxStringLength || id.Any(char.IsControl))
            throw new ArgumentException("Invalid hardware ID.");
        var query = new SearchId(id, IdKind.Full);
        var target = Target(options, new("", "", "", ""));
        var links = Providers(options).Select(provider => new { provider = provider.Key, url = provider.BuildSearch(query, target)?.AbsoluteUri })
            .Where(item => item.url is not null).ToArray();
        if (links.Length == 0)
            return await Error(1, "The selected provider could not produce a search URL.");
        var result = Format(options) == ReportFormat.Json ? JsonSerializer.Serialize(links) :
            string.Join(Environment.NewLine, links.Select(link => link.url));
        return await Write(result + Environment.NewLine, null, 0, cancellation);
    }

    private async Task<int> Decode(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var id = Required(options, "--id");
        if (id.Length > ReportImport.MaxStringLength)
            throw new ArgumentException("ID input is too long.");
        var ids = id.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (ids.Length is 0 or > ReportImport.MaxIdsPerList)
            throw new ArgumentException("Invalid ID count.");
        var matches = ids.Select(value => OfflineDecoder.Decode(value)).ToArray();
        var result = Format(options) == ReportFormat.Json ?
            JsonSerializer.Serialize(matches, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
            }) : string.Join(Environment.NewLine + Environment.NewLine, matches.Select(hit => hit.Describe(English)));
        return await Write(result + Environment.NewLine, null, 0, cancellation);
    }

    private async Task<int> Diagnostics(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var id = Required(options, "--instance-id");
        if (!InstallationLog.IsInstance(id))
            throw new ArgumentException("Invalid Device Instance ID.");
        var local = options.ContainsKey("--setupapi-log");
        var supplied = options.GetValueOrDefault("--log-file");
        var input = options.GetValueOrDefault("--input");
        if ((local && (input is not null || supplied is not null)) ||
            (options.ContainsKey("--include-log-excerpt") && !local && supplied is null))
            throw new ArgumentException("Use one explicit log source. Local logs cannot be associated with an imported report.");
        var format = Format(options);
        DiagnosticSnapshot snapshot;
        if (input is not null)
            snapshot = await ReportImport.ReadAsync(input, cancellation);
        else
        {
            var now = DateTimeOffset.UtcNow;
            try { snapshot = new(computer(), scan(cancellation), ReportScope.All, true, true, now, version); }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                return await Error(5, "Scan failed: " + ex.Message);
            }
        }
        var matches = snapshot.Devices.Where(d => id.Equals(d.InstanceId, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length != 1)
            return await Error(1, "An exact, unique device instance was not found.");
        var device = matches[0];
        if (!snapshot.Imported)
            device = HardwareCatalog.Enrich([device], cancellation)[0];
        if (local || supplied is not null)
        {
            var read = readLog ?? DriverScout.Windows.SetupLogReader.ReadAsync;
            var analysis = await read(device.InstanceId, supplied, snapshot.Imported, cancellation);
            if (analysis.Summary.State == LogReadState.Unavailable)
                return await Error(3, "The installation log is unavailable.");
            device = device with { Installation = analysis.Summary };
        }
        var text = Reports.Render(format, snapshot.Computer, snapshot.Devices, [], English,
            options: new(ReportScope.CurrentFilter, version, CurrentDevices: [device], Snapshot: snapshot,
                IncludeLogExcerpt: options.ContainsKey("--include-log-excerpt")));
        return await Write(text, options.GetValueOrDefault("--output"), 0, cancellation);
    }

    private async Task<int> Inspect(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var snapshot = await ReportImport.ReadAsync(Required(options, "--input"), cancellation);
        var format = Format(options, ReportFormat.Json);
        if (options.ContainsKey("--details"))
        {
            var details = Reports.Render(format, snapshot.Computer, snapshot.Devices, [], English,
                options: new(ReportScope.All, version, Snapshot: snapshot));
            return await Write(details, null, 0, cancellation);
        }
        var counts = PresenceCounts.From(snapshot.Devices);
        var text = format == ReportFormat.Text
            ? $"{snapshot.Computer.Windows} {snapshot.Computer.Architecture} | {snapshot.Scope} | {snapshot.Devices.Count} records" +
                $" | {snapshot.ScanCoverage} | {snapshot.SnapshotFreshness} | Present {counts.Present}, Not present {counts.NotPresent}, Unknown {counts.Unknown}" +
                (snapshot.FailedAttempt is { } failure ? Environment.NewLine + failure.DescribeStale(snapshot.ScannedAt, English) : "")
            : JsonSerializer.Serialize(new
            {
                schemaVersion = snapshot.SchemaVersion,
                appVersion = snapshot.AppVersion,
                scannedAt = snapshot.ScannedAt,
                computer = snapshot.Computer,
                scope = JsonNamingPolicy.CamelCase.ConvertName(snapshot.Scope.ToString()),
                isComplete = snapshot.IsComplete,
                snapshot.ScanCoverage,
                snapshot.SnapshotFreshness,
                snapshot.LastHardwareChangeAt,
                presence = counts,
                isStale = snapshot.IsStale,
                failedAttempt = snapshot.FailedAttempt,
                windowsDiagnostics = snapshot.Devices.Count(d => d.Diagnostics is not null),
                installationHistories = snapshot.Devices.Count(d => d.Installation is not null),
                deviceCount = snapshot.Devices.Count,
                missingDriver = snapshot.Devices.Count(d => d.Matches(DeviceFilter.MissingDriver)),
                statusUnavailable = snapshot.Devices.Count(d => d.Matches(DeviceFilter.Unknown))
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
            });
        return await Write(text + Environment.NewLine, null, 0, cancellation);
    }

    private async Task<int> Compare(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var beforePath = Required(options, "--before");
        var afterPath = Required(options, "--after");
        var before = await ReportImport.ReadAsync(beforePath, cancellation);
        var after = await ReportImport.ReadAsync(afterPath, cancellation);
        var diff = SnapshotComparison.Compare(before, after, cancellation);
        var text = Format(options, ReportFormat.Json) == ReportFormat.Text ? diff.ToText(English) : diff.ToJson() + Environment.NewLine;
        return await Write(text, null, 0, cancellation);
    }

    private async Task<int> Write(string text, string? path, int exit, CancellationToken cancellation)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (path is null or "-")
                await output.WriteAsync(text.AsMemory(), cancellation);
            else
                await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), cancellation);
            return exit;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return await Error(4, "Could not write result: " + ex.Message);
        }
    }

    private async Task<int> Error(int code, string message)
    {
        await errors.WriteLineAsync(message);
        return code;
    }

    private static Dictionary<string, string?> Parse(string command, string[] arguments)
    {
        string[] flags = command == "scan" ? ["--missing", "--problems", "--all", "--include-non-present", "--include-instance-ids", "--include-driver-key", "--fail-on-missing"] :
            command == "topology" ? ["--include-non-present", "--include-instance-ids"] :
            command == "diagnostics" ? ["--setupapi-log", "--include-log-excerpt"] :
            command == "inspect" ? ["--details"] : [];
        string[] values = command switch
        {
            "scan" => ["--format", "--output", "--os", "--arch", "--provider"],
            "topology" => ["--input", "--device", "--depth", "--format", "--output"],
            "search" => ["--id", "--format", "--os", "--arch", "--provider"],
            "decode" => ["--id", "--format"],
            "diagnostics" => ["--instance-id", "--input", "--log-file", "--format", "--output"],
            "inspect" => ["--input", "--format"],
            "compare" => ["--before", "--after", "--format"],
            _ => throw new ArgumentException("Unknown command. Use --help.")
        };
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < arguments.Length; i++)
        {
            var flag = arguments[i];
            string? value = null;
            if (values.Contains(flag))
            {
                if (++i >= arguments.Length || arguments[i].StartsWith("--", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(arguments[i]))
                    throw new ArgumentException("Missing value for " + flag);
                value = arguments[i];
            }
            else if (!flags.Contains(flag))
                throw new ArgumentException("Unknown option: " + flag);
            if (!options.TryAdd(flag, value))
                throw new ArgumentException("Repeated option: " + flag);
        }
        if (new[] { "--missing", "--problems", "--all" }.Count(options.ContainsKey) > 1)
            throw new ArgumentException("Choose only one scan scope.");
        if (command != "scan" && Format(options) is ReportFormat.Csv or ReportFormat.Html)
            throw new ArgumentException("This command accepts txt or json.");
        return options;
    }

    private static string Required(Dictionary<string, string?> options, string key) =>
        options.GetValueOrDefault(key) ?? throw new ArgumentException("Missing required option: " + key);

    private static ReportFormat Format(Dictionary<string, string?> options, ReportFormat fallback = ReportFormat.Text) =>
        options.GetValueOrDefault("--format") switch
        {
            null => fallback,
            "txt" => ReportFormat.Text,
            "csv" => ReportFormat.Csv,
            "json" => ReportFormat.Json,
            "html" => ReportFormat.Html,
            _ => throw new ArgumentException("Invalid format.")
        };

    private static SearchTarget Target(Dictionary<string, string?> options, ComputerInfo host)
    {
        var windows = options.GetValueOrDefault("--os") switch
        {
            null or "auto" => TargetOs.Automatic,
            "win7" => TargetOs.Windows7,
            "win8" => TargetOs.Windows8,
            "win81" => TargetOs.Windows81,
            "win10" => TargetOs.Windows10,
            "win11" => TargetOs.Windows11,
            "server" => TargetOs.WindowsServer,
            "none" => TargetOs.None,
            _ => throw new ArgumentException("Invalid target OS.")
        };
        var architecture = options.GetValueOrDefault("--arch") switch
        {
            null or "auto" => TargetArchitecture.Automatic,
            "x86" => TargetArchitecture.X86,
            "x64" => TargetArchitecture.X64,
            "arm64" => TargetArchitecture.Arm64,
            "none" => TargetArchitecture.None,
            _ => throw new ArgumentException("Invalid target architecture.")
        };
        return SearchTarget.Resolve(host, windows, architecture);
    }

    private static IReadOnlyList<SearchProvider> Providers(Dictionary<string, string?> options)
    {
        var key = options.GetValueOrDefault("--provider");
        return key is null ? SearchProvider.BuiltIn :
            [SearchProvider.BuiltIn.FirstOrDefault(provider => provider.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("Unknown provider.")];
    }
}
