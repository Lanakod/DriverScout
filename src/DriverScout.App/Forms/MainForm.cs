using System.ComponentModel;
using System.Text;
using DriverScout.Core;

namespace DriverScout.App;

internal sealed class MainForm : Form
{
    private static readonly DeviceFilter?[] Filters =
        [DeviceFilter.Actionable, DeviceFilter.All, DeviceFilter.MissingDriver, null, DeviceFilter.Disabled, DeviceFilter.AllProblems];

    private readonly Settings _settings;
    private readonly Labels _labels;
    private readonly Func<CancellationToken, Device[]> _scan;
    private readonly CancellationTokenSource _closing = new();
    private readonly ComputerInfo _computer;
    private readonly ComboBox _filter;
    private readonly TextBox _find = new() { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 8) };
    private readonly DeviceGrid _list;
    private readonly DeviceDetails _details;
    private readonly Panel _detailScroll;
    private readonly SplitContainer _split;
    private readonly StatCard[] _cards;
    private readonly ToolStripStatusLabel _status = new();
    private readonly ToolStripStatusLabel _visible = new() { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly ToolStripStatusLabel _notice = new() { TextAlign = ContentAlignment.MiddleRight, Visible = false };
    private readonly Button _refresh;
    private readonly Button _export;
    private readonly ContextMenuStrip _additional = new();
    private Bitmap? _logo;
    private Size _initialSize;
    private Device[] _devices = [];
    private bool _scanning;
    private bool _hasScan;
    private bool _populating;
    private bool _scanFailed;
    private string? _selectedInstance;

    public MainForm(Settings settings, string? settingsError, Func<CancellationToken, Device[]> scan, ComputerInfo computer, bool manual)
    {
        _settings = settings;
        _labels = new(settings.Language);
        _scan = scan;
        _computer = computer;
        _details = new DeviceDetails(_labels, computer, Notify);
        _details.SetProviders(settings);
        _detailScroll = Ui.Scroll(_details);
        _list = new DeviceGrid(_labels);
        Text = $"DriverScout {Program.Version}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new(480, 330);
        Size = new(Math.Clamp(settings.Width, 480, 4000), Math.Clamp(settings.Height, 330, 3000));

        _refresh = Ui.Button(T("Сканировать", "Scan"), async () => await Rescan(), Glyph.Refresh, Ui.ButtonStyle.Primary, compact: true);
        _export = Ui.Button(T("Экспорт", "Export"), Export, Glyph.Export, compact: true);
        _export.Enabled = false;
        var tools = Ui.Row(wrap: true);
        _additional.Items.Add(T("О программе", "About"), null, (_, _) => About());
        var more = Ui.Button("⋯", () => { }, compact: true);
        more.AccessibleName = T("Дополнительные действия", "More actions");
        more.Click += (_, _) =>
        {
            UiTheme.Apply(_additional);
            _additional.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
        };
        tools.Controls.AddRange([_refresh, Ui.Button(T("Ручной поиск", "Manual search"), Manual, Glyph.Search, compact: true), _export,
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

        _list.SelectionChanged += (_, _) =>
        {
            if (!_populating)
                Detail();
        };
        _list.ContextMenuStrip = new ContextMenuStrip();
        _list.ContextMenuStrip.Items.Add(T("Копировать выбранный ID", "Copy selected ID"), null, (_, _) => _details.CopySelected());
        _list.ContextMenuStrip.Items.Add(T("Копировать все Hardware IDs", "Copy all hardware IDs"), null, (_, _) => _details.CopyHardware());
        _list.ContextMenuStrip.Items.Add(T("Копировать поисковую ссылку", "Copy search link"), null, (_, _) => _details.CopyLink());
        _list.ContextMenuStrip.Opening += (_, e) => e.Cancel = _list.SelectedDevice is null;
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
        _split.Panel1.Controls.Add(Ui.Field(_list));
        _split.Panel2.Controls.Add(_detailScroll);

        var statusBar = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = true, ShowItemToolTips = true, Margin = Padding.Empty };
        statusBar.Items.AddRange([_status, _notice, _visible]);
        var content = Ui.Stack(12);
        var headerRow = new RowStyle(SizeType.Absolute, 72);
        content.RowCount++;
        content.RowStyles.Add(headerRow);
        content.Controls.Add(Header(tools, headerRow), 0, 0);
        content.Add(stats);
        content.Add(filters);
        content.Add(_split, SizeType.Percent, 100);
        content.Add(statusBar);
        Controls.Add(content);
        UiTheme.Apply(this);
        SystemColorsChanged += (_, _) =>
        {
            UiTheme.Apply(this);
            UiTheme.Apply(_list.ContextMenuStrip!);
            _list.ResizeMetrics();
            Detail();
        };

        _status.Text = T("Готово", "Ready");
        if (settingsError is not null)
        {
            Notify(T("Настройки не прочитаны.", "Could not read settings."));
            _notice.ToolTipText = settingsError;
        }
        _filter.SelectedIndexChanged += (_, _) => Populate();
        _find.TextChanged += (_, _) => Populate();
        Shown += async (_, _) =>
        {
            _list.ResizeMetrics();
            _initialSize = Size;
            var splitter = (int)(_split.ClientSize.Width * .32);
            var maximum = _split.ClientSize.Width - _split.Panel2MinSize - _split.SplitterWidth;
            if (maximum >= _split.Panel1MinSize)
                _split.SplitterDistance = Math.Clamp(splitter, _split.Panel1MinSize, maximum);
            Populate();
            if (manual)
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
        var system = string.Join("  ·  ", new[] { _computer.Windows, _computer.Architecture,
            _computer.Manufacturer, _computer.Model }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var systemLabel = Ui.Label(system, Ui.TextStyle.Muted);
        Ui.Wrap(systemLabel, header, 64);
        text.Add(systemLabel);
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
                var subtitleHeight = TextRenderer.MeasureText(systemLabel.Text, systemLabel.Font,
                    new Size(available, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                var titleHeight = Math.Max(title.PreferredHeight + title.Margin.Vertical, version.PreferredHeight + version.Margin.Vertical);
                var headHeight = Math.Max(logo.Height + logo.Margin.Vertical, titleHeight + subtitleHeight + systemLabel.Margin.Vertical);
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
        _notice.Text = message;
        _notice.ToolTipText = message;
        _notice.Visible = message.Length > 0;
    }

    private async Task Rescan()
    {
        if (_scanning)
            return;
        _scanning = true;
        _refresh.Enabled = false;
        _export.Enabled = false;
        Notify("");
        _status.Text = _hasScan ? T("Повторное сканирование…", "Rescanning…") : T("Сканирование устройств…", "Scanning devices…");
        if (!_hasScan)
            Detail();
        try
        {
            var token = _closing.Token;
            var devices = await Task.Run(() => _scan(token), token);
            if (IsDisposed || token.IsCancellationRequested)
                return;
            _devices = devices;
            _hasScan = true;
            _scanFailed = false;
            Populate();
            var unavailable = devices.Count(d => d.Status.State == DeviceState.Unknown);
            _status.Text = unavailable == 0 ? T("Сканирование завершено", "Scan complete") :
                T($"Сканирование завершено · Статус недоступен: {unavailable}", $"Scan complete · Status unavailable: {unavailable}");
            _status.ToolTipText = T("Сканирование завершено", "Scan complete");
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or IOException or System.Text.Json.JsonException)
        {
            if (!IsDisposed)
            {
                _scanFailed = true;
                _status.Text = T("Ошибка сканирования", "Scan failed");
                _status.ToolTipText = ex.Message;
                if (!_hasScan)
                    Detail();
            }
        }
        finally
        {
            _scanning = false;
            if (!IsDisposed)
            {
                _refresh.Enabled = true;
                _export.Enabled = _hasScan;
            }
        }
    }

    private void Populate()
    {
        var filter = Ui.Value<DeviceFilter?>(_filter, DeviceFilter.Actionable);
        var query = _find.Text.Trim();
        var devices = _devices.Where(device =>
            (filter.HasValue ? device.Status.Matches(filter.Value) : device.Status.State == DeviceState.Problem) &&
            Matches(device, query)).ToArray();
        _populating = true;
        try
        {
            _list.SetDevices(devices, _selectedInstance);
        }
        finally
        {
            _populating = false;
        }

        _cards[0].UpdateCount(_devices.Length, filter == DeviceFilter.All);
        _cards[1].UpdateCount(_devices.Count(d => d.Status.State == DeviceState.MissingDriver), filter == DeviceFilter.MissingDriver);
        _cards[2].UpdateCount(_devices.Count(d => d.Status.State == DeviceState.Problem), filter is null);
        _cards[3].UpdateCount(_devices.Count(d => d.Status.State == DeviceState.Disabled), filter == DeviceFilter.Disabled);
        _visible.Text = T($"Показано: {devices.Length}", $"Shown: {devices.Length}");
        Detail();
    }

    private bool Matches(Device d, string query) => query.Length == 0 ||
        new[] { _list.DeviceName(d), d.Description, d.Manufacturer, d.Class, d.InstanceId, d.Status.ProblemCode?.ToString() ?? "" }
            .Concat(d.HardwareIds).Concat(d.CompatibleIds)
            .Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase));

    private void Detail()
    {
        var device = _list.SelectedDevice;
        if (device is not null && device.InstanceId != _selectedInstance)
        {
            _selectedInstance = device.InstanceId;
            _detailScroll.AutoScrollPosition = Point.Empty;
        }

        string empty;
        if (!_hasScan)
            empty = _scanFailed ? T("Не удалось просканировать устройства. Повторите попытку.", "Could not scan devices. Try again.")
                : _scanning ? T("Ожидаем сведения об устройствах…", "Reading device information…")
                : T("Запустите сканирование, чтобы увидеть устройства.", "Run a scan to see your devices.");
        else if (!string.IsNullOrWhiteSpace(_find.Text) && _list.Rows.Count == 0)
            empty = T("По этому запросу ничего не найдено.", "No devices match this search.");
        else if (_list.Rows.Count > 0)
            empty = T("Выберите устройство в списке.", "Select a device from the list.");
        else if (Ui.Value<DeviceFilter?>(_filter, DeviceFilter.Actionable) == DeviceFilter.Actionable &&
            !_devices.Any(d => d.Status.Matches(DeviceFilter.Actionable)))
            empty = T("Нет устройств, требующих внимания.", "No devices require attention.");
        else
            empty = T("Нет устройств по этому фильтру.", "No devices match this filter.");

        _details.SetDevice(device, empty, _settings.PreferredId);
    }

    private void Manual()
    {
        using var form = new ManualForm(_labels, _computer, _settings);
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
        using var dialog = new Form
        {
            Text = T("О программе", "About"),
            Size = new(650, 310),
            MinimumSize = new(400, 250),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var body = Ui.Card(16);
        body.Add(Ui.Label($"DriverScout {Program.Version}", Ui.TextStyle.Title));
        body.Add(Ui.Label("Lanakod  ·  MIT + NO CLAUDE License (MITNC-1.0)", Ui.TextStyle.Muted));
        var advice = Ui.Label(_labels.Advice);
        Ui.Wrap(advice, body);
        body.Add(advice);
        var links = Ui.Row(wrap: true);
        const string repository = "https://github.com/Lanakod/DriverScout";
        links.Controls.AddRange([Ui.Button("GitHub", () => Ui.Open(dialog, repository, _labels)),
            Ui.Button(T("Релизы", "Releases"), () => Ui.Open(dialog, repository + "/releases", _labels)),
            Ui.Button("Issues", () => Ui.Open(dialog, repository + "/issues", _labels)),
            Ui.Button(T("Лицензия", "License"), () => Ui.Open(dialog, repository + "/blob/master/LICENSE", _labels))]);
        if (typeof(Program).Assembly.GetManifestResourceInfo("DriverScout.RuntimeLicense.Core") is not null)
            links.Controls.Add(Ui.Button(T("Лицензии .NET", ".NET licenses"), () => RuntimeLicenses(dialog)));
        body.Add(links);
        dialog.Controls.Add(Ui.Scroll(body));
        Ui.PrepareDialog(dialog);
        dialog.ShowDialog(this);
    }

    private void RuntimeLicenses(IWin32Window owner)
    {
        var notices = new StringBuilder();
        var assembly = typeof(Program).Assembly;
        foreach (var (resource, heading) in new[]
        {
            ("Core", ".NET Runtime"), ("Desktop", ".NET Desktop Runtime"), ("Notices", "Third-party notices")
        })
        {
            using var input = assembly.GetManifestResourceStream("DriverScout.RuntimeLicense." + resource);
            if (input is null)
                continue;
            using var reader = new StreamReader(input);
            notices.AppendLine(heading).AppendLine(reader.ReadToEnd()).AppendLine();
        }

        using var dialog = new Form
        {
            Text = T("Лицензии .NET", ".NET licenses"),
            StartPosition = FormStartPosition.CenterParent,
            Size = new(755, 535),
            MinimumSize = new(440, 300),
            ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var body = Ui.Stack(16);
        body.Add(Ui.Label(dialog.Text, Ui.TextStyle.Heading));
        body.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = Ui.IdFont,
            Text = notices.ToString(),
            AccessibleName = dialog.Text
        }, SizeType.Percent, 100);
        var links = Ui.Row();
        links.Controls.Add(Ui.Button(T("Условия .NET для Windows", ".NET license terms for Windows"), () =>
            Ui.Open(dialog, "https://github.com/dotnet/core/blob/main/license-information-windows.md", _labels)));
        body.Add(links);
        dialog.Controls.Add(body);
        Ui.PrepareDialog(dialog);
        dialog.ShowDialog(owner);
    }

    private void Export()
    {
        if (!_export.Enabled)
            return;
        using var options = new ExportOptions(_labels);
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
                Reports.Render(format, _computer, _devices, _settings.Providers(), _labels, options.IncludeInstance),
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
            case Keys.F5: _ = Rescan(); return true;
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
        _closing.Cancel();
        var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
        if (_initialSize != Size.Empty && size != _initialSize)
            SaveSettings();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Dispose();
            _list.ContextMenuStrip?.Dispose();
            _additional.Dispose();
            _logo?.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
