using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverScout.Core;

public enum ChangeKind { Fixed, NewProblem, StillProblem, ProblemCodeChanged, Disabled, Disappeared, Appeared, StatusUnavailable, Uncertain }
public enum MatchEvidence { InstanceId, Hardware, Unmatched }
public enum ComparisonWarning { OperatingSystem, ComputerModel, Scope, DifferentSource, ImportedIdentity }

public sealed record DeviceChange(ChangeKind Kind, string Name, uint? BeforeCode, uint? AfterCode, MatchEvidence Evidence);

public sealed record SnapshotDiff(DateTimeOffset? BeforeTime, DateTimeOffset? AfterTime,
    int BeforeMissing, int AfterMissing, int Fixed, int NewProblems,
    IReadOnlyList<ComparisonWarning> Warnings, IReadOnlyList<DeviceChange> Changes)
{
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
        foreach (var warning in Warnings)
            text.AppendLine(WarningText(warning, labels));
        foreach (var change in Changes)
            text.AppendLine($"{KindText(change.Kind, labels)} | {change.Name} | {change.BeforeCode} → {change.AfterCode}");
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
        if (!before.IsComplete || !after.IsComplete || before.Scope != after.Scope ||
            before.EffectiveOriginalScope != after.EffectiveOriginalScope)
            warnings.Add(ComparisonWarning.Scope);
        if (before.Imported != after.Imported)
            warnings.Add(ComparisonWarning.DifferentSource);
        if (before.Imported || after.Imported)
            warnings.Add(ComparisonWarning.ImportedIdentity);

        var left = before.Devices;
        var right = after.Devices;
        var usedLeft = new bool[left.Count];
        var usedRight = new bool[right.Count];
        var changes = new List<DeviceChange>();
        var newProblems = 0;
        var compatibleSources = !modelDiffers && before.Imported == after.Imported;
        Match(device => device.InstanceId, MatchEvidence.InstanceId);
        if (before.Imported && after.Imported)
            Match(DeviceGroups.HardwareKey, MatchEvidence.Hardware);

        var leftIds = Index(left, usedLeft, device => device.InstanceId);
        var rightIds = Index(right, usedRight, device => device.InstanceId);
        var leftHardware = Index(left, usedLeft, DeviceGroups.HardwareKey);
        var rightHardware = Index(right, usedRight, DeviceGroups.HardwareKey);
        for (var i = 0; i < left.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (usedLeft[i])
                continue;
            var old = left[i];
            var certain = compatibleSources && after.IsComplete && old.InstanceId.Length > 0 &&
                leftIds[old.InstanceId].Count == 1 && !rightIds.ContainsKey(old.InstanceId) &&
                !(before.Imported && CouldMatch(old, right, rightHardware));
            Add(certain ? ChangeKind.Disappeared : ChangeKind.Uncertain, old, null, MatchEvidence.Unmatched);
        }
        for (var i = 0; i < right.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (usedRight[i])
                continue;
            var current = right[i];
            var certain = compatibleSources && before.IsComplete && current.InstanceId.Length > 0 &&
                rightIds[current.InstanceId].Count == 1 && !leftIds.ContainsKey(current.InstanceId) &&
                !(after.Imported && CouldMatch(current, left, leftHardware));
            if (certain && HasIssue(current.Status))
                newProblems++;
            Add(certain ? ChangeKind.Appeared : ChangeKind.Uncertain, null, current, MatchEvidence.Unmatched);
        }

        return new(before.ScannedAt, after.ScannedAt, left.Count(IsMissing), right.Count(IsMissing),
            changes.Count(change => change.Kind == ChangeKind.Fixed), newProblems, warnings, changes);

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
                var confident = compatibleSources && evidence == MatchEvidence.InstanceId;
                var kind = Classify(old.Status, current.Status, confident);
                if (kind == ChangeKind.NewProblem)
                    newProblems++;
                if (kind.HasValue)
                    Add(kind.Value, old, current, evidence);
            }
        }

        void Add(ChangeKind kind, Device? old, Device? current, MatchEvidence evidence) =>
            changes.Add(new(kind, (current ?? old)!.Name, old?.Status.ProblemCode, current?.Status.ProblemCode, evidence));
    }

    private static bool CouldMatch(Device device, IReadOnlyList<Device> candidates, Dictionary<string, List<int>> index) =>
        DeviceGroups.HardwareKey(device) is { } key && index.TryGetValue(key, out var matches) &&
        matches.Any(i => candidates[i].InstanceId.Length == 0 ||
            candidates[i].InstanceId.Equals(device.InstanceId, StringComparison.OrdinalIgnoreCase));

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

    private static bool IsMissing(Device device) => device.Status.State == DeviceState.MissingDriver;
    private static bool HasIssue(DeviceStatus status) => status.State is DeviceState.MissingDriver or DeviceState.Problem;
    private static bool HasKnownProblem(DeviceStatus status) => HasIssue(status) || status.State == DeviceState.Disabled;

    private static ChangeKind? Classify(DeviceStatus before, DeviceStatus after, bool confident)
    {
        if (after.Disappeared)
            return ChangeKind.Disappeared;
        if (before.State == DeviceState.Unknown || after.State == DeviceState.Unknown)
            return ChangeKind.StatusUnavailable;
        if (after.State == DeviceState.Disabled && before.State != DeviceState.Disabled)
            return confident ? ChangeKind.Disabled : ChangeKind.Uncertain;
        if (after.State == DeviceState.Healthy && HasKnownProblem(before))
            return confident ? ChangeKind.Fixed : ChangeKind.Uncertain;
        if (HasIssue(after) && !HasKnownProblem(before))
            return confident ? ChangeKind.NewProblem : ChangeKind.Uncertain;
        if (HasKnownProblem(after) && HasKnownProblem(before))
            return !confident ? ChangeKind.Uncertain :
                before.ProblemCode == after.ProblemCode ? ChangeKind.StillProblem : ChangeKind.ProblemCodeChanged;
        return null;
    }
}
