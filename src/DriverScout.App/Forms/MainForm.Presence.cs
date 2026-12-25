using DriverScout.Core;
using DriverScout.Windows;

namespace DriverScout.App;

internal sealed partial class MainForm
{
    private enum PresenceView { Present, Absent, Registered, Unknown }
    private readonly System.Windows.Forms.Timer _debounce = new();
    private HardwareSession _session = null!;
    private PnpNotifications? _watcher;
    private readonly ToolStripMenuItem _presenceMenu = new();
    private readonly ToolStripMenuItem _autoRefresh = new() { CheckOnClick = true };
    private readonly ToolStripMenuItem _journal = new();
    private PresenceView _presenceView;
    private PresenceView _localView;
    private volatile bool _shuttingDown;
    private uint? _monitorError;

    private void ConfigurePresence()
    {
        _session = new HardwareSession(() =>
        {
            // The session may already have copied its wake delegate when shutdown starts.
            if (!_shuttingDown && !IsDisposed && IsHandleCreated)
            {
                try { BeginInvoke(HardwareChanged); }
                catch (InvalidOperationException) when (_shuttingDown || IsDisposed || !IsHandleCreated) { }
            }
        });
        _presenceMenu.Text = T("Присутствие устройств", "Device presence");
        foreach (var mode in Enum.GetValues<PresenceView>())
        {
            var choice = new ToolStripMenuItem(ViewName(mode)) { Tag = mode };
            choice.Click += async (_, _) => await ChangeView(mode);
            _presenceMenu.DropDownItems.Add(choice);
        }
        _presenceMenu.ToolTipText = T("Windows хранит только часть ранее подключённых устройств.",
            "Windows retains only some previously connected devices.");
        _autoRefresh.Text = T("Автосканирование при изменениях", "Rescan on hardware changes");
        _autoRefresh.CheckedChanged += (_, _) =>
        {
            _session.Automatic = _autoRefresh.Checked;
            ScheduleRefresh();
        };
        _journal.Text = T("События оборудования…", "Hardware events…");
        _journal.Click += (_, _) => ShowHardwareEvents();
        _additional.Items.AddRange([_presenceMenu, _autoRefresh, _journal, new ToolStripSeparator()]);
        EnabledChanged += (_, _) =>
        {
            if (Enabled && !_shuttingDown)
                ScheduleRefresh();
        };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            if (_session.Delay > 0)
                ScheduleRefresh();
            else if (CanRefresh)
                await Rescan(automatic: true);
        };
        UpdatePresenceMenu();
    }

    private void BeginMonitoring()
    {
        _watcher = PnpNotifications.Start(_session, out var error);
        _monitorError = error;
        _session.Monitoring = _watcher is not null;
        _autoRefresh.Enabled = _session.Monitoring;
        UpdateConnectionBar();
        if (!_session.Monitoring)
            _autoRefresh.ToolTipText = T("Только вручную", "Manual only") + $" · CONFIGRET {error:X}";
    }

    private void StopMonitoring()
    {
        if (_shuttingDown)
            return;
        _shuttingDown = true;
        _debounce.Dispose();
        _session?.Dispose();
        _watcher?.Dispose();
    }

    private bool CanRefresh => !_shuttingDown && Enabled && !_closing.IsCancellationRequested && !_scanning && !_importing &&
        _openedReport is null && (_history.Latest is not null || _history.Failure is not null) && _session.CanAutoRefresh;

    private void ScheduleRefresh()
    {
        if (_shuttingDown)
            return;
        _debounce.Stop();
        // Failed scans retain their error even when a newer notification needs a retry.
        if (CanRefresh)
        {
            _debounce.Interval = Math.Max(1, _session.Delay);
            _debounce.Start();
        }
    }

    private void HardwareChanged()
    {
        if (_shuttingDown || IsDisposed)
            return;
        _session.Acknowledge();
        InvalidateStaleComparison();
        if (_openedReport is not null || _importing)
            return;
        UpdateFreshness();
        ScheduleRefresh();
    }

    private string ViewName(PresenceView view) => view switch
    {
        PresenceView.Present => T("Присутствующие", "Present"),
        PresenceView.Absent => T("Отсутствующие", "Not present"),
        PresenceView.Unknown => T("Присутствие неизвестно", "Unknown presence"),
        _ => T("Все зарегистрированные", "All registered")
    };

    private bool InView(Device d) => _presenceView switch
    {
        PresenceView.Present => d.Presence == Presence.Present,
        PresenceView.Absent => d.IsAbsent,
        PresenceView.Unknown => d.Presence == Presence.Unknown,
        _ => true
    };

    private void UpdatePresenceMenu()
    {
        foreach (ToolStripMenuItem item in _presenceMenu.DropDownItems)
            item.Checked = item.Tag is PresenceView view && view == _presenceView;
        _presenceMenu.Enabled = !_scanning && !_importing;
        _journal.Enabled = _openedReport is null;
        _autoRefresh.Enabled = _openedReport is null && _session.Monitoring;
        UpdateConnectionBar();
    }

    private async Task ChangeView(PresenceView view)
    {
        if (_scanning || _importing)
            return;
        var previous = _presenceView;
        _presenceView = view;
        var coverage = view == PresenceView.Present ? ScanCoverage.PresentOnly : ScanCoverage.AllRegistered;
        if (_openedReport is null && _history.Latest?.ScanCoverage != coverage)
        {
            await Rescan();
            if (_history.Latest?.ScanCoverage != coverage)
            {
                _presenceView = previous;
                if (!_shuttingDown)
                {
                    UpdatePresenceMenu();
                    Populate();
                }
                return;
            }
        }
        if (_shuttingDown)
            return;
        if (_openedReport is null)
            _localView = _presenceView;
        UpdatePresenceMenu();
        if (_presenceView != PresenceView.Present)
            SelectFilter(DeviceFilter.All);
        Populate();
    }

    private string Summary(int shown)
    {
        var c = PresenceCounts.From(_devices);
        var mode = _openedReport is null ? ViewName(_presenceView) : T("Отчёт", "Report");
        return T($"{mode} · Показано: {shown} · Есть: {c.Present} · Нет: {c.NotPresent} · ?: {c.Unknown}",
            $"{mode} · Shown: {shown} · Present: {c.Present} · Absent: {c.NotPresent} · ?: {c.Unknown}");
    }

    private string FreshnessText(DiagnosticSnapshot? snapshot)
    {
        if (snapshot is null)
            return "";
        var text = snapshot.SnapshotFreshness switch
        {
            SnapshotFreshness.HardwareChanged => T("Изменение PnP · Данные могли устареть", "PnP change · Snapshot may be stale"),
            SnapshotFreshness.Scanning => T("Идёт сканирование", "Scanning"),
            SnapshotFreshness.Current => T("Актуально", "Current"),
            SnapshotFreshness.ScanFailed => T("Сбой сканирования", "Scan failed"),
            _ => T("Актуальность неизвестна", "Freshness unknown")
        };
        var suffix = _openedReport is not null ? T(" · По данным файла", " · As reported") :
            _session.Paused ? T(" · Обновите вручную", " · Refresh manually") :
            !_session.Monitoring ? T(" · Монитор недоступен", " · Watcher unavailable") : "";
        return $"{text}{suffix} · {snapshot.ScannedAt?.ToLocalTime():g}";
    }

    private void ShowHardwareEvents()
    {
        if (_openedReport is not null)
            return;
        var lines = _session.Events().Reverse().Select(item =>
        {
            var action = item.Action switch
            {
                HardwareAction.Enumerated => T("PnP: перечисление", "PnP: enumerated"),
                HardwareAction.Started => T("PnP: запуск", "PnP: started"),
                HardwareAction.Removed => T("PnP: удаление узла", "PnP: node removed"),
                HardwareAction.ConfirmedPresent => T("Скан: присутствует", "Scan: present"),
                _ => T("Скан: отсутствует", "Scan: not present")
            };
            return $"{item.At.ToLocalTime():T}  {action} ×{item.Count}  {item.DeviceName}";
        });
        if (!_session.Monitoring)
            lines = lines.Prepend(T("Уведомления недоступны. Обновляйте вручную.", "Notifications unavailable. Refresh manually.") +
                (_monitorError.HasValue ? $" CONFIGRET 0x{_monitorError:X}" : ""));
        using var form = new Form
        {
            Text = _journal.Text,
            StartPosition = FormStartPosition.CenterParent,
            Size = new(680, 440),
            MinimumSize = new(380, 240),
            ShowInTaskbar = false
        };
        form.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AccessibleName = _journal.Text,
            Text = string.Join(Environment.NewLine, lines.Prepend(
                T("Локальный сеанс · Уведомления PnP не доказывают физическое подключение.",
                    "Local session · PnP notifications do not prove physical connection.")))
        });
        UiTheme.Apply(form);
        form.ShowDialog(this);
    }
}
