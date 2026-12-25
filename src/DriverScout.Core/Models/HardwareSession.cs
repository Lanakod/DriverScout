namespace DriverScout.Core;

public enum HardwareAction { Enumerated, Started, Removed, ConfirmedPresent, ConfirmedAbsent }

public sealed record HardwareEvent(DateTimeOffset At, HardwareAction Action, int Count, string? DeviceName = null);

/// <summary>One local window. Only Record runs on a notification thread.</summary>
public sealed class HardwareSession : IDisposable
{
    public const int Limit = 200;
    public const int QuietMilliseconds = 1500;
    private readonly Lock _gate = new();
    private readonly Queue<HardwareEvent> _events = new();
    private long _generation;
    private SnapshotDiff? _comparison;
    private long _started;
    private long _completed;
    private long _lastAttempt;
    private long _lastSignal;
    private int _attempts;
    private bool _refreshPending;
    private bool _scanning;
    private bool _closed;
    private DateTimeOffset? _lastChange;
    private HardwareAction? _batch;
    private int _pendingCount;
    private DateTimeOffset _batchTime;
    private Action? _wake;

    private readonly Func<long> _ticks;

    public HardwareSession(Action? wake = null, Func<long>? ticks = null)
    {
        _wake = wake;
        _ticks = ticks ?? (() => Environment.TickCount64);
    }
    public bool Monitoring { get; set; }
    public bool Automatic { get; set; }
    // Record invalidates an already published result before the UI wake-up is queued.
    public SnapshotDiff? CurrentComparison { get { lock (_gate) return _comparison; } }
    public void ClearComparison()
    {
        lock (_gate)
            _comparison = null;
    }

    private bool RefreshEligible => !_closed && !_scanning && Automatic && Monitoring &&
        _generation != _lastAttempt && _attempts < 3;

    public bool CanAutoRefresh { get { lock (_gate) return RefreshEligible; } }

    public bool Scanning { get { lock (_gate) return _scanning; } }
    public bool HasPendingChange { get { lock (_gate) return !_closed && _generation != _lastAttempt; } }
    public bool Paused { get { lock (_gate) return _attempts >= 3 && _generation != _completed; } }

    public void Record(HardwareAction action)
    {
        Action? post;
        lock (_gate)
        {
            if (_closed)
                return;
            var tick = _ticks();
            var gap = tick - _lastSignal;
            if (gap >= 10_000 && !_scanning)
                _attempts = 0;
            _lastSignal = tick;
            _generation++;
            _comparison = null;
            _lastChange = DateTimeOffset.UtcNow;
            if (action != _batch || gap >= QuietMilliseconds)
            {
                Flush();
                _batch = action;
            }
            _batchTime = _lastChange.Value;
            if (_pendingCount < int.MaxValue)
                _pendingCount++;
            if (_refreshPending)
                return;
            _refreshPending = true;
            post = _wake;
        }
        post?.Invoke();
    }

    public void Acknowledge()
    {
        lock (_gate)
            _refreshPending = false;
    }

    public int Delay
    {
        get
        {
            lock (_gate)
                return (int)Math.Max(0, QuietMilliseconds - (_ticks() - _lastSignal));
        }
    }

    public bool TryBegin(bool automatic, bool local, bool quiet = true)
    {
        lock (_gate)
        {
            if (_closed || _scanning || !local)
                return false;
            if (automatic)
            {
                if (!quiet || !RefreshEligible)
                    return false;
                _attempts++;
            }
            else
                _attempts = 0;
            _lastAttempt = _started = _generation;
            _comparison = null;
            _scanning = true;
            return true;
        }
    }

    public void Finish(bool success) => Finish(success, null);

    // Commit the comparison in the same critical section as the successful generation.
    // No controls, native calls or comparison work under this lock.
    public void Finish(bool success, SnapshotDiff? candidate)
    {
        lock (_gate)
        {
            if (!_scanning)
                return;
            _scanning = false;
            if (success)
            {
                _completed = _started;
                if (_generation == _completed)
                    _comparison = candidate;
            }
        }
    }

    public DiagnosticSnapshot Describe(DiagnosticSnapshot snapshot)
    {
        if (snapshot.Imported)
            return snapshot;
        lock (_gate)
        {
            var state = _scanning ? SnapshotFreshness.Scanning :
                snapshot.FailedAttempt != null ? SnapshotFreshness.ScanFailed :
                _generation != _completed ? SnapshotFreshness.HardwareChanged :
                Monitoring && !_closed ? SnapshotFreshness.Current : SnapshotFreshness.Unknown;
            return snapshot with { SnapshotFreshness = state, LastHardwareChangeAt = _lastChange };
        }
    }

    private void Flush()
    {
        if (_batch is { } action)
            Add(new(_batchTime, action, _pendingCount));
        _batch = null;
        _pendingCount = 0;
    }

    private void Add(HardwareEvent item)
    {
        if (_events.Count == Limit)
            _events.Dequeue();
        _events.Enqueue(item);
    }

    public HardwareEvent[] Events()
    {
        lock (_gate)
        {
            Flush();
            return _events.ToArray();
        }
    }

    // Only explicit transitions of uniquely identified local rows are evidence.
    public void Confirm(DiagnosticSnapshot? before, DiagnosticSnapshot after)
    {
        if (before is null || before.IsStale || after.IsStale || before.Imported || after.Imported || before.ScanCoverage != ScanCoverage.AllRegistered ||
            after.ScanCoverage != ScanCoverage.AllRegistered || !before.IsComplete || !after.IsComplete)
            return;

        var old = new TopologyIndex(before.Devices);
        var next = new TopologyIndex(after.Devices);
        var changes = new Queue<HardwareEvent>();
        foreach (var device in after.Devices)
        {
            if (string.IsNullOrWhiteSpace(device.InstanceId) || next.Find(device.InstanceId) is null ||
                old.Find(device.InstanceId)?.Device is not { } previous || previous.Presence == device.Presence ||
                previous.Presence == Presence.Unknown || device.Presence == Presence.Unknown)
                continue;
            if (changes.Count == Limit)
                changes.Dequeue();
            changes.Enqueue(new(after.ScannedAt ?? DateTimeOffset.UtcNow, device.IsAbsent ?
                HardwareAction.ConfirmedAbsent : HardwareAction.ConfirmedPresent, 1, device.Name));
        }
        lock (_gate)
        {
            if (_closed || _generation != _completed)
                return;
            Flush();
            foreach (var item in changes)
                Add(item);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _comparison = null;
            _scanning = false;
            _wake = null;
            _events.Clear();
            _batch = null;
        }
    }
}
