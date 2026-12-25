using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DriverScout.Core;

public enum LogOrigin { Local, Supplied }
public enum LogReadState { Found, NotFound, Unavailable, MissingInstance }
public enum InstallOutcome { Success, Failed, Incomplete, Unknown }

public sealed record InstallAttempt(DateTime? Started, DateTime? Ended, InstallOutcome Outcome, uint? ExitCode,
    string[] InfFiles, int Warnings, int Errors, uint[] Codes, bool Limited);

public sealed record InstallHistory(LogOrigin Origin, DateTimeOffset CheckedAt, LogReadState State, bool Limited,
    InstallAttempt? Last, InstallAttempt? LastCompleted)
{
    public string[]? SanitizedExcerpt { get; init; }
    public bool? ManualInstance { get; init; }

    public IEnumerable<string> Lines(Labels labels)
    {
        yield return (Origin == LogOrigin.Local ? labels.T("Локальный", "Local") : labels.T("Предоставленный", "Supplied")) +
            $" SetupAPI.dev.log · {CheckedAt:O}";
        if (ManualInstance == true)
            yield return labels.T("Instance ID указан вручную. Принадлежность устройству не подтверждена.",
                "Instance ID entered manually. Device identity is unconfirmed.");
        if (Limited)
            yield return labels.T("Анализ неполный: достигнут лимит или журнал изменился.",
                "Partial analysis: a limit was reached or the log changed.");
        if (Last is not null && LastCompleted is null)
            yield return labels.T("Завершённых попыток в прочитанной части нет.", "No completed attempt in the inspected range.");
        if (State != LogReadState.Found)
        {
            yield return State switch
            {
                LogReadState.Unavailable => labels.T("Журнал недоступен", "Log unavailable"),
                LogReadState.MissingInstance => labels.T("Нужен точный Instance ID", "An exact Instance ID is required"),
                _ => labels.T("В прочитанной части точных записей нет.", "No exact entries in the inspected range.")
            };
            yield break;
        }
        foreach (var (title, item) in new[] { (labels.T("Последняя попытка", "Last attempt"), Last),
                     (labels.T("Последняя завершённая", "Last completed"), Last?.Outcome == InstallOutcome.Incomplete ? LastCompleted : null) })
        {
            if (item is null)
                continue;
            var outcome = item.Outcome switch
            {
                InstallOutcome.Success => labels.T("Успех", "Success"),
                InstallOutcome.Failed => labels.T("Ошибка", "Failed"),
                InstallOutcome.Incomplete => labels.T("Секция не завершена", "Incomplete section"),
                _ => labels.T("Результат неизвестен", "Unknown result")
            };
            var missing = labels.T("время неизвестно", "time unavailable");
            yield return $"{title}: {item.Started?.ToString("yyyy-MM-dd HH:mm:ss.fff") ?? missing} → " +
                $"{item.Ended?.ToString("yyyy-MM-dd HH:mm:ss.fff") ?? missing} · {outcome}" +
                (item.ExitCode is { } code ? $" ({WindowsDiagnostics.Hex(code)})" : "");
            yield return $"INF: {string.Join(", ", item.InfFiles)} · ! {item.Warnings} · !!! {item.Errors} · " +
                string.Join(", ", item.Codes.Select(WindowsDiagnostics.Hex));
        }
        yield return labels.T("Запись об установке может относиться к прошлому состоянию. Предупреждения не доказывают причину сбоя.",
            "The event may predate the current state. Warnings alone do not establish a cause.");
    }
}

public sealed record LogAnalysis(InstallHistory Summary, string RawExcerpt);

public static partial class InstallationLog
{
    public const int MaxBytes = 32 * 1024 * 1024;
    public const int MaxSectionBytes = 256 * 1024;
    public const int MaxLines = 20;
    private const int MaxLineLength = 8192;

    [GeneratedRegex(@"\A(?:!!!|!)(?: 0x[0-9A-F]{8})?\z")]
    private static partial Regex CleanLine();
    internal static bool IsSanitized(string line) => CleanLine().IsMatch(line);

    public static bool IsInstance(string id) => id.Length <= ReportImport.MaxStringLength &&
        !id.Any(char.IsControl) && id.Split('\\') is [var bus, var hardware, var instance] &&
        !string.IsNullOrWhiteSpace(bus) && !string.IsNullOrWhiteSpace(hardware) && !string.IsNullOrWhiteSpace(instance);

    public static LogAnalysis Parse(Stream input, string instanceId, LogOrigin origin, CancellationToken token,
        Encoding? fallback = null, int budget = MaxBytes)
    {
        token.ThrowIfCancellationRequested();
        var checkedAt = DateTimeOffset.UtcNow;
        if (!IsInstance(instanceId))
            return new(new(origin, checkedAt, LogReadState.MissingInstance, false, null, null), "");
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, 4);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(budget, MaxBytes);
        var length = input.Length;
        var start = Math.Max(0, length - budget);
        // Keep UTF-16 code units aligned. The first partial line is discarded below.
        start += start & 1;
        input.Position = start;
        var data = new byte[checked((int)(length - start))];
        var read = 0;
        while (read < data.Length)
        {
            token.ThrowIfCancellationRequested();
            var size = input.Read(data, read, Math.Min(65536, data.Length - read));
            if (size == 0)
                break;
            read += size;
        }
        var limited = start > 0 || read != data.Length || input.Length != length;
        var bytes = data.AsSpan(0, read);
        var utf16 = bytes.StartsWith(Encoding.Unicode.Preamble) || LooksWide(bytes);
        var encoding = utf16 ? Encoding.Unicode : Encoding.UTF8;
        if (!utf16 && !bytes.StartsWith(Encoding.UTF8.Preamble) && fallback is not null)
        {
            try { new UTF8Encoding(false, true).GetCharCount(bytes); }
            catch (DecoderFallbackException) { encoding = fallback; }
        }
        token.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream(data, 0, read, false);
        using var reader = new StreamReader(buffer, encoding, true, 16384);
        var parser = new Sections(instanceId, origin, checkedAt);
        var line = new StringBuilder();
        var skip = start > 0;
        var chunk = new char[16384];
        while ((read = reader.Read(chunk.AsSpan())) > 0)
        {
            token.ThrowIfCancellationRequested();
            foreach (var ch in chunk.AsSpan(0, read))
            {
                if (ch is '\n' or '\r')
                {
                    if (!skip && line.Length > 0)
                        parser.Accept(line.ToString());
                    line.Clear();
                    skip = false;
                }
                else if (!skip && line.Length < MaxLineLength)
                    line.Append(ch);
                else if (!skip)
                {
                    limited = skip = true;
                    parser.BreakSection();
                }
            }
        }
        if (!skip && line.Length > 0)
            parser.Accept(line.ToString());
        return parser.Finish(limited || (utf16 && (data.Length & 1) != 0));
    }

    private static bool LooksWide(ReadOnlySpan<byte> bytes)
    {
        var pairs = Math.Min(128, bytes.Length / 2);
        var zeros = 0;
        for (var i = 0; i < pairs; i++)
            if (bytes[2 * i + 1] == 0)
                zeros++;
        return pairs > 2 && zeros > pairs / 3;
    }

    private sealed class Sections(string instanceId, LogOrigin origin, DateTimeOffset checkedAt)
    {
        private Section? _active;
        private InstallAttempt? _last;
        private InstallAttempt? _complete;
        private string _raw = "";
        private string[] _safe = [];
        private bool _limited;

        internal void Accept(string original)
        {
            var line = original.Trim();
            if (line.StartsWith(">>>", StringComparison.Ordinal))
            {
                var heading = line.AsSpan(3).Trim();
                if (heading.StartsWith("["))
                {
                    EndSection(false);
                    var split = heading.LastIndexOf(" - ", StringComparison.Ordinal);
                    if (split > 1 && heading.EndsWith("]") &&
                        (heading.StartsWith("[Device Install ", StringComparison.OrdinalIgnoreCase) ||
                         heading.StartsWith("[Driver Install ", StringComparison.OrdinalIgnoreCase)) &&
                        heading[(split + 3)..^1].Trim().Equals(instanceId, StringComparison.OrdinalIgnoreCase))
                        _active = new Section();
                }
                else if (_active is { } section && line.Contains("Section start", StringComparison.OrdinalIgnoreCase))
                    section.Started = ReadTime(line);
            }

            if (_active is not { } current)
                return;
            current.Add(original);
            if (!line.StartsWith("<<<", StringComparison.Ordinal))
                return;
            if (line.Contains("Section end", StringComparison.OrdinalIgnoreCase))
            {
                current.Ended = ReadTime(line);
                current.HasEnd = true;
            }
            else if (line.Contains("Exit status", StringComparison.OrdinalIgnoreCase))
            {
                current.ReadExit(line);
                EndSection(true);
            }
        }

        internal void BreakSection()
        {
            if (_active is not null)
                _active.Limited = true;
            EndSection(false);
        }

        private void EndSection(bool exit)
        {
            if (_active is not { } section)
                return;
            _active = null;
            _limited |= section.Limited;
            _last = section.Summary(exit);
            if (exit || section.HasEnd)
                _complete = _last;
            _raw = section.Raw.ToString();
            _safe = [.. section.Safe];
        }

        internal LogAnalysis Finish(bool limited)
        {
            EndSection(false);
            return new(new(origin, checkedAt, _last is null ? LogReadState.NotFound : LogReadState.Found,
                limited || _limited, _last, _complete)
            { SanitizedExcerpt = _safe }, _raw);
        }

        private static DateTime? ReadTime(string text)
        {
            var stamp = TimePattern().Match(text);
            return stamp.Success && DateTime.TryParseExact(stamp.Value, ["yyyy/MM/dd HH:mm:ss.FFFFFFF", "yyyy/MM/dd HH:mm:ss"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
        }
    }

    private sealed class Section
    {
        internal readonly StringBuilder Raw = new();
        internal readonly List<string> Safe = [];
        private readonly HashSet<string> _infs = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<uint> _codes = [];
        private int _errors;
        private int _warnings;
        private uint? _exitCode;
        private InstallOutcome _result = InstallOutcome.Unknown;
        internal DateTime? Started;
        internal DateTime? Ended;
        internal bool HasEnd;
        internal bool Limited;

        internal void Add(string line)
        {
            if (Raw.Length + line.Length + Environment.NewLine.Length > MaxSectionBytes / 2 ||
                (Safe.Count == MaxLines && line.AsSpan().TrimStart().StartsWith("!")))
                Limited = true;
            if (!Limited)
                Raw.AppendLine(line);
            foreach (Match inf in InfPattern().Matches(line))
                Track(_infs, inf.Value);
            var entry = line.TrimStart();
            if (!entry.StartsWith('!'))
                return;
            var error = entry.StartsWith("!!!", StringComparison.Ordinal);
            if (error)
                _errors++;
            else
                _warnings++;
            var code = HexPattern().Match(entry);
            var safe = error ? "!!!" : "!";
            if (code.Success)
            {
                var value = Convert.ToUInt32(code.Value, 16);
                Track(_codes, value);
                safe += " " + WindowsDiagnostics.Hex(value);
            }
            if (Safe.Count < MaxLines)
                Safe.Add(safe);
            else
                Limited = true;
        }

        private void Track<T>(HashSet<T> values, T value)
        {
            if (values.Count < MaxLines)
                values.Add(value);
            else if (!values.Contains(value))
                Limited = true;
        }

        internal void ReadExit(string line)
        {
            var match = ExitPattern().Match(line);
            if (!match.Success)
                return;
            if (match.Groups[2].Success)
                _exitCode = Convert.ToUInt32(match.Groups[2].Value, 16);
            var keyword = match.Groups[1].Value.ToUpperInvariant();
            _result = keyword switch
            {
                "SUCCESS" when _exitCode is null or 0 => InstallOutcome.Success,
                "FAILURE" when _exitCode is null or > 0 => InstallOutcome.Failed,
                "" when _exitCode.HasValue => _exitCode == 0 ? InstallOutcome.Success : InstallOutcome.Failed,
                _ => InstallOutcome.Unknown
            };
        }

        internal InstallAttempt Summary(bool hasExit) => new(Started, Ended,
            hasExit || HasEnd ? _result : InstallOutcome.Incomplete, _exitCode, [.. _infs], _warnings, _errors, [.. _codes], Limited);
    }

    [GeneratedRegex(@"\b[0-9]{4}/[0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
    [GeneratedRegex(@"(?<![\w.-])[A-Za-z0-9_-]{1,64}\.inf\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InfPattern();
    [GeneratedRegex(@"\b0x[0-9A-Fa-f]{1,8}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HexPattern();
    [GeneratedRegex(@"^<<<\s*\[Exit status\s*:?\s*(SUCCESS|FAILURE)?\s*(?:\((0x[0-9a-f]{1,8})\))?\s*\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExitPattern();
}
