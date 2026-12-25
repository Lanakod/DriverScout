using System.ComponentModel;
using System.Text;
using DriverScout.Core;

namespace DriverScout.App;

internal sealed partial class MainForm : Form
{
    private static readonly DeviceFilter?[] Filters =
        [DeviceFilter.Actionable, DeviceFilter.All, DeviceFilter.MissingDriver, null, DeviceFilter.Disabled, DeviceFilter.AllProblems, DeviceFilter.Unknown];

    private readonly Settings _settings;
    private readonly Labels _labels;
    private readonly Func<CancellationToken, Device[]> _scan;
    private readonly Func<CancellationToken, Device[]>? _scanRegistered;
    private readonly CancellationTokenSource _closing = new();
    private readonly ComputerInfo _computer;
    private readonly ComboBox _filter;
    private readonly TextBox _find = new() { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 8) };
    private readonly DeviceGrid _list;
    private readonly ConnectionTree _tree;
    private readonly Control _treeFrame;
    private readonly Control _tableFrame;
    private bool _connections;
    private Device[]? _indexedDevices;
    private TopologyIndex? _connectionsIndex;
    private Device? _previousDevice;
    private readonly System.Windows.Forms.Timer _searchDelay = new() { Interval = 150 };

    private void ConfigureSearch()
    {
        _searchDelay.Tick += (_, _) => Populate();
        _find.TextChanged += (_, _) =>
        {
            _searchDelay.Stop();
            if (_devices.Length >= 1000 && _find.TextLength > 0)
                _searchDelay.Start();
            else
                Populate();
        };
    }

    private void FlushSearch()
    {
        if (_searchDelay.Enabled)
            Populate();
    }
    private Device? SelectedDevice => _connections ? _tree.SelectedDevice : _list.SelectedDevice;

    private TopologyIndex Connections
    {
        get
        {
            if (_connectionsIndex is null || !ReferenceEquals(_indexedDevices, _devices))
            {
                _connectionsIndex = new TopologyIndex(_devices);
                _indexedDevices = _devices;
            }
            return _connectionsIndex;
        }
    }
    private readonly DeviceDetails _details;
    private readonly Panel _detailScroll;
    private readonly SplitContainer _split;
    private readonly StatCard[] _cards;
    private readonly ToolStripStatusLabel _status = new();
    private readonly ToolStripStatusLabel _unknown = new() { IsLink = true, Visible = false };
    private readonly ToolStripStatusLabel _visible = new() { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly ToolStripStatusLabel _notice = new() { TextAlign = ContentAlignment.MiddleRight, Visible = false };
    private readonly Button _refresh;
    private readonly Button _export;
    private readonly ContextMenuStrip _additional = new();
    private Bitmap? _logo;
    private Label _systemLabel = null!;
    private Size _initialSize;
    private Device[] _devices = [];
    private Device[] _visibleDevices = [];
    private DateTimeOffset? _scannedAt;
    private bool _scanning;
    private bool _hasScan;
    private bool _populating;
    private DeviceCounts _counts = new(0, 0, 0, 0, 0);
    private string? _selectedInstance;

    public MainForm(Settings settings, string? settingsError, Func<CancellationToken, Device[]> scan, ComputerInfo computer, bool manual, string? initialReport = null,
        Func<CancellationToken, Device[]>? scanRegistered = null)
    {
        _settings = settings;
        _labels = new(settings.Language);
        _scan = scan;
        _scanRegistered = scanRegistered;
        _computer = computer;
        _details = new DeviceDetails(_labels, computer, Notify, ShowUnknownDevices);
        _details.InstallationRequested += InstallationHistory;
        _details.CardRequested += CreateTicket;
        _details.MatchingIdRequested += id =>
        {
            using var form = new ManualForm(_labels, CurrentComputer, _settings, id);
            form.ShowDialog(this);
        };
        _details.SetProviders(settings);
        _detailScroll = Ui.Scroll(_details);
        _list = new DeviceGrid(_labels);
        _tree = new ConnectionTree(_labels);
        _tree.AfterSelect += (_, _) =>
        {
            if (!_populating && _connections)
                Detail();
        };
        _tableFrame = Ui.Field(_list);
        _treeFrame = Ui.Field(_tree);
        _treeFrame.Visible = false;
        Text = $"DriverScout {Program.Version}" + (settings.NoSaveSettings
            ? T(" · Без сохранения настроек", " · No settings saved") : "");
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new(480, 330);
        Size = new(Math.Clamp(settings.Width, 480, 4000), Math.Clamp(settings.Height, 330, 3000));

        _refresh = Ui.Button(T("Сканировать", "Scan"), async () => await ScanOrReturn(), Glyph.Refresh, Ui.ButtonStyle.Primary, compact: true);
        _export = Ui.Button(T("Экспорт", "Export"), Export, Glyph.Export, compact: true);
        _export.Enabled = false;
        var tools = Ui.Row(wrap: true);
        ConfigurePresence();
        AddDiagnosticActions();
        _additional.Items.Add(T("О программе", "About"), null, (_, _) => About());
        var more = Ui.Button("⋯", () => { }, compact: true);
        more.AccessibleName = T("Дополнительные действия", "More actions");
        more.Click += (_, _) =>
        {
            UiTheme.Apply(_additional);
            _additional.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
        };
        tools.Controls.AddRange([_refresh, Ui.Button(T("Открыть отчёт", "Open report"), async () => await OpenReport(), compact: true), Ui.Button(T("Ручной поиск", "Manual search"), Manual, Glyph.Search, compact: true), _export,
            Ui.Button(T("Настройки", "Settings"), Configure, Glyph.Settings, compact: true), more]);

        _filter = Ui.Combo(T("Фильтр устройств", "Device filter"));
        _filter.Dock = DockStyle.Fill;
        Ui.Choices(_filter, Filters, FilterName, settings.Filter);
        _find.AccessibleName = T("Поиск устройств", "Find devices");
        _find.PlaceholderText = T("Поиск устройств · Ctrl+F", "Find devices · Ctrl+F");
        _find.BorderStyle = BorderStyle.None;
        _find.Margin = Padding.Empty;
        var filters = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = Padding.Empty,
            ColumnStyles = { new(SizeType.Percent, 43), new(SizeType.Percent, 57) }
        };
        filters.Controls.Add(_filter, 0, 0);
        filters.Controls.Add(Ui.Field(_find, 3), 1, 0);

        _cards =
        [
            new(T("Всего устройств", "All devices"), () => SelectFilter(DeviceFilter.All)),
            new(T("Без драйвера", "Missing driver"), () => SelectFilter(DeviceFilter.MissingDriver), DeviceState.MissingDriver),
            new(T("Другие ошибки", "Other problems"), () => SelectFilter(null), DeviceState.Problem),
            new(T("Отключённые", "Disabled"), () => SelectFilter(DeviceFilter.Disabled), DeviceState.Disabled)
        ];
        _cards[^1].Margin = new(0, 0, 0, 6);
        var stats = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = _cards.Length,
            Margin = Padding.Empty
        };
        for (var index = 0; index < _cards.Length; index++)
        {
            stats.ColumnStyles.Add(new(SizeType.Percent, 25));
            stats.Controls.Add(_cards[index], index, 0);
        }

        _list.CellClick += (_, e) =>
        {
            if (!_populating && !_connections && e.RowIndex >= 0)
                _previousDevice = _list.SelectedDevice;
        };
        _tree.NodeMouseClick += (_, e) =>
        {
            if (!_populating && _connections && e.Node?.Tag is TopologyNode clicked)
                _previousDevice = clicked.Device;
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (!_populating)
                Detail();
        };
        _list.OrderChanged += Populate;
        var orderMenu = _list.OrderMenu();
        _byConnection.CheckedChanged += (_, _) => orderMenu.Enabled = !_connections;
        _additional.Items.Insert(0, orderMenu);
        _additional.Items.Insert(0, new ToolStripMenuItem(T("К родителю", "Go to parent"), null, (_, _) => GoToParent()));
        _additional.Items.Insert(0, _byConnection);
        _list.ContextMenuStrip = new ContextMenuStrip();
        _list.ContextMenuStrip.Items.Add(T("Раскрыть или свернуть группу", "Expand or collapse group"), null, (_, _) => ToggleGroup());
        _list.ContextMenuStrip.Items.Add(T("Массовые действия…", "Bulk actions…"), null, (_, _) => BulkActions());
        _list.ContextMenuStrip.Items.Add(T("Копировать выбранный ID", "Copy selected ID"), null, (_, _) => _details.CopySelected());
        _list.ContextMenuStrip.Items.Add(T("Копировать все Hardware IDs", "Copy all hardware IDs"), null, (_, _) => _details.CopyHardware());
        _list.ContextMenuStrip.Items.Add(T("Копировать поисковую ссылку", "Copy search link"), null, (_, _) => _details.CopyLink());
        _list.ContextMenuStrip.Items.Add(T("Создать карточку устройства", "Create support card"), null, (_, _) => CreateTicket());
        _list.ContextMenuStrip.Items.Add(T("История установки…", "Installation history…"), null, (_, _) => InstallationHistory());
        _list.ContextMenuStrip.Items.Add(_list.OrderMenu());
        _list.ContextMenuStrip.Opening += (_, e) =>
        {
            e.Cancel = _list.SelectedDevice is null;
            _list.ContextMenuStrip.Items[0].Enabled = _list.CanToggleGroup;
        };
        _list.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ToggleGroup(); };
        UiTheme.Apply(_list.ContextMenuStrip);
        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Width = 900,
            SplitterDistance = 288,
            SplitterWidth = 8,
            Panel1MinSize = 152,
            Panel2MinSize = 236,
            Margin = Padding.Empty
        };
        _split.Panel1.Controls.Add(_tableFrame);
        _split.Panel1.Controls.Add(_treeFrame);
        _split.Panel2.Controls.Add(_detailScroll);

        var statusBar = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = true, ShowItemToolTips = true, Margin = Padding.Empty };
        _unknown.Click += (_, _) => ShowUnknownDevices();
        statusBar.Items.AddRange([_status, _unknown, _notice, _visible]);
        var content = Ui.Stack(10);
        var headerRow = new RowStyle(SizeType.Absolute, 72);
        content.RowCount++;
        content.RowStyles.Add(headerRow);
        content.Controls.Add(Header(tools, headerRow), 0, 0);
        _source = Ui.Label("", Ui.TextStyle.Heading);
        _source.Visible = false;
        Ui.Wrap(_source, content, 4);
        content.Add(_source);
        _freshness = Ui.Label("", Ui.TextStyle.Heading);
        _freshness.Visible = false;
        Ui.Wrap(_freshness, content, 4);
        content.Add(_freshness);
        content.Add(stats);
        content.Add(filters);
        content.Add(ConnectionBar());
        content.Add(_split, SizeType.Percent, 100);
        content.Add(statusBar);
        // Use the normal split layout whenever it fits. On short screens preserve a usable
        // device area and let the window scroll instead of clipping the focused control.
        var viewport = Ui.Scroll(content);
        content.Dock = DockStyle.Top;
        void FitContent()
        {
            var height = viewport.ClientSize.Height;
            var minimum = Ui.Dip(this, viewport.ClientSize.Width < Ui.Dip(this, 750) ? 495 : 420);
            content.Height = Math.Max(height, minimum);
        }
        viewport.Resize += (_, _) => FitContent();
        DpiChanged += (_, _) => FitContent();
        Controls.Add(viewport);
        FitContent();
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = DroppedPaths(e) is { Length: 1 } && !_scanning && !_importing
            ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += async (_, e) => { if (DroppedPaths(e) is [var path]) await OpenReport(path); };
        UiTheme.Apply(this);
        SystemColorsChanged += (_, _) =>
        {
            UiTheme.Apply(this);
            UiTheme.Apply(_list.ContextMenuStrip!);
            _list.ResizeMetrics();
            UpdateFreshness();
            UpdateUnknownLink();
            Detail();
        };

        _status.Text = T("Готово", "Ready");
        if (settingsError is not null)
        {
            Notify(T("Настройки не прочитаны.", "Could not read settings."));
            _notice.ToolTipText = settingsError;
        }
        _filter.SelectedIndexChanged += (_, _) => Populate();
        ConfigureSearch();
        Shown += async (_, _) =>
        {
            BeginMonitoring();
            _list.ResizeMetrics();
            _initialSize = Size;
            var splitter = (int)(_split.ClientSize.Width * .32);
            var maximum = _split.ClientSize.Width - _split.Panel2MinSize - _split.SplitterWidth;
            if (maximum >= _split.Panel1MinSize)
                _split.SplitterDistance = Math.Clamp(splitter, _split.Panel1MinSize, maximum);
            Populate();
            if (initialReport is not null)
                await OpenReport(initialReport);
            else if (manual)
                Manual();
            else
                await Rescan();
        };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        Size = new(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
    }

    private Control Header(FlowLayoutPanel tools, RowStyle headerRow)
    {
        var header = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new(0, 0, 0, 12),
            ColumnStyles = { new(SizeType.AutoSize), new(SizeType.Percent, 100) }
        };
        using var icon = Icon is null ? null : new Icon(Icon, 48, 48);
        _logo = icon?.ToBitmap();
        header.Controls.Add(new PictureBox
        {
            Image = _logo,
            Size = new(42, 42),
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new(0, 4, 12, 0),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            TabStop = false
        }, 0, 0);
        var text = Ui.Stack();
        text.AutoSize = true;
        text.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var line = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ColumnCount = 3,
            ColumnStyles = { new(SizeType.AutoSize), new(SizeType.AutoSize), new(SizeType.Percent, 100) }
        };
        var title = Ui.Label("DriverScout", Ui.TextStyle.Title);
        title.Margin = new(0, 0, 8, 0);
        var version = Ui.Label(Program.Version, Ui.TextStyle.Muted);
        version.Margin = new(0, 0, 0, 0);
        line.Controls.Add(title, 0, 0);
        line.Controls.Add(version, 1, 0);
        text.Add(line);
        _systemLabel = Ui.Label(ComputerLine(_computer), Ui.TextStyle.Muted);
        Ui.Wrap(_systemLabel, header, 64);
        text.Add(_systemLabel);
        header.Controls.Add(text, 1, 0);
        var band = Ui.Row(wrap: true);
        header.AutoSize = false;
        header.Dock = DockStyle.None;
        tools.AutoSize = false;
        tools.Dock = DockStyle.None;
        band.Controls.AddRange([header, tools]);
        var logo = header.GetControlFromPosition(0, 0)!;
        var arranging = false;
        void Arrange()
        {
            var width = band.ClientSize.Width;
            if (arranging || width <= 0)
                return;
            arranging = true;
            try
            {
                var buttons = tools.Controls.Cast<Control>().Select(button =>
                {
                    var preferred = button.GetPreferredSize(Size.Empty);
                    return new Size(preferred.Width + button.Margin.Horizontal, preferred.Height + button.Margin.Vertical);
                }).ToArray();
                var toolbarWidth = buttons.Sum(button => button.Width) + Ui.Dip(band, 8);
                var wide = width >= toolbarWidth + Ui.Dip(band, 400);
                var headWidth = wide ? width - toolbarWidth - Ui.Dip(band, 8) : width;
                var toolWidth = wide ? toolbarWidth : width;
                var available = Math.Max(1, headWidth - logo.Width - logo.Margin.Horizontal);
                var subtitleHeight = TextRenderer.MeasureText(_systemLabel.Text, _systemLabel.Font,
                    new Size(available, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                var titleHeight = Math.Max(title.PreferredHeight + title.Margin.Vertical, version.PreferredHeight + version.Margin.Vertical);
                var headHeight = Math.Max(logo.Height + logo.Margin.Vertical, titleHeight + subtitleHeight + _systemLabel.Margin.Vertical);
                var toolHeight = wide ? buttons.Max(button => button.Height) : tools.GetPreferredSize(new Size(toolWidth, 0)).Height;
                header.Size = new(headWidth, headHeight);
                tools.Size = new(toolWidth, toolHeight);
                var brandRow = headHeight + header.Margin.Vertical;
                var height = wide ? Math.Max(brandRow, toolHeight) : brandRow + toolHeight;
                if (headerRow.Height != height)
                {
                    headerRow.Height = height;
                    if (band.IsHandleCreated)
                        band.BeginInvoke(() => band.Parent?.PerformLayout());
                }
            }
            finally
            {
                arranging = false;
            }
        }
        _systemLabel.TextChanged += (_, _) => Arrange();
        band.ClientSizeChanged += (_, _) => Arrange();
        band.DpiChangedAfterParent += (_, _) => Arrange();
        band.Layout += (_, _) => Arrange();
        return band;
    }

    private string T(string ru, string en) => _labels.T(ru, en);
    private string FilterName(DeviceFilter? filter) => filter.HasValue ? _labels.Filter(filter.Value) : T("Другие ошибки", "Other problems");
    private void SelectFilter(DeviceFilter? filter) => _filter.SelectedIndex = Array.IndexOf(Filters, filter);

    private void Notify(string message)
    {
        _showingComparison = false;
        _notice.Text = message;
        _notice.ToolTipText = message;
        _notice.Visible = message.Length > 0;
    }

    private async Task Rescan(bool automatic = false)
    {
        if (_scanning || _importing || _openedReport is not null)
            return;
        if (!_session.TryBegin(automatic, _openedReport is null, !automatic || _session.Delay == 0))
        {
            ScheduleRefresh();
            return;
        }
        var registered = _presenceView != PresenceView.Present;
        var coverage = registered ? ScanCoverage.AllRegistered : ScanCoverage.PresentOnly;
        _scanning = true;
        _debounce.Stop();
        UpdatePresenceMenu();
        UpdateFreshness();
        _refresh.Enabled = false;
        _export.Enabled = false;
        Notify("");
        _status.Text = _hasScan ? T("Повторное сканирование…", "Rescanning…") : T("Сканирование устройств…", "Scanning devices…");
        if (!_hasScan)
            Detail();
        var attemptedAt = DateTimeOffset.UtcNow;
        try
        {
            var token = _closing.Token;
            var baseline = _history.Baseline;
            var restoreSelection = _previousDevice?.InstanceId ?? _selectedInstance;
            var (snapshot, diff) = await Task.Run(() =>
            {
                var reader = registered ? _scanRegistered ?? throw new IOException("Registered device scan unavailable.") : _scan;
                var devices = HardwareCatalog.Enrich(reader(token), token);
                var current = new DiagnosticSnapshot(_computer, devices, ReportScope.All, true, true, attemptedAt, Program.Version)
                {
                    ScanCoverage = coverage,
                    SnapshotFreshness = _session.Monitoring ? SnapshotFreshness.Current : SnapshotFreshness.Unknown
                };
                return (current, baseline is null ? null : SnapshotComparison.Compare(baseline, current, token));
            }, token);
            if (IsDisposed || token.IsCancellationRequested)
                return;
            _session.Finish(true, ReferenceEquals(baseline, _history.Baseline) ? diff : null);
            snapshot = _session.Describe(snapshot);
            _session.Confirm(_history.Latest, snapshot);
            RememberLocalScan(snapshot);
            _devices = snapshot.Devices as Device[] ?? snapshot.Devices.ToArray();
            if (restoreSelection is { Length: > 0 } selected)
                _previousDevice = Connections.Find(selected)?.Device;
            _scannedAt = snapshot.ScannedAt;
            _hasScan = true;
            UpdateFreshness();
            Populate();
            if (_session.CurrentComparison is { } comparison)
            {
                Notify(comparison.Summary(_labels));
                _showingComparison = true;
                InvalidateStaleComparison();
            }
            _status.Text = T("Сканирование завершено", "Scan complete");
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (!IsDisposed)
            {
                var failure = ex switch
                {
                    Win32Exception native => new FailedScan(attemptedAt, ScanFailureReason.WindowsApi, native.NativeErrorCode),
                    UnauthorizedAccessException => new FailedScan(attemptedAt, ScanFailureReason.AccessDenied),
                    IOException => new FailedScan(attemptedAt, ScanFailureReason.DataRead),
                    _ => new FailedScan(attemptedAt, ScanFailureReason.InvalidData)
                };
                _history.RecordFailure(failure);
                UpdateFreshness();
                _status.Text = _hasScan ? T("Ошибка сканирования · Снимок устарел", "Scan failed · Snapshot is stale") :
                    T("Ошибка сканирования", "Scan failed");
                _status.ToolTipText = ex.Message;
                Detail();
            }
        }
        finally
        {
            _session.Finish(false);
            _scanning = false;
            if (!IsDisposed && !_shuttingDown)
            {
                _refresh.Enabled = true;
                _export.Enabled = _hasScan;
                UpdatePresenceMenu();
                UpdateFreshness();
                ScheduleRefresh();
            }
        }
    }

    private void Populate()
    {
        _searchDelay.Stop();
        var filter = Ui.Value<DeviceFilter?>(_filter, DeviceFilter.Actionable);
        var query = _find.Text.Trim();
        var scoped = _devices.Where(InView).ToArray();
        var devices = scoped.Where(device => (filter.HasValue ? device.Matches(filter.Value) :
                !device.IsAbsent && device.Status.State == DeviceState.Problem) &&
            Matches(device, query)).ToArray();
        _populating = true;
        try
        {
            _visibleDevices = devices;
            if (_connections)
                _tree.Display(Connections, devices, _previousDevice is { } previous && Connections.Lookup(previous) is not null
                    ? previous : Connections.Find(_selectedInstance ?? "")?.Device);
            else
                _list.SetDevices(devices, _selectedInstance, _grouped, _processed, _previousDevice);
        }
        finally
        {
            _populating = false;
        }

        _counts = DeviceCounts.FromRows(scoped);
        UpdateUnknownLink();
        _cards[0].SetCaption(_openedReport is null ? T("Всего устройств", "All devices") : T("В отчёте", "In report"));
        _cards[0].UpdateCount(_counts.Total, filter == DeviceFilter.All);
        _cards[1].UpdateCount(_counts.MissingDriver, filter == DeviceFilter.MissingDriver);
        _cards[2].UpdateCount(_counts.OtherProblems, filter is null);
        _cards[3].UpdateCount(_counts.Disabled, filter == DeviceFilter.Disabled);
        _visible.Text = _visible.ToolTipText = Summary(devices.Length);
        Detail(rebuilding: true);
        UpdateParentAction();
    }

    private bool Matches(Device d, string query)
    {
        bool Contains(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        if (query.Length == 0 || Contains(_list.DeviceName(d)) || Contains(d.Description) ||
            Contains(d.Manufacturer) || Contains(d.Class) || Contains(d.InstanceId) ||
            Contains(d.Status.ProblemCode?.ToString()) || Contains(d.Identification?.Model) ||
            Contains(d.Identification?.Vendor) || Contains(d.Identification?.Subsystem))
            return true;
        foreach (var id in d.HardwareIds)
            if (Contains(id))
                return true;
        foreach (var id in d.CompatibleIds)
            if (Contains(id))
                return true;
        return false;
    }

    private void Detail(bool rebuilding = false)
    {
        var device = SelectedDevice;
        // A temporary fallback while a query hides the target isn't a user selection.
        if (!rebuilding || _previousDevice is null)
            _previousDevice = device;
        if (device is not null && device.InstanceId != _selectedInstance)
        {
            _selectedInstance = device.InstanceId;
            _detailScroll.AutoScrollPosition = Point.Empty;
        }

        var statusReview = device is null && _hasScan && _visibleDevices.Length == 0 &&
            string.IsNullOrWhiteSpace(_find.Text) && _counts.NeedsStatusReview;
        string empty;
        if (!_hasScan)
            empty = _history.Failure is not null ? T("Не удалось просканировать устройства. Повторите попытку.", "Could not scan devices. Try again.")
                : _scanning ? T("Ожидаем сведения об устройствах…", "Reading device information…")
                : T("Запустите сканирование, чтобы увидеть устройства.", "Run a scan to see your devices.");
        else if (!string.IsNullOrWhiteSpace(_find.Text) && _visibleDevices.Length == 0)
            empty = T("По этому запросу ничего не найдено.", "No devices match this search.");
        else if (_visibleDevices.Length > 0)
            empty = T("Выберите устройство в списке.", "Select a device from the list.");
        else if (statusReview)
            empty = T($"Не удалось проверить статус устройств: {_counts.StatusUnavailable}.",
                $"Devices with unavailable status: {_counts.StatusUnavailable}.");
        else if (Ui.Value<DeviceFilter?>(_filter, DeviceFilter.Actionable) == DeviceFilter.Actionable &&
            _counts.MissingDriver == 0 && _counts.OtherProblems == 0)
            empty = T("Нет устройств, требующих внимания.", "No devices require attention.");
        else
            empty = T("Нет устройств по этому фильтру.", "No devices match this filter.");

        _details.SetDevice(device is null ? null : WithHistory(device), empty, _settings.PreferredId, statusReview,
            device is null ? null : Connections.Lookup(device));
    }

    private void Manual()
    {
        using var form = new ManualForm(_labels, new("", "", "", ""), _settings);
        form.ShowDialog(this);
    }

    private void Configure()
    {
        using var form = new SettingsForm(_labels, _settings);
        if (form.ShowDialog(this) != DialogResult.OK)
            return;
        _details.SetProviders(_settings);
        Ui.Choices(_filter, Filters, FilterName, _settings.Filter);
        Populate();
        SaveSettings();
        if (_settings.Language != (_labels.English ? "en" : "ru"))
            Notify(T("Язык изменится при следующем запуске.", "Language changes on next launch."));
    }

    private void SaveSettings()
    {
        try
        {
            var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            _settings.Width = (int)Math.Round(size.Width * (96d / DeviceDpi));
            _settings.Height = (int)Math.Round(size.Height * (96d / DeviceDpi));
            _settings.Save(Program.SettingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(T("Не удалось записать настройки.", "Could not save settings."));
            _notice.ToolTipText = ex.Message;
            if (!Disposing && !_closing.IsCancellationRequested)
                Ui.Error(this, _notice.Text + "\n" + ex.Message);
        }
    }

    private void About()
    {
        using var dialog = new AboutForm(_labels, _logo);
        dialog.ShowDialog(this);
    }

    private void Export()
    {
        if (!_export.Enabled)
            return;
        FlushSearch();
        using var options = new ExportOptions(_labels, _openedReport is null ? ReportScope.Actionable : ReportScope.All, ExportSnapshot);
        if (options.ShowDialog(this) != DialogResult.OK)
            return;

        using var dialog = new SaveFileDialog
        {
            FileName = "driverscout-report",
            Filter = "HTML (*.html)|*.html|TXT (*.txt)|*.txt|CSV (*.csv)|*.csv|JSON (*.json)|*.json",
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var format = dialog.FilterIndex switch { 2 => ReportFormat.Text, 3 => ReportFormat.Csv, 4 => ReportFormat.Json, _ => ReportFormat.Html };
        try
        {
            File.WriteAllText(dialog.FileName,
                RenderReport(format, options.Scope, options.IncludeInstance, _visibleDevices,
                    includeDriverKey: options.IncludeDriverKey, includeCustomProviders: options.IncludeCustomProviders,
                    includeLogExcerpt: options.IncludeLogExcerpt),
                new UTF8Encoding(format == ReportFormat.Csv));
            Notify(T("Отчёт сохранён.", "Report saved."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.Error(this, T("Ошибка экспорта.", "Export failed.") + "\n" + ex.Message);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.T: _byConnection.PerformClick(); return true;
            case Keys.Alt | Keys.Up: GoToParent(); return true;
            case Keys.Control | Keys.J when _journal.Enabled: _journal.PerformClick(); return true;
            case Keys.Control | Keys.Shift | Keys.P when _presenceChoice.Enabled:
                _presenceChoice.ShowDropDown(); return true;
            case Keys.Enter when _find.Focused:
                FlushSearch();
                Detail();
                (_connections ? (Control)_tree : _list).Focus();
                return true;
            case Keys.F5: _ = ScanOrReturn(); return true;
            case Keys.Control | Keys.O: _ = OpenReport(); return true;
            case Keys.Enter when _list.ContainsFocus && _list.CanToggleGroup: ToggleGroup(); return true;
            case Keys.Control | Keys.F: _find.Focus(); _find.SelectAll(); return true;
            case Keys.Control | Keys.C when !Ui.HasTextSelection(this):
                _details.CopySelected(); return true;
            case Keys.Control | Keys.S: Export(); return true;
            default: return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel)
            return;
        StopMonitoring();
        _closing.Cancel();
        var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
        if (_initialSize != Size.Empty && size != _initialSize)
            SaveSettings();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchDelay.Dispose();
            StopMonitoring();
            _closing.Dispose();
            _list.ContextMenuStrip?.Dispose();
            _additional.Dispose();
            _logo?.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
