using System.Text.Json;

namespace DriverScout.Core;

public sealed record DiagnosticSnapshot(ComputerInfo Computer, IReadOnlyList<Device> Devices, ReportScope Scope,
    bool IsComplete, bool? ScanCompleted, DateTimeOffset? ScannedAt, string? AppVersion, bool Imported = false,
    ReportScope? OriginalScope = null, string? OriginalAppVersion = null, int? SchemaVersion = null)
{
    public ReportScope EffectiveOriginalScope => OriginalScope ?? Scope;
    public string? EffectiveOriginalVersion => OriginalScope is null ? AppVersion : OriginalAppVersion;
}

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
        string[] HardwareIds, string[] CompatibleIds, uint? ProblemCode, DeviceState State)
    {
        internal Device ToDevice() =>
            new(Name, Description, Manufacturer, Class, InstanceId, HardwareIds, CompatibleIds,
                DeviceStatus.FromReport(State, ProblemCode))
            {
                Identification = HardwareCatalog.Default.Identify(HardwareIds)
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
            devices[index++] = ReadDevice(row).ToDevice();
        }

        var complete = scope == ReportScope.All &&
            (version == 2 || (declaredComplete == true && completed == true && originalScope is null or ReportScope.All));
        return new(computer, devices, scope, complete, completed, date, OptionalText(root, "appVersion"),
            Imported: true, originalScope, version == 3 ? OptionalText(root, "originalAppVersion") : null, version);
    }

    private static DeviceRow ReadDevice(JsonElement row)
    {
        Required(row, "name", JsonValueKind.String);
        uint? problemCode = null;
        if (row.TryGetProperty("problemCode", out var code) && code.ValueKind != JsonValueKind.Null)
        {
            if (!code.TryGetUInt32(out var number))
                throw Invalid();
            problemCode = number;
        }

        var implied = problemCode switch
        {
            28 => DeviceState.MissingDriver,
            22 => DeviceState.Disabled,
            not null => DeviceState.Problem,
            _ => DeviceState.Unknown
        };
        var state = ReadEnum<DeviceState>(row, "state") ?? implied;
        if (problemCode.HasValue && state != implied)
            throw Invalid();

        return new(ReadText(row, "name"), ReadText(row, "description"), ReadText(row, "manufacturer"),
            ReadText(row, "class"), ReadText(row, "instanceId"), ReadIds(row, "hardwareIds", required: true),
            ReadIds(row, "compatibleIds"), problemCode, state);
    }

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
