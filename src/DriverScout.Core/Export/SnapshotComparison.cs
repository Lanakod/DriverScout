using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum ChangeKind { Fixed, NewProblem, StillProblem, ProblemCodeChanged, Disabled, Disappeared, Appeared, StatusUnavailable, Uncertain }
public enum MatchEvidence { InstanceId, Hardware, Unmatched }
public enum ComparisonWarning { OperatingSystem, ComputerModel, Scope, DifferentSource, ImportedIdentity, StaleSnapshot }

public sealed record DeviceChange(ChangeKind Kind, string Name, uint? BeforeCode, uint? AfterCode, MatchEvidence Evidence)
{
    public Presence? BeforePresence { get; init; }
    public Presence? AfterPresence { get; init; }
    public ParentQuality? BeforeConnection { get; init; }
    public ParentQuality? AfterConnection { get; init; }

    public string Context(Labels labels)
    {
        string Side(Presence? presence, ParentQuality? link) => presence is { } state
            ? $"{state.Describe(labels)} · {link}" : labels.T("Нет строки", "No row");
        return $"{Side(BeforePresence, BeforeConnection)} → {Side(AfterPresence, AfterConnection)}";
    }
}

public sealed record SnapshotDiff(DateTimeOffset? BeforeTime, DateTimeOffset? AfterTime,
    int BeforeMissing, int AfterMissing, int Fixed, int NewProblems,
    IReadOnlyList<ComparisonWarning> Warnings, IReadOnlyList<DeviceChange> Changes)
{
    public ScanCoverage BeforeCoverage { get; init; }
    public ScanCoverage AfterCoverage { get; init; }
    public SnapshotFreshness BeforeFreshness { get; init; }
    public SnapshotFreshness AfterFreshness { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    });

    public string Summary(Labels labels) => labels.T(
        $"Без драйвера: {BeforeMissing} → {AfterMissing} · Исправлено: {Fixed} · Новые проблемы: {NewProblems}",
        $"Missing driver: {BeforeMissing} → {AfterMissing} · Fixed: {Fixed} · New problems: {NewProblems}");

    public string ToText(Labels labels)
    {
        var text = new StringBuilder().AppendLine(Summary(labels))
            .AppendLine($"{BeforeTime:O} → {AfterTime:O}");
        text.AppendLine($"{labels.T("Охват", "Coverage")}: {BeforeCoverage} → {AfterCoverage}");
        text.AppendLine($"{labels.T("Актуальность", "Freshness")}: {BeforeFreshness} → {AfterFreshness}");
        foreach (var warning in Warnings)
            text.AppendLine(WarningText(warning, labels));
        foreach (var change in Changes)
            text.AppendLine($"{KindText(change.Kind, labels)} | {change.Name} | {change.BeforeCode} → {change.AfterCode} | {change.Context(labels)}");
        return text.ToString();
    }

    public static string KindText(ChangeKind kind, Labels labels) => kind switch
    {
        ChangeKind.Fixed => labels.T("Исправлено", "Fixed"),
        ChangeKind.NewProblem => labels.T("Новая проблема", "New problem"),
        ChangeKind.StillProblem => labels.T("Проблема осталась", "Problem persists"),
        ChangeKind.ProblemCodeChanged => labels.T("Код изменился", "Problem code changed"),
        ChangeKind.Disabled => labels.T("Отключено", "Disabled"),
        ChangeKind.Disappeared => labels.T("Исчезло", "Disappeared"),
        ChangeKind.Appeared => labels.T("Появилось", "Appeared"),
        ChangeKind.StatusUnavailable => labels.T("Статус недоступен", "Status unavailable"),
        _ => labels.T("Совпадение не подтверждено", "Uncertain match")
    };

    public static string WarningText(ComparisonWarning warning, Labels labels) => warning switch
    {
        ComparisonWarning.OperatingSystem => labels.T("Различаются ОС или архитектура.", "The OS or architecture differs."),
        ComparisonWarning.ComputerModel => labels.T("Различаются производитель или модель компьютера.", "The computer manufacturer or model differs."),
        ComparisonWarning.Scope => labels.T("Области различаются или набор устройств неполный.", "Scopes differ or coverage is incomplete."),
        ComparisonWarning.DifferentSource => labels.T("Источники снимков различаются.", "The snapshots have different sources."),
        ComparisonWarning.StaleSnapshot => labels.T("Есть устаревшие данные. Сравнение использует время последнего успешного сканирования.",
            "A snapshot is stale. The comparison uses the time of its last successful scan."),
        _ => labels.T("По отчётам нельзя подтвердить, что снимки сделаны на одном компьютере.",
            "The reports cannot confirm that both snapshots came from the same computer.")
    };
}

public static class SnapshotComparison
{
    public static SnapshotDiff Compare(DiagnosticSnapshot before, DiagnosticSnapshot after,
        CancellationToken cancellation = default)
    {
        static bool Differs(string a, string b) => !a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
        var osDiffers = Differs(before.Computer.Windows, after.Computer.Windows) ||
            Differs(before.Computer.Architecture, after.Computer.Architecture);
        var modelDiffers = Differs(before.Computer.Manufacturer, after.Computer.Manufacturer) ||
            Differs(before.Computer.Model, after.Computer.Model);
        var warnings = new List<ComparisonWarning>();
        if (osDiffers)
            warnings.Add(ComparisonWarning.OperatingSystem);
        if (modelDiffers)
            warnings.Add(ComparisonWarning.ComputerModel);
        if (before.ScanCoverage != after.ScanCoverage || !before.IsComplete || !after.IsComplete || before.Scope != after.Scope ||
            before.EffectiveOriginalScope != after.EffectiveOriginalScope)
            warnings.Add(ComparisonWarning.Scope);
        if (before.Imported != after.Imported)
            warnings.Add(ComparisonWarning.DifferentSource);
        if (before.Imported || after.Imported)
            warnings.Add(ComparisonWarning.ImportedIdentity);

        if (before.IsStale || after.IsStale)
            warnings.Add(ComparisonWarning.StaleSnapshot);

        var left = before.Devices;
        var right = after.Devices;
        var oldLinks = new TopologyIndex(left, cancellation);
        var newLinks = new TopologyIndex(right, cancellation);
        var usedLeft = new bool[left.Count];
        var usedRight = new bool[right.Count];
        var changes = new List<DeviceChange>();
        var newProblems = 0;
        var sameLocalComputer = !before.IsStale && !after.IsStale && before.ScanCoverage == after.ScanCoverage &&
            before.IsComplete && after.IsComplete && before.Scope == after.Scope &&
            !modelDiffers && !before.Imported && !after.Imported;
        Match(device => device.InstanceId, MatchEvidence.InstanceId);
        if (before.Imported && after.Imported)
            Match(DeviceGroups.HardwareKey, MatchEvidence.Hardware);

        var leftIds = Index(left, usedLeft, device => device.InstanceId);
        var rightIds = Index(right, usedRight, device => device.InstanceId);
        for (var i = 0; i < left.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (usedLeft[i])
                continue;
            var old = left[i];
            var certain = !old.IsAbsent && sameLocalComputer && after.IsComplete && old.InstanceId.Length > 0 &&
                leftIds[old.InstanceId].Count == 1 && !rightIds.ContainsKey(old.InstanceId);
            Add(certain ? ChangeKind.Disappeared : ChangeKind.Uncertain, old, null, MatchEvidence.Unmatched);
        }
        for (var i = 0; i < right.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (usedRight[i])
                continue;
            var current = right[i];
            var certain = !current.IsAbsent && sameLocalComputer && before.IsComplete && current.InstanceId.Length > 0 &&
                rightIds[current.InstanceId].Count == 1 && !leftIds.ContainsKey(current.InstanceId);
            if (certain && HasIssue(current.Status))
                newProblems++;
            Add(certain ? ChangeKind.Appeared : ChangeKind.Uncertain, null, current, MatchEvidence.Unmatched);
        }

        return new(before.ScannedAt, after.ScannedAt, left.Count(IsMissing), right.Count(IsMissing),
            changes.Count(change => change.Kind == ChangeKind.Fixed), newProblems, warnings, changes)
        {
            BeforeCoverage = before.ScanCoverage,
            AfterCoverage = after.ScanCoverage,
            BeforeFreshness = before.SnapshotFreshness,
            AfterFreshness = after.SnapshotFreshness
        };

        void Match(Func<Device, string?> key, MatchEvidence evidence)
        {
            var a = Index(left, usedLeft, key);
            var b = Index(right, usedRight, key);
            foreach (var (value, positions) in a)
            {
                cancellation.ThrowIfCancellationRequested();
                if (positions.Count != 1 || !b.TryGetValue(value, out var candidates) || candidates.Count != 1)
                    continue;
                var old = left[positions[0]];
                var current = right[candidates[0]];
                if (evidence == MatchEvidence.Hardware && old.InstanceId.Length > 0 && current.InstanceId.Length > 0)
                    continue;
                usedLeft[positions[0]] = usedRight[candidates[0]] = true;
                var confident = sameLocalComputer && evidence == MatchEvidence.InstanceId;
                var kind = confident ? ClassifyPair(old, current) : ChangeKind.Uncertain;
                if (kind == ChangeKind.NewProblem)
                    newProblems++;
                if (kind.HasValue)
                    Add(kind.Value, old, current, evidence);
            }
        }

        void Add(ChangeKind kind, Device? old, Device? current, MatchEvidence evidence) =>
            changes.Add(new(kind, Reports.DisplayName((current ?? old)!, false), old?.Status.ProblemCode, current?.Status.ProblemCode, evidence)
            {
                BeforePresence = old?.Presence,
                AfterPresence = current?.Presence,
                BeforeConnection = old is null ? null : oldLinks.Lookup(old)?.Quality,
                AfterConnection = current is null ? null : newLinks.Lookup(current)?.Quality
            });
    }

    private static Dictionary<string, List<int>> Index(IReadOnlyList<Device> devices, bool[] used, Func<Device, string?> keyFor)
    {
        var index = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < devices.Count; i++)
        {
            if (used[i] || keyFor(devices[i]) is not { Length: > 0 } key)
                continue;
            if (!index.TryGetValue(key, out var indices))
                index[key] = indices = [];
            indices.Add(i);
        }
        return index;
    }

    private static bool IsMissing(Device device) => !device.IsAbsent && device.Status.State == DeviceState.MissingDriver;
    private static bool HasIssue(DeviceStatus status) => status.State is DeviceState.MissingDriver or DeviceState.Problem;
    private static bool HasKnownProblem(DeviceStatus status) => HasIssue(status) || status.State == DeviceState.Disabled;

    private static ChangeKind? ClassifyPair(Device before, Device after)
    {
        if (before.Presence != after.Presence)
            return (before.Presence, after.Presence) switch
            {
                (Presence.Present, Presence.NotPresent) => ChangeKind.Disappeared,
                (Presence.NotPresent, Presence.Present) => ChangeKind.Appeared,
                _ => ChangeKind.Uncertain
            };
        return before.IsAbsent ? null : Classify(before.Status, after.Status);
    }

    private static ChangeKind? Classify(DeviceStatus before, DeviceStatus after)
    {
        if (after.Disappeared == true)
            return ChangeKind.Disappeared;
        if (before.State == DeviceState.Unknown || after.State == DeviceState.Unknown)
            return ChangeKind.StatusUnavailable;
        if (after.State == DeviceState.Disabled && before.State != DeviceState.Disabled)
            return ChangeKind.Disabled;
        if (after.State == DeviceState.Healthy && HasKnownProblem(before))
            return ChangeKind.Fixed;
        if (HasIssue(after) && !HasKnownProblem(before))
            return ChangeKind.NewProblem;
        if (HasKnownProblem(after) && HasKnownProblem(before))
            return before.ProblemCode == after.ProblemCode ? ChangeKind.StillProblem : ChangeKind.ProblemCodeChanged;
        return null;
    }
}
