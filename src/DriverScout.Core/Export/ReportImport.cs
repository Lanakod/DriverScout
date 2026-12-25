using System.Text.Json;

namespace DriverScout.Core;

public enum ImportFailure { Size, Limit, Format, Version }

public sealed class ReportImportException(ImportFailure failure) : Exception(failure.ToString())
{
    public ImportFailure Failure { get; } = failure;

    public string Describe(Labels labels) => Failure switch
    {
        ImportFailure.Size => labels.T("Размер отчёта превышает 16 МиБ.", "The report exceeds 16 MiB."),
        ImportFailure.Limit => labels.T("Отчёт превышает допустимую длину или число записей.",
            "The report exceeds a length or record limit."),
        ImportFailure.Version => labels.T("Версия схемы отчёта не поддерживается.", "Unsupported report schema version."),
        _ => labels.T("JSON повреждён или содержит поля недопустимого типа.",
            "The JSON is malformed or contains invalid fields.")
    };
}

public static class ReportImport
{
    public const int MaxBytes = 16 * 1024 * 1024;
    public const int MaxDevices = 10_000;
    public const int MaxIdsPerList = 128;
    public const int MaxStringLength = 4096;
    private const int MaxDepth = 16;
    private const int MaxTokens = 1_000_000;

    private sealed record DeviceRow(string Name, string Description, string Manufacturer, string Class, string InstanceId,
        string[] HardwareIds, string[] CompatibleIds, DeviceStatus Status, string? DriverKey, string? DriverProvider,
        string? DriverVersion, string? DriverInf, PropertyIssue[]? PropertyIssues, WindowsDiagnostics? Diagnostics, InstallHistory? Installation)
    {
        internal Device ToDevice() =>
            new(Name, Description, Manufacturer, Class, InstanceId, HardwareIds, CompatibleIds,
                Status, DriverKey, DriverProvider, DriverVersion, DriverInf)
            {
                Identification = HardwareCatalog.Default.Identify(HardwareIds),
                PropertyIssues = PropertyIssues,
                Diagnostics = Diagnostics,
                Installation = Installation
            };
    }

    public static async Task<DiagnosticSnapshot> ReadAsync(string path, CancellationToken cancellation = default)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (file.Length > MaxBytes)
            throw new ReportImportException(ImportFailure.Size);
        var bytes = new byte[checked((int)file.Length)];
        await file.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
        if (file.ReadByte() != -1)
            throw new ReportImportException(ImportFailure.Size);
        return Parse(bytes, cancellation);
    }

    public static DiagnosticSnapshot Parse(ReadOnlyMemory<byte> utf8, CancellationToken cancellation = default)
    {
        if (utf8.Length > MaxBytes)
            throw new ReportImportException(ImportFailure.Size);
        if (utf8.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            utf8 = utf8[3..];
        try
        {
            ValidateTokenCount(utf8.Span, cancellation);
            using var json = JsonDocument.Parse(utf8, new JsonDocumentOptions
            {
                MaxDepth = MaxDepth,
                AllowDuplicateProperties = false
            });
            return ReadReport(json.RootElement, cancellation);
        }
        catch (JsonException)
        {
            throw new ReportImportException(ImportFailure.Format);
        }
        catch (InvalidOperationException)
        {
            throw new ReportImportException(ImportFailure.Format);
        }
    }

    private static void ValidateTokenCount(ReadOnlySpan<byte> utf8, CancellationToken cancellation)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = MaxDepth });
        var count = 0;
        while (reader.Read())
        {
            if (++count > MaxTokens)
                throw new ReportImportException(ImportFailure.Limit);
            if ((count & 4095) == 0)
                cancellation.ThrowIfCancellationRequested();
        }
    }

    private static DiagnosticSnapshot ReadReport(JsonElement root, CancellationToken cancellation)
    {
        var version = 1;
        if (root.TryGetProperty("schemaVersion", out var schema))
        {
            if (!schema.TryGetInt32(out version))
                throw Invalid();
            if (version is not (2 or 3))
                throw new ReportImportException(ImportFailure.Version);
        }

        var source = ReadText(root, "source");
        var completed = version == 3 ? Boolean(root, "scanCompleted") : null;
        var declaredComplete = version == 3 ? Boolean(root, "isComplete") : null;
        if (version == 3 && source is not ("local" or "imported"))
            throw Invalid();

        var info = Required(root, "computer", JsonValueKind.Object);
        var computer = new ComputerInfo(ReadText(info, "windows"), ReadText(info, "architecture"),
            ReadText(info, "manufacturer"), ReadText(info, "model"));
        var scope = version == 1 ? ReportScope.AllProblems : ReadEnum<ReportScope>(root, "scope") ?? throw Invalid();
        var originalScope = version == 3 ? ReadEnum<ReportScope>(root, "originalScope") : null;
        var dateText = ReadText(root, "scannedAt");
        DateTimeOffset? date = null;
        if (dateText.Length > 0)
        {
            if (!root.GetProperty("scannedAt").TryGetDateTimeOffset(out var value))
                throw Invalid();
            date = value;
        }

        if (version == 3 && source == "imported" && originalScope is null)
            throw Invalid();

        var rows = Required(root, "devices", JsonValueKind.Array);
        if (rows.GetArrayLength() > MaxDevices)
            throw new ReportImportException(ImportFailure.Limit);
        var devices = new Device[rows.GetArrayLength()];
        var index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            cancellation.ThrowIfCancellationRequested();
            var device = ReadDevice(row, version).ToDevice();
            if (version == 3)
                device = device with
                {
                    Presence = ReadEnum<Presence>(row, "presence") ?? Presence.Unknown,
                    PresenceSource = ReadEnum<PresenceSource>(row, "presenceSource") ?? PresenceSource.Unknown
                };
            devices[index++] = version == 3 && row.TryGetProperty("topology", out var topology) &&
                topology.ValueKind != JsonValueKind.Null ? device with { Topology = ReadTopology(topology) } : device;
        }

        var complete = scope == ReportScope.All &&
            (version == 2 || (declaredComplete == true && completed == true && originalScope is null or ReportScope.All));
        var failure = version == 3 ? ReadFailure(root) : null;
        DateTimeOffset? hardwareChange = null;
        if (version == 3 && OptionalText(root, "lastHardwareChangeAt") != null)
            hardwareChange = root.GetProperty("lastHardwareChangeAt").TryGetDateTimeOffset(out var observed) ? observed : throw Invalid();
        return new(computer, devices, scope, complete, completed, date, OptionalText(root, "appVersion"),
            Imported: true, originalScope, version == 3 ? OptionalText(root, "originalAppVersion") : null, version, failure)
        {
            ScanCoverage = version == 3 ? ReadEnum<ScanCoverage>(root, "scanCoverage") ?? ScanCoverage.Unknown : ScanCoverage.Unknown,
            SnapshotFreshness = failure != null ? SnapshotFreshness.ScanFailed :
                version == 3 ? ReadEnum<SnapshotFreshness>(root, "snapshotFreshness") ?? SnapshotFreshness.Unknown : SnapshotFreshness.Unknown,
            LastHardwareChangeAt = hardwareChange
        };
    }

    private static FailedScan? ReadFailure(JsonElement root)
    {
        if (!root.TryGetProperty("failedAttempt", out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        var timestamp = Required(value, "attemptedAt", JsonValueKind.String);
        if (!timestamp.TryGetDateTimeOffset(out var attemptedAt))
            throw Invalid();
        var reason = ReadEnum<ScanFailureReason>(value, "reason") ?? throw Invalid();
        return new(attemptedAt, reason, Int32(value, "errorCode"));
    }

    private static DeviceTopology ReadTopology(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw Invalid();

        Guid? Identifier(string key) => OptionalText(data, key) is { } value
            ? Guid.TryParseExact(value, "D", out var id) ? id : throw Invalid()
            : null;

        uint? Link(string key)
        {
            var id = UInt32(data, key);
            return id is 0 or > MaxDevices ? throw Invalid() : id;
        }

        var paths = data.TryGetProperty("locationPaths", out var list) && list.ValueKind != JsonValueKind.Null
            ? ReadIds(data, "locationPaths") : null;
        var parent = Link("parentNodeId");
        var outside = Boolean(data, "parentOutside") == true;
        if (outside && parent.HasValue)
            throw Invalid();
        return new(OptionalText(data, "parentInstanceId"), paths, OptionalText(data, "locationInfo"),
            Identifier("containerId"), OptionalText(data, "enumeratorName"), Identifier("busTypeGuid"),
            UInt32(data, "busNumber"), UInt32(data, "address"), UInt32(data, "removalPolicy"),
            TopologyOrigin.Report, Link("nodeId"), parent, outside);
    }

    private static DeviceRow ReadDevice(JsonElement row, int version)
    {
        Required(row, "name", JsonValueKind.String);
        var problemCode = UInt32(row, "problemCode");
        var result = version == 3 ? UInt32(row, "configRet") : null;
        var flags = version == 3 ? UInt32(row, "dnStatus") : null;
        var disappeared = version == 3 ? Boolean(row, "disappeared") : null;

        var implied = problemCode switch
        {
            28 => DeviceState.MissingDriver,
            22 => DeviceState.Disabled,
            not null => DeviceState.Problem,
            _ => DeviceState.Unknown
        };
        var state = ReadEnum<DeviceState>(row, "state") ?? implied;
        if ((problemCode.HasValue && state != implied) ||
            ((disappeared == true || result is > 0) && state != DeviceState.Unknown))
            throw Invalid();

        return new(ReadText(row, "name"), ReadText(row, "description"), ReadText(row, "manufacturer"),
            ReadText(row, "class"), ReadText(row, "instanceId"), ReadIds(row, "hardwareIds", required: true),
            ReadIds(row, "compatibleIds"), DeviceStatus.FromReport(state, problemCode, result, flags, disappeared),
            version == 3 ? NullableText(row, "driverKey") : null,
            version == 3 ? NullableText(row, "driverProvider") : null,
            version == 3 ? NullableText(row, "driverVersion") : null,
            version == 3 ? NullableText(row, "driverInf") : null,
            version == 3 ? ReadIssues(row) : null, version == 3 ? ReadDiagnostics(row) : null,
            version == 3 ? ReadInstallation(row) : null);
    }

    private static WindowsDiagnostics? ReadDiagnostics(JsonElement row)
    {
        if (!row.TryGetProperty("diagnostics", out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        DateTimeOffset? date = null;
        if (value.TryGetProperty("driverDate", out var text) && text.ValueKind != JsonValueKind.Null)
            date = text.TryGetDateTimeOffset(out var parsed) ? parsed : throw Invalid();
        return new(UInt32(value, "problemStatus"), NullableText(value, "matchingDeviceId"), UInt32(value, "driverRank"),
            date, NullableText(value, "driverDescription"), NullableText(value, "driverInfSection"),
            NullableText(value, "busReportedDeviceDescription"), NullableText(value, "deviceService"), NullableText(value, "statusMessage"));
    }

    private static InstallHistory? ReadInstallation(JsonElement row)
    {
        if (!row.TryGetProperty("installation", out var entry) || entry.ValueKind == JsonValueKind.Null)
            return null;
        var origin = ReadEnum<LogOrigin>(entry, "origin") ?? throw Invalid();
        var state = ReadEnum<LogReadState>(entry, "state") ?? throw Invalid();
        if (!Required(entry, "checkedAt", JsonValueKind.String).TryGetDateTimeOffset(out var date))
            throw Invalid();
        var last = Attempt("last");
        var completed = Attempt("lastCompleted");
        if ((state == LogReadState.Found) != (last is not null) || completed?.Outcome == InstallOutcome.Incomplete ||
            (last is null && completed is not null))
            throw Invalid();
        string[]? safe = null;
        if (entry.TryGetProperty("sanitizedExcerpt", out var excerpt) && excerpt.ValueKind != JsonValueKind.Null)
        {
            safe = ReadIds(entry, "sanitizedExcerpt");
            if (safe.Length > InstallationLog.MaxLines || safe.Any(line => !InstallationLog.IsSanitized(line)))
                throw Invalid();
        }

        return new(origin, date, state, Boolean(entry, "limited") ?? throw Invalid(), last, completed)
        {
            SanitizedExcerpt = safe,
            ManualInstance = Boolean(entry, "manualInstance")
        };

        InstallAttempt? Attempt(string key)
        {
            if (!entry.TryGetProperty(key, out var item) || item.ValueKind == JsonValueKind.Null)
                return null;
            var files = ReadIds(item, "infFiles", required: true);
            var codes = Required(item, "codes", JsonValueKind.Array);
            if (files.Length > InstallationLog.MaxLines || codes.GetArrayLength() > InstallationLog.MaxLines ||
                files.Any(file => !System.Text.RegularExpressions.Regex.IsMatch(file, @"\A[A-Za-z0-9_-]{1,64}\.[iI][nN][fF]\z")))
                throw Invalid();
            var warnings = Int32(item, "warnings");
            var errors = Int32(item, "errors");
            if (warnings is null or < 0 || errors is null or < 0)
                throw Invalid();
            return new(Time("started"), Time("ended"), ReadEnum<InstallOutcome>(item, "outcome") ?? throw Invalid(),
                UInt32(item, "exitCode"), files, warnings.Value, errors.Value,
                [.. codes.EnumerateArray().Select(c => c.TryGetUInt32(out var number) ? number : throw Invalid())], Boolean(item, "limited") ?? throw Invalid());

            DateTime? Time(string field) =>
                !item.TryGetProperty(field, out var v) || v.ValueKind == JsonValueKind.Null ? null :
                    v.TryGetDateTime(out var time) && time.Kind == DateTimeKind.Unspecified ? time : throw Invalid();
        }
    }

    private static PropertyIssue[]? ReadIssues(JsonElement row)
    {
        if (!row.TryGetProperty("propertyIssues", out var values) || values.ValueKind == JsonValueKind.Null)
            return null;
        if (values.ValueKind != JsonValueKind.Array)
            throw Invalid();
        if (values.GetArrayLength() > MaxIdsPerList)
            throw new ReportImportException(ImportFailure.Limit);
        return [.. values.EnumerateArray().Select(value => new PropertyIssue(
            OptionalText(value, "property") ?? throw Invalid(),
            ReadEnum<PropertyReadState>(value, "state") ?? throw Invalid(),
            Int32(value, "error")))];
    }

    private static uint? UInt32(JsonElement row, string property) =>
        !row.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null ? null :
            value.TryGetUInt32(out var number) ? number : throw Invalid();

    private static int? Int32(JsonElement row, string property) =>
        !row.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null ? null :
            value.TryGetInt32(out var number) ? number : throw Invalid();

    private static string? NullableText(JsonElement row, string property) =>
        row.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? ReadString(value) : null;

    private static JsonElement Required(JsonElement element, string property, JsonValueKind kind) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == kind ? value : throw Invalid();

    private static string[] ReadIds(JsonElement row, string property, bool required = false)
    {
        if (!row.TryGetProperty(property, out var values) && !required)
            return [];
        if (values.ValueKind != JsonValueKind.Array)
            throw Invalid();
        if (values.GetArrayLength() > MaxIdsPerList)
            throw new ReportImportException(ImportFailure.Limit);
        return [.. values.EnumerateArray().Select(ReadString)];
    }

    private static string? OptionalText(JsonElement row, string property) =>
        ReadText(row, property) is { Length: > 0 } text ? text : null;

    private static string ReadText(JsonElement row, string property) =>
        row.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? ReadString(value) : "";

    private static string ReadString(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw Invalid();
        var text = value.GetString()!;
        if (text.Length > MaxStringLength)
            throw new ReportImportException(ImportFailure.Limit);
        if (text.Any(char.IsControl))
            throw Invalid();
        return text;
    }

    private static T? ReadEnum<T>(JsonElement row, string property) where T : struct, Enum
    {
        var text = OptionalText(row, property);
        if (text is null)
            return null;
        foreach (var item in Enum.GetValues<T>())
        {
            if (text.Equals(JsonNamingPolicy.CamelCase.ConvertName(item.ToString()), StringComparison.Ordinal))
                return item;
        }
        throw Invalid();
    }

    private static bool? Boolean(JsonElement row, string property) =>
        !row.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null ? null :
            value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Invalid();

    private static ReportImportException Invalid() => new(ImportFailure.Format);
}
