using System.ComponentModel;
using System.Text;
using DriverScout.Core;

namespace DriverScout.App;

internal sealed class MainForm : Form
{
    private readonly Settings _settings;
    private readonly Labels _labels;
    private readonly Func<CancellationToken, Device[]> _scan;
    private readonly CancellationTokenSource _closing = new();
    private readonly ComputerInfo _computer;
    private readonly Label _counts = Ui.Label("");
    private readonly ComboBox _filter;
    private readonly TextBox _find = new() { Width = 260 };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
        ShowItemToolTips = true
    };
    private readonly TextBox _details = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false
    };
    private readonly ToolStripStatusLabel _status = new();
    private readonly SearchPanel _search;
    private readonly Button _refresh;
    private readonly Button _export;
    private readonly Size _initialSize;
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
        _search = new SearchPanel(_labels, _computer);
        _search.SetProviders(settings);
        Text = $"DriverScout {Program.Version}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new(730, 530);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new(Math.Clamp(settings.Width, MinimumSize.Width, Math.Max(MinimumSize.Width, area.Width)),
            Math.Clamp(settings.Height, MinimumSize.Height, Math.Max(MinimumSize.Height, area.Height)));
        _initialSize = Size;

        _refresh = Ui.Button(T("Сканировать", "Scan"), async () => await Rescan());
        _export = Ui.Button(T("Экспорт", "Export"), Export);
        _export.Enabled = false;
        var tools = Ui.Row(wrap: true);
        tools.Controls.AddRange([_refresh, _export, Ui.Button(T("Ручной поиск", "Manual search"), Manual),
            Ui.Button(T("Настройки", "Settings"), Configure), Ui.Button(T("О программе", "About"), About)]);

        var system = string.Join("  ·  ", new[] { _computer.Windows, _computer.Architecture,
            _computer.Manufacturer, _computer.Model }.Where(value => !string.IsNullOrWhiteSpace(value)));
        _filter = Ui.Combo(T("Фильтр устройств", "Device filter"));
        _filter.Width = 245;
        Ui.Choices(_filter, Enum.GetValues<DeviceFilter>(), _labels.Filter, settings.Filter);
        _filter.SelectedIndexChanged += (_, _) => Populate();
        _find.AccessibleName = T("Поиск устройств", "Find devices");
        _find.PlaceholderText = T("Поиск устройств  Ctrl+F", "Find devices  Ctrl+F");
        _find.TextChanged += (_, _) => Populate();
        var filters = Ui.Row(wrap: true);
        filters.Controls.AddRange([_filter, _find]);

        _list.AccessibleName = T("Устройства", "Devices");
        _list.Columns.Add(T("Устройство", "Device"), 205);
        _list.Columns.Add(T("Код", "Code"), 48);
        _list.Columns.Add(T("Состояние", "State"), 148);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (!_populating)
                Detail();
        };
        _list.Resize += (_, _) => SizeColumns();
        _list.ContextMenuStrip = new ContextMenuStrip();
        _list.ContextMenuStrip.Items.Add(T("Копировать выбранный ID", "Copy selected ID"), null, (_, _) => _search.CopyId());
        _list.ContextMenuStrip.Items.Add(T("Копировать все Hardware IDs", "Copy all hardware IDs"), null, (_, _) => _search.CopyAll());
        _list.ContextMenuStrip.Items.Add(T("Копировать поисковую ссылку", "Copy search link"), null, (_, _) => _search.CopyLink());
        _list.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && _list.GetItemAt(e.X, e.Y) is { } row)
                row.Selected = true;
        };
        _details.AccessibleName = T("Сведения об устройстве", "Device details");

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Width = 850,
            SplitterDistance = 400,
            Panel1MinSize = 245,
            Panel2MinSize = 290
        };
        split.Panel1.Controls.Add(_list);
        var right = Ui.Stack(6);
        right.Add(_details, SizeType.Percent, 51);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _search.Dock = DockStyle.Top;
        scroll.Controls.Add(_search);
        right.Add(scroll, SizeType.Percent, 49);
        split.Panel2.Controls.Add(right);

        var statusBar = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = true };
        statusBar.Items.Add(_status);
        var content = Ui.Stack(12);
        content.Add(tools);
        content.Add(Ui.Label(system));
        content.Add(_counts);
        content.Add(filters);
        content.Add(split, SizeType.Percent, 100);
        content.Add(statusBar);
        Controls.Add(content);
        LegacyTheme.Apply(this);

        _status.Text = settingsError is null ? T("Готово", "Ready") :
            T("Настройки не прочитаны. Используются значения по умолчанию.", "Could not read settings. Using defaults.");
        _status.ToolTipText = settingsError ?? "";
        statusBar.ShowItemToolTips = true;
        Populate();
        Shown += async (_, _) =>
        {
            if (manual)
                Manual();
            else
                await Rescan();
        };
    }

    private string T(string ru, string en) => _labels.T(ru, en);
    private Device? Selected => _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as Device;
    private string DeviceName(Device device) => string.IsNullOrWhiteSpace(device.Name)
        ? T("Неизвестное устройство", "Unknown device") : device.Name;

    private async Task Rescan()
    {
        if (_scanning)
            return;
        _scanning = true;
        _refresh.Enabled = false;
        _export.Enabled = false;
        _status.Text = T("Сканирование устройств…", "Scanning devices…");
        if (!_hasScan)
            _details.Text = _status.Text;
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
                T($"Статус недоступен: {unavailable}", $"Status unavailable: {unavailable}");
            _status.ToolTipText = "";
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or IOException or System.Text.Json.JsonException)
        {
            if (!IsDisposed)
            {
                _scanFailed = true;
                _status.Text = T("Ошибка сканирования", "Scan failed") + " · " + ex.Message;
                _status.ToolTipText = ex.Message;
                if (!_hasScan)
                    _details.Text = _status.Text;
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

    private void SizeColumns()
    {
        _list.Columns[0].Width = Math.Max(105, _list.ClientSize.Width * 51 / 100);
        _list.Columns[1].Width = Math.Max(42, _list.ClientSize.Width * 12 / 100);
        _list.Columns[2].Width = Math.Max(100, _list.ClientSize.Width - _list.Columns[0].Width -
            _list.Columns[1].Width - SystemInformation.VerticalScrollBarWidth - 4);
    }

    private void Populate()
    {
        var filter = Ui.Value(_filter, DeviceFilter.Actionable);
        var query = _find.Text.Trim();
        _populating = true;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var device in _devices.Where(d => d.Status.Matches(filter) && Matches(d, query)))
            {
                var state = device.Status.State;
                var marker = state switch
                {
                    DeviceState.MissingDriver or DeviceState.Problem => "● ",
                    DeviceState.Disabled => "⊘ ",
                    DeviceState.Healthy => "✓ ",
                    _ => "? "
                };
                var row = new ListViewItem([DeviceName(device), device.Status.ProblemCode?.ToString() ?? "—",
                    marker + _labels.State(state)])
                { Tag = device, ToolTipText = DeviceName(device) };
                _list.Items.Add(row);
                if (device.InstanceId.Length > 0 && device.InstanceId.Equals(_selectedInstance, StringComparison.OrdinalIgnoreCase))
                    row.Selected = true;
            }
            if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0)
                _list.Items[0].Selected = true;
        }
        finally
        {
            _list.EndUpdate();
            _populating = false;
        }
        var missing = _devices.Count(d => d.Status.State == DeviceState.MissingDriver);
        var problems = _devices.Count(d => d.Status.State == DeviceState.Problem);
        var disabled = _devices.Count(d => d.Status.State == DeviceState.Disabled);
        _counts.Text = T($"Устройства  {_devices.Length}     Без драйвера  {missing}     Ошибки  {problems}     Отключены  {disabled}",
            $"Devices  {_devices.Length}     Missing driver  {missing}     Other problems  {problems}     Disabled  {disabled}");
        Detail();
    }

    private bool Matches(Device d, string query) => query.Length == 0 ||
        new[] { DeviceName(d), d.Description, d.Manufacturer, d.Class, d.InstanceId, d.Status.ProblemCode?.ToString() ?? "" }
            .Concat(d.HardwareIds).Concat(d.CompatibleIds)
            .Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase));

    private void Detail()
    {
        var device = Selected;
        if (device is null)
        {
            _details.Text = !_hasScan ? _scanFailed ? _status.Text : T("Запустите сканирование.", "Run a scan.") :
                _devices.Any(d => d.Status.Matches(DeviceFilter.Actionable)) || !string.IsNullOrWhiteSpace(_find.Text)
                    ? T("Нет устройств по этому фильтру.", "No devices match this filter.") :
                    T("Нет устройств, требующих внимания.", "No devices require attention.");
            _search.SetIds([], [], null, _settings.PreferredId);
            return;
        }

        _selectedInstance = device.InstanceId;
        var status = device.Status;
        var text = new StringBuilder(DeviceName(device)).AppendLine().AppendLine(
            $"{status.ProblemCode?.ToString() ?? "—"}  ·  {_labels.Problem(status)}");
        text.AppendLine(status.Result == 0 ? $"DN status  0x{status.Flags:X8}" : $"CONFIGRET  0x{status.Result:X8}");
        void Field(string name, string value)
        {
            if (value.Length > 0)
                text.Append(name).Append("  ").AppendLine(value);
        }

        Field(T("Описание", "Description"), device.Description);
        Field(T("Производитель", "Manufacturer"), device.Manufacturer);
        Field(T("Класс", "Class"), device.Class);
        Field("Device Instance ID", device.InstanceId);
        Field(T("Поставщик драйвера", "Driver provider"), device.DriverProvider);
        Field(T("Версия драйвера", "Driver version"), device.DriverVersion);
        Field("INF", device.DriverInf);
        Field(T("Ключ драйвера", "Driver key"), device.DriverKey);
        text.AppendLine().AppendLine("Hardware IDs").AppendLine(string.Join(Environment.NewLine, device.HardwareIds))
            .AppendLine("Compatible IDs").AppendLine(string.Join(Environment.NewLine, device.CompatibleIds));
        _details.Text = text.ToString();
        _search.SetIds(device.HardwareIds, device.CompatibleIds, device.Name, _settings.PreferredId);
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
        _search.SetProviders(_settings);
        Ui.Choices(_filter, Enum.GetValues<DeviceFilter>(), _labels.Filter, _settings.Filter);
        Populate();
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            _settings.Width = size.Width;
            _settings.Height = size.Height;
            _settings.Save(Program.SettingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = T("Не удалось записать настройки.", "Could not save settings.");
            _status.ToolTipText = ex.Message;
            if (!Disposing && !_closing.IsCancellationRequested)
                Ui.Error(this, _status.Text + "\n" + ex.Message);
        }
    }

    private void About()
    {
        using var dialog = new Form
        {
            Text = T("О программе", "About"),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var body = Ui.Stack(16);
        body.AutoSize = true;
        body.Add(Ui.Label($"DriverScout {Program.Version}  ·  Lanakod"));
        body.Add(Ui.Label("MIT + NO CLAUDE License (MITNC-1.0)"));
        body.Add(Ui.Label(_labels.Advice));
        var links = Ui.Row();
        const string repository = "https://github.com/Lanakod/DriverScout";
        links.Controls.AddRange([Ui.Button("GitHub", () => Ui.Open(dialog, repository, _labels)),
            Ui.Button(T("Релизы", "Releases"), () => Ui.Open(dialog, repository + "/releases", _labels)),
            Ui.Button("Issues", () => Ui.Open(dialog, repository + "/issues", _labels)),
            Ui.Button(T("Лицензия", "License"), () => Ui.Open(dialog, repository + "/blob/master/LICENSE", _labels))]);
        if (typeof(Program).Assembly.GetManifestResourceInfo("DriverScout.RuntimeLicense.Core") is not null)
            links.Controls.Add(Ui.Button(T("Лицензии .NET", ".NET licenses"), () => RuntimeLicenses(dialog)));
        body.Add(links);
        dialog.Controls.Add(body);
        LegacyTheme.Apply(dialog);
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
        var body = Ui.Stack(10);
        body.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Text = notices.ToString(),
            AccessibleName = dialog.Text
        }, SizeType.Percent, 100);
        var links = Ui.Row();
        links.Controls.Add(Ui.Button(T("Условия .NET для Windows", ".NET license terms for Windows"), () =>
            Ui.Open(dialog, "https://github.com/dotnet/core/blob/main/license-information-windows.md", _labels)));
        body.Add(links);
        dialog.Controls.Add(body);
        LegacyTheme.Apply(dialog);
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
            _status.Text = T("Отчёт сохранён", "Report saved");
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
            case Keys.Control | Keys.C when !_find.Focused && !(_details.Focused && _details.SelectionLength > 0):
                _search.CopyId(); return true;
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
        if (size != _initialSize && (size.Width != _settings.Width || size.Height != _settings.Height))
            SaveSettings();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Dispose();
            _list.ContextMenuStrip?.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
