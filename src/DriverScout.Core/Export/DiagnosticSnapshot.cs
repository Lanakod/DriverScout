namespace DriverScout.Core;

public sealed record DiagnosticSnapshot(ComputerInfo Computer, IReadOnlyList<Device> Devices, ReportScope Scope,
    bool IsComplete, bool? ScanCompleted, DateTimeOffset? ScannedAt, string? AppVersion, bool Imported = false,
    ReportScope? OriginalScope = null, string? OriginalAppVersion = null, int? SchemaVersion = null, FailedScan? FailedAttempt = null)
{
    public ReportScope EffectiveOriginalScope => OriginalScope ?? Scope;
    public string? EffectiveOriginalVersion => OriginalScope is null ? AppVersion : OriginalAppVersion;
    public ScanCoverage ScanCoverage { get; init; }
    public SnapshotFreshness SnapshotFreshness { get; init; }
    public DateTimeOffset? LastHardwareChangeAt { get; init; }
    public bool IsStale => FailedAttempt is not null || SnapshotFreshness is SnapshotFreshness.HardwareChanged or SnapshotFreshness.ScanFailed;
}

public enum ScanFailureReason { WindowsApi, AccessDenied, DataRead, InvalidData }

public sealed record FailedScan(DateTimeOffset AttemptedAt, ScanFailureReason Reason, int? ErrorCode = null)
{
    public string Describe(Labels labels)
    {
        var description = Reason switch
        {
            ScanFailureReason.WindowsApi => labels.T("Ошибка Windows API", "Windows API error"),
            ScanFailureReason.AccessDenied => labels.T("Отказано в доступе", "Access denied"),
            ScanFailureReason.DataRead => labels.T("Ошибка чтения данных", "Data read failed"),
            _ => labels.T("Некорректные данные сканирования", "Invalid scan data")
        };
        return ErrorCode is { } code ? $"{description} (0x{code:X8})" : description;
    }

    public string DescribeStale(DateTimeOffset? scannedAt, Labels labels) => string.Join(Environment.NewLine,
        labels.T("Данные устарели.", "Snapshot is stale."),
        labels.T("Последнее успешное сканирование", "Last successful scan") + " · " +
            (scannedAt?.ToString("O") ?? labels.T("Время неизвестно", "Time unavailable")),
        labels.T("Последняя попытка", "Last attempt") + $" · {AttemptedAt:O}",
        labels.T("Причина сбоя", "Failure reason") + " · " + Describe(labels));
}

public sealed class LocalScanHistory
{
    public DiagnosticSnapshot? Latest { get; private set; }
    public DiagnosticSnapshot? Baseline { get; private set; }
    public FailedScan? Failure { get; private set; }

    public DiagnosticSnapshot? Current =>
        Latest is not null && Failure is not null ? Latest with { FailedAttempt = Failure } : Latest;

    public void RecordSuccess(DiagnosticSnapshot snapshot)
    {
        Latest = snapshot;
        Baseline ??= snapshot;
        Failure = null;
    }

    public void RecordFailure(FailedScan failure) => Failure = failure;
    public void SaveBaseline() => Baseline = Latest;
    public void ClearBaseline() => Baseline = null;
}
