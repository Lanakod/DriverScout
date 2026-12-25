using DriverScout.Core;
using DriverScout.Windows;

namespace DriverScout.Tests;

public sealed class HardwareSessionTests
{
    private static DiagnosticSnapshot Local(params Presence[] states) => new(new("Windows", "X64", "", ""),
        states.Select((state, index) => new Device("Device", "", "", "", "id" + index, [], [], new(0, 0, 0))
        { Presence = state }).ToArray(), ReportScope.All, true, true, DateTimeOffset.UtcNow, "test")
    { ScanCoverage = ScanCoverage.AllRegistered };

    [Theory]
    [InlineData("report-v1.json")]
    [InlineData("report-v2.json")]
    public async Task LegacyReportsHaveNoPresenceEvidence(string fixture)
    {
        var data = await ReportImport.ReadAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", fixture));
        Assert.Equal(ScanCoverage.Unknown, data.ScanCoverage);
        Assert.Equal(SnapshotFreshness.Unknown, data.SnapshotFreshness);
        Assert.All(data.Devices, d => Assert.Equal(Presence.Unknown, d.Presence));
    }

    [Fact]
    public void NotificationsAreAdvisoryAndCannotChangeImportedData()
    {
        using var session = new HardwareSession { Monitoring = true };
        var local = Local(Presence.Present);
        var report = local with { Imported = true };
        Assert.Equal(SnapshotFreshness.Current, session.Describe(local).SnapshotFreshness);
        session.Record(HardwareAction.Removed);
        var current = session.Describe(local);
        Assert.True(current.IsStale);
        Assert.NotNull(current.LastHardwareChangeAt);
        Assert.Equal(local.ScannedAt, current.ScannedAt);
        Assert.Same(report, session.Describe(report));
        Assert.Null(report.LastHardwareChangeAt);
        Assert.False(session.TryBegin(true, true));
        Assert.False(session.TryBegin(false, false));
        Assert.Null(Assert.Single(session.Events()).DeviceName);
    }

    [Fact]
    public void UnavailableWatcherStillAllowsManualScanAndFailureDoesNotEraseTime()
    {
        using var session = new HardwareSession { Automatic = true };
        var original = Local();
        Assert.Equal(SnapshotFreshness.Unknown, session.Describe(original).SnapshotFreshness);
        session.Record(HardwareAction.Started);
        Assert.False(session.TryBegin(true, true));
        Assert.True(session.TryBegin(false, true));
        Assert.Equal(SnapshotFreshness.Scanning, session.Describe(original).SnapshotFreshness);
        session.Finish(false);
        var failed = original with { FailedAttempt = new(DateTimeOffset.UtcNow, ScanFailureReason.WindowsApi) };
        var snapshot = session.Describe(failed);
        Assert.Equal(SnapshotFreshness.ScanFailed, snapshot.SnapshotFreshness);
        Assert.Equal(original.ScannedAt, snapshot.ScannedAt);
        Assert.False(session.HasPendingChange);
    }

    [Fact]
    public void QuietWindowRestartsOnEachSignal()
    {
        long time = 0;
        var posts = 0;
        using var session = new HardwareSession(() => posts++, () => time) { Automatic = true, Monitoring = true };
        for (int i = 0; i < 50; i++)
        {
            session.Record(HardwareAction.Enumerated);
            time += 5;
        }
        Assert.Equal(1, posts);
        Assert.Equal(50, Assert.Single(session.Events()).Count);
        Assert.False(session.TryBegin(true, true, session.Delay == 0));
        session.Acknowledge();
        time += HardwareSession.QuietMilliseconds - 6;
        Assert.Equal(1, session.Delay);
        session.Record(HardwareAction.Started);
        Assert.Equal(2, posts);
        Assert.Equal(HardwareSession.QuietMilliseconds, session.Delay);
        time += HardwareSession.QuietMilliseconds;
        Assert.True(session.TryBegin(true, true, session.Delay == 0));
        session.Finish(true);
        Assert.False(session.TryBegin(true, true));
    }

    [Fact]
    public void SeparatedSignalsDoNotCoalesceAndFailureDoesNotScheduleItself()
    {
        long clock = 0;
        using var session = new HardwareSession(ticks: () => clock) { Automatic = true, Monitoring = true };
        session.Record(HardwareAction.Removed);
        clock += HardwareSession.QuietMilliseconds + 1;
        session.Record(HardwareAction.Removed);
        Assert.Equal(2, session.Events().Length);
        clock += HardwareSession.QuietMilliseconds;
        Assert.True(session.TryBegin(true, true, session.Delay == 0));
        session.Finish(false);
        Assert.False(session.HasPendingChange);
        Assert.False(session.TryBegin(true, true));
    }

    [Fact]
    public void EventDuringScanSurvivesCompletion()
    {
        using var session = new HardwareSession { Monitoring = true, Automatic = true };
        var data = Local();
        Assert.True(session.TryBegin(false, true));
        session.Record(HardwareAction.Removed);
        Assert.False(session.TryBegin(true, true));
        session.Finish(true);
        Assert.Equal(SnapshotFreshness.HardwareChanged, session.Describe(data).SnapshotFreshness);
        Assert.True(session.TryBegin(true, true));
        session.Finish(true);
        Assert.False(session.HasPendingChange);
        Assert.Equal(SnapshotFreshness.Current, session.Describe(data).SnapshotFreshness);
    }

    [Fact]
    public void ScanStormStopsAndManualRefreshRecovers()
    {
        long ticks = 1;
        using var session = new HardwareSession(ticks: () => ticks) { Monitoring = true, Automatic = true };
        session.Record(HardwareAction.Started);
        for (var i = 0; i < 3; i++)
        {
            ticks += HardwareSession.QuietMilliseconds;
            Assert.True(session.TryBegin(true, true));
            session.Record(HardwareAction.Enumerated);
            session.Finish(true);
        }
        Assert.True(session.Paused);
        Assert.False(session.TryBegin(true, true));
        Assert.True(session.TryBegin(false, true));
        session.Finish(true);
        Assert.False(session.Paused);
    }

    [Fact]
    public void JournalIsBoundedAndNativeAndSnapshotEntriesAreDistinct()
    {
        using var session = new HardwareSession();
        for (var i = 0; i < 1000; i++)
            session.Record(i % 2 == 0 ? HardwareAction.Started : HardwareAction.Removed);
        Assert.Equal(HardwareSession.Limit, session.Events().Length);
        session.TryBegin(false, true);
        session.Finish(true);
        session.Confirm(Local(Presence.Present, Presence.Unknown), Local(Presence.NotPresent, Presence.Present));
        var entries = session.Events();
        Assert.Equal(HardwareSession.Limit, entries.Length);
        Assert.Equal(HardwareAction.ConfirmedAbsent, entries[^1].Action);
        Assert.Equal("Device", entries[^1].DeviceName);
        Assert.Null(entries[^2].DeviceName);
    }

    [Fact]
    public void ConfirmationRequiresUniqueIdentityAndSameCompleteLocalCoverage()
    {
        using var session = new HardwareSession();
        var first = Local(Presence.NotPresent);
        var last = Local(Presence.Present);
        session.Confirm(first, last with { Imported = true });
        session.Confirm(first, last with { IsComplete = false });
        session.Confirm(first, last with { ScanCoverage = ScanCoverage.PresentOnly });
        session.Confirm(first, last with { Devices = [last.Devices[0], last.Devices[0]] });
        session.Confirm(first, last with { SnapshotFreshness = SnapshotFreshness.HardwareChanged });
        Assert.Empty(session.Events());
        session.Confirm(first, last);
        Assert.Equal(HardwareAction.ConfirmedPresent, Assert.Single(session.Events()).Action);
    }

    [Fact]
    public async Task ConcurrentScanGateHasOneWinner()
    {
        using var session = new HardwareSession();
        var attempts = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(() => session.TryBegin(false, true))));
        Assert.Equal(1, attempts.Count(x => x));
        session.Finish(true);
        Assert.False(session.Scanning);
    }

    [Fact]
    public void DisposalIsIdempotentAndLateSignalsAreIgnored()
    {
        var posts = 0;
        var session = new HardwareSession(() => Interlocked.Increment(ref posts));
        Parallel.For(0, 500, _ => session.Record(HardwareAction.Removed));
        Assert.Equal(1, posts);
        session.Dispose();
        session.Dispose();
        session.Record(HardwareAction.Started);
        Assert.False(session.TryBegin(false, true));
        Assert.Empty(session.Events());
        Assert.Equal(1, posts);
    }

    [Fact]
    public void NativeRegistrationCanCloseTwiceWithManualFallback()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2))
            return;
        using var session = new HardwareSession();
        using var subscription = PnpNotifications.Start(session, out var result);
        if (subscription is null)
            Assert.True(result is not 0);
        else
        {
            Assert.Equal(0u, result);
            subscription.Dispose();
        }
        Assert.True(session.TryBegin(false, true));
    }
}
