using DriverScout.Core;

namespace DriverScout.App;

internal sealed partial class MainForm
{
    private Label _source = null!;
    private DiagnosticSnapshot? _openedReport;
    private DiagnosticSnapshot? _localSnapshot;
    private DiagnosticSnapshot? _baseline;
    private SnapshotDiff? _localDiff;
    private ToolStripMenuItem _multiple = null!;
    private readonly HashSet<Device> _processed = new(ReferenceEqualityComparer.Instance);
    private bool _importing;
    private bool _grouped;

    private ComputerInfo CurrentComputer => _openedReport?.Computer ?? _computer;
    private DiagnosticSnapshot? CurrentSnapshot => _openedReport ?? _localSnapshot;

    private void AddDiagnosticActions()
    {
        _additional.Items.Add(T("Локальный компьютер", "Local computer"), null, async (_, _) => await ScanOrReturn());
        _additional.Items.Add(T("Сравнить", "Compare"), null, async (_, _) => await CompareCurrent());
        _additional.Items.Add(T("Сравнить два отчёта…", "Compare two reports…"), null, async (_, _) => await CompareReports());
        _additional.Items.Add(T("Сохранить базовый снимок", "Save baseline snapshot"), null, (_, _) =>
        {
            if (_openedReport is null && _localSnapshot is not null && !_scanning)
            {
                _baseline = _localSnapshot;
                _localDiff = null;
                Notify(T("Базовый снимок сохранён в памяти.", "Baseline snapshot saved in memory."));
            }
        });
        _additional.Items.Add(T("Сбросить сравнение", "Reset comparison"), null, (_, _) =>
        {
            _baseline = null;
            _localDiff = null;
            Notify(T("Базовый снимок сброшен.", "Baseline snapshot cleared."));
        });
        _additional.Items.Add(new ToolStripSeparator());
        AddToggle(T("Группировать одинаковые устройства", "Group identical devices"), enabled =>
        {
            _grouped = enabled;
            _list.ClearExpanded();
            Populate();
        });
        _multiple = AddToggle(T("Выбор нескольких устройств", "Multiple selection"), enabled => _list.MultiSelect = enabled);
        _additional.Items.Add(T("Выбрать все без драйвера", "Select all missing drivers"), null, (_, _) => SelectMissing());
        _additional.Items.Add(T("Массовые действия…", "Bulk actions…"), null, (_, _) => BulkActions());
        _additional.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem AddToggle(string title, Action<bool> set)
        {
            var item = new ToolStripMenuItem(title) { CheckOnClick = true };
            item.CheckedChanged += (_, _) => set(item.Checked);
            _additional.Items.Add(item);
            return item;
        }
    }

    private static string[]? DroppedPaths(DragEventArgs e) => e.Data?.GetData(DataFormats.FileDrop) is string[] paths &&
        paths is [var path] && Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ? paths : null;

    private string? ChooseReport(string title)
    {
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "JSON (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task OpenReport(string? path = null)
    {
        if (_scanning || _importing)
            return;
        path ??= ChooseReport(T("Открыть отчёт", "Open report"));
        if (path is null)
            return;
        _importing = true;
        _refresh.Enabled = false;
        try
        {
            var report = await LoadReport(path);
            if (report is null || IsDisposed)
                return;
            _openedReport = report;
            _source.Text = SourceLine(report, path);
            _source.Visible = true;
            _refresh.Text = _refresh.AccessibleName = T("Локальный компьютер", "Local computer");
            ApplySnapshot(report);
            Notify("");
            _status.Text = T("Импортированный снимок · Данные на момент отчёта",
                "Imported snapshot · Data captured in the report");
            _status.ToolTipText = _status.Text;
        }
        finally
        {
            _importing = false;
            if (!IsDisposed)
                _refresh.Enabled = true;
        }
    }

    private async Task<DiagnosticSnapshot?> LoadReport(string path)
    {
        try
        {
            var token = _closing.Token;
            return await Task.Run(() => ReportImport.ReadAsync(path, token), token);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            return null;
        }
        catch (ReportImportException ex)
        {
            if (!IsDisposed)
                Ui.Error(this, ex.Describe(_labels));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!IsDisposed)
                Ui.Error(this, T("Не удалось прочитать отчёт.", "Could not read the report.") + "\n" + ex.Message);
        }
        return null;
    }

    private string SourceLine(DiagnosticSnapshot snapshot, string path)
    {
        var scope = ScopeName(snapshot.Scope);
        if (snapshot.EffectiveOriginalScope != snapshot.Scope)
            scope += " / " + ScopeName(snapshot.EffectiveOriginalScope);
        var date = snapshot.ScannedAt?.ToString("yyyy-MM-dd HH:mm zzz") ?? T("дата неизвестна", "date unknown");
        var version = snapshot.AppVersion ?? T("версия неизвестна", "version unknown");
        var originalVersion = snapshot.EffectiveOriginalVersion is { } original && original != version ? " / " + Trim(original) : "";
        var completeness = snapshot.IsComplete ? T("полный", "complete") : T("неполный", "partial");
        return $"{T("Отчёт", "Report")}: {Trim(Path.GetFileName(path))} · {Trim(version)}{originalVersion} · {date} · {scope} · {completeness}";
    }

    private string ScopeName(ReportScope scope) => scope switch
    {
        ReportScope.MissingDriver => T("Без драйвера", "Missing drivers"),
        ReportScope.Actionable => T("Требуют внимания", "Actionable"),
        ReportScope.AllProblems => T("Все проблемы", "All problems"),
        ReportScope.CurrentFilter => T("Выборка", "Selection"),
        _ => T("Все записи", "All records")
    };

    private static string Trim(string value) => value.Length > 90 ? value[..87] + "…" : value;

    private static string ComputerLine(ComputerInfo computer) =>
        string.Join("  ·  ", new[] { computer.Windows, computer.Architecture, computer.Manufacturer, computer.Model }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Select(Trim));

    private async Task ScanOrReturn()
    {
        if (_importing || _scanning)
            return;
        if (_openedReport is null)
        {
            await Rescan();
            return;
        }

        _openedReport = null;
        _source.Visible = false;
        _refresh.Text = _refresh.AccessibleName = T("Сканировать", "Scan");
        ApplySnapshot(_localSnapshot);
        _status.Text = _localSnapshot is null ? T("Готово", "Ready") : T("Локальный снимок", "Local snapshot");
        _status.ToolTipText = _status.Text;
        if (_localSnapshot is null)
            await Rescan();
    }

    private void ApplySnapshot(DiagnosticSnapshot? snapshot)
    {
        _devices = snapshot?.Devices as Device[] ?? snapshot?.Devices.ToArray() ?? [];
        _scannedAt = snapshot?.ScannedAt;
        _hasScan = snapshot is not null;
        _scanFailed = false;
        _export.Enabled = _hasScan;
        _selectedInstance = null;
        _details.SetDevice(null, "", _settings.PreferredId);
        _details.SetComputer(CurrentComputer);
        _systemLabel.Text = ComputerLine(CurrentComputer);
        _detailScroll.AutoScrollPosition = Point.Empty;
        _processed.Clear();
        _list.ClearExpanded();
        _find.Clear();
        if (snapshot?.Imported == true)
            SelectFilter(DeviceFilter.All);
        else
            SelectFilter(_settings.Filter);
        Populate();
    }

    private void RememberLocalScan(DiagnosticSnapshot next, SnapshotDiff? diff)
    {
        if (_localSnapshot is not null && _processed.Count > 0)
        {
            var done = _processed.Select(device => device.InstanceId).Where(id => id.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _processed.Clear();
            _processed.UnionWith(next.Devices.Where(device => done.Contains(device.InstanceId)));
        }
        _list.ClearExpanded();
        _localSnapshot = next;
        _baseline ??= next;
        _localDiff = diff;
        if (diff is not null)
            Notify(diff.Summary(_labels));
    }

    private async Task CompareCurrent()
    {
        if (_scanning || _importing)
            return;
        if (_openedReport is { } opened)
        {
            if (ChooseReport(T("Предыдущий отчёт", "Earlier report")) is { } path && await LoadReport(path) is { } earlier)
                await ShowDiff(earlier, opened);
            return;
        }
        if (_baseline is null || _localSnapshot is null || ReferenceEquals(_baseline, _localSnapshot))
        {
            Notify(T("Для сравнения нужен повторный скан.", "Rescan to compare with the baseline."));
            return;
        }
        if (_localDiff is { } diff)
        {
            using var dialog = new ComparisonForm(_labels, diff);
            dialog.ShowDialog(this);
        }
        else
            await ShowDiff(_baseline, _localSnapshot);
    }

    private async Task CompareReports()
    {
        if (_importing || _scanning)
            return;
        if (ChooseReport(T("Предыдущий отчёт", "Earlier report")) is not { } before ||
            ChooseReport(T("Текущий отчёт", "Later report")) is not { } after)
            return;
        if (await LoadReport(before) is { } first && await LoadReport(after) is { } second)
            await ShowDiff(first, second);
    }

    private async Task ShowDiff(DiagnosticSnapshot before, DiagnosticSnapshot after)
    {
        try
        {
            var token = _closing.Token;
            var diff = await Task.Run(() => SnapshotComparison.Compare(before, after, token), token);
            if (!IsDisposed)
            {
                using var dialog = new ComparisonForm(_labels, diff);
                dialog.ShowDialog(this);
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
    }

    private string RenderReport(ReportFormat format, ReportScope scope, bool includeInstance, IReadOnlyList<Device> selection,
        bool deduplicateLinks = false) =>
        Reports.Render(format, CurrentComputer, _devices, _settings.Providers(), _labels, includeInstance,
            new(scope, Program.Version, _scannedAt, SearchTarget.Resolve(CurrentComputer), selection, CurrentSnapshot, deduplicateLinks));

    private void ToggleGroup()
    {
        if (!_list.CanToggleGroup)
            return;
        _list.ToggleGroup();
        Populate();
    }

    private void SelectMissing()
    {
        if (!_hasScan)
            return;
        _multiple.Checked = true;
        _find.Clear();
        SelectFilter(DeviceFilter.MissingDriver);
        _populating = true;
        try { _list.SelectAllRows(); }
        finally { _populating = false; }
        Detail();
    }

    private void BulkActions()
    {
        var selected = _list.SelectedDevices;
        if (selected.Count == 0)
        {
            Notify(T("Выберите устройства.", "Select devices first."));
            return;
        }

        using var dialog = new BulkForm(_labels, selected, _processed, CurrentComputer, _settings.Providers(),
            () => RenderReport(ReportFormat.Html, ReportScope.CurrentFilter, false, selected, deduplicateLinks: true));
        dialog.ShowDialog(this);
        Populate();
    }
}
