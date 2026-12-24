using System.ComponentModel;
using System.Text;
using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Cli;

public sealed class Commands(TextWriter output, TextWriter errors, Func<CancellationToken, Device[]> scan,
    Func<ComputerInfo> computer, string version)
{
    private static readonly Labels English = new("en");

    private const string Help = """
        DriverScout CLI
        --help | --version | --licenses
        scan [--missing | --problems | --all] [--format txt|csv|json|html] [--output FILE|-]
             [--include-instance-ids] [--include-driver-key] [--fail-on-missing]
        search --id ID [--format txt|json]
        inspect --input REPORT.json [--format txt|json]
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
                "search" => await Search(options, cancellation),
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
            devices = scan(cancellation);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return await Error(5, "Scan failed: " + ex.Message);
        }

        devices = HardwareCatalog.Enrich(devices, cancellation);

        var snapshot = new DiagnosticSnapshot(host, devices, ReportScope.All, true, true, scannedAt, version);
        var text = Reports.Render(format, host, devices, providers, English, options.ContainsKey("--include-instance-ids"),
            new(scope, version, scannedAt, target, Snapshot: snapshot, IncludeDriverKey: options.ContainsKey("--include-driver-key")));
        var exit = options.ContainsKey("--fail-on-missing") && devices.Any(d => d.Status.State == DeviceState.MissingDriver) ? 6 : 0;
        return await Write(text, options.GetValueOrDefault("--output"), exit, cancellation);
    }

    private async Task<int> Search(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var id = Required(options, "--id");
        if (id.Length > ReportImport.MaxStringLength || id.Any(char.IsControl))
            throw new ArgumentException("Invalid hardware ID.");
        var query = new SearchId(id, IdKind.Full);
        var target = Target(options, computer());
        var links = Providers(options).Select(provider => new { provider = provider.Key, url = provider.BuildSearch(query, target)?.AbsoluteUri })
            .Where(item => item.url is not null).ToArray();
        if (links.Length == 0)
            return await Error(1, "The selected provider could not produce a search URL.");
        var result = Format(options) == ReportFormat.Json ? JsonSerializer.Serialize(links) :
            string.Join(Environment.NewLine, links.Select(link => link.url));
        return await Write(result + Environment.NewLine, null, 0, cancellation);
    }

    private async Task<int> Inspect(Dictionary<string, string?> options, CancellationToken cancellation)
    {
        var snapshot = await ReportImport.ReadAsync(Required(options, "--input"), cancellation);
        var text = Format(options, ReportFormat.Json) == ReportFormat.Text
            ? $"{snapshot.Computer.Windows} {snapshot.Computer.Architecture} | {snapshot.Scope} | {snapshot.Devices.Count} records" +
                (snapshot.FailedAttempt is { } failure ? Environment.NewLine + failure.DescribeStale(snapshot.ScannedAt, English) : "")
            : JsonSerializer.Serialize(new
            {
                schemaVersion = snapshot.SchemaVersion,
                appVersion = snapshot.AppVersion,
                scannedAt = snapshot.ScannedAt,
                computer = snapshot.Computer,
                scope = JsonNamingPolicy.CamelCase.ConvertName(snapshot.Scope.ToString()),
                isComplete = snapshot.IsComplete,
                isStale = snapshot.IsStale,
                failedAttempt = snapshot.FailedAttempt,
                deviceCount = snapshot.Devices.Count,
                missingDriver = snapshot.Devices.Count(d => d.Status.State == DeviceState.MissingDriver),
                statusUnavailable = snapshot.Devices.Count(d => d.Status.State == DeviceState.Unknown)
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
        string[] flags = command == "scan" ? ["--missing", "--problems", "--all", "--include-instance-ids", "--include-driver-key", "--fail-on-missing"] : [];
        string[] values = command switch
        {
            "scan" => ["--format", "--output", "--os", "--arch", "--provider"],
            "search" => ["--id", "--format", "--os", "--arch", "--provider"],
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
