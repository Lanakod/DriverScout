using DriverScout.Core;

namespace DriverScout.App;

internal sealed class DeviceDetails : TableLayoutPanel
{
    private readonly Labels _labels;
    private ComputerInfo _computer;
    private readonly Action<string> _message;
    private readonly Ui.Surface _empty = Ui.Card(16);
    private readonly Ui.Surface _summary = Ui.Card(10);
    private readonly Ui.Surface _searchCard = Ui.Card(10);
    private string? _shareableDiagnostics;
    private readonly Label _diagnostics = Ui.Label("");
    private readonly Button _copyMatch;
    private readonly Button _searchMatch;
    internal event Action? InstallationRequested;
    internal event Action? CardRequested;
    internal event Action<string>? MatchingIdRequested;

    private readonly Ui.Surface _technical = Ui.Card(8);
    private readonly Button _showUnknown;
    private readonly Label _emptyText = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _name = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _problem = Ui.Label("");
    private readonly Label _metadata = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _description = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _hint = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _identity = Ui.Label("");
    private readonly Label _identitySource = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _propertyIssues = Ui.Label("", Ui.TextStyle.Muted);
    private readonly FlowLayoutPanel _support = Ui.Row(wrap: true);
    private readonly PictureBox _icon = new() { Size = new(28, 28), SizeMode = PictureBoxSizeMode.Zoom, Margin = new(0, 0, 8, 4) };
    private readonly SearchPanel _search;
    private readonly TableLayoutPanel _advanced = Ui.Stack();
    private readonly Label[] _techValues;
    private readonly Button _expand;
    private bool _expanded;
    private Device? _device;

    internal DeviceDetails(Labels labels, ComputerInfo computer, Action<string> message, Action showUnknown)
    {
        _labels = labels;
        _computer = computer;
        _message = message;
        Dock = DockStyle.Top;
        ColumnCount = 1;
        ColumnStyles.Add(new(SizeType.Percent, 100));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;
        Padding = new(0, 0, 4, 0);
        _empty.Add(_emptyText);
        Ui.Wrap(_emptyText, _empty);
        _showUnknown = Ui.Button(T("Показать устройства с неизвестным статусом", "Show devices with unavailable status"),
            showUnknown, compact: true);
        _showUnknown.Anchor = AnchorStyles.Left;
        _empty.Add(_showUnknown);

        var header = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = Padding.Empty,
            ColumnStyles = { new(SizeType.AutoSize), new(SizeType.Percent, 100) }
        };
        header.Controls.Add(_icon, 0, 0);
        header.Controls.Add(_name, 1, 0);
        Ui.Wrap(_name, _summary, 42);
        _summary.Add(header);
        _summary.Add(_problem);
        Ui.Wrap(_problem, _summary);
        foreach (var label in new[] { _hint, _metadata, _description, _identity, _identitySource })
        {
            _summary.Add(label);
            Ui.Wrap(label, _summary);
        }

        _search = new(labels, computer, message, copyOriginals: true);
        _searchCard.Add(Ui.Label(T("Идентификаторы и поиск", "IDs and driver search"), Ui.TextStyle.Heading));
        _searchCard.Add(_search);
        _searchCard.Add(_support);

        _expand = Ui.Button(TechnicalCaption(), ToggleTechnical, compact: true);
        var technicalActions = Ui.Row(wrap: true);
        technicalActions.Controls.AddRange([_expand, Ui.Button(T("Копировать диагностику", "Copy diagnostics"),
            CopyDiagnostics, Glyph.Clipboard, compact: true)]);
        technicalActions.Controls.Add(Ui.Button(T("Карточка устройства", "Support card"), () => CardRequested?.Invoke(), compact: true));
        _technical.Add(technicalActions);
        _advanced.AutoSize = true;
        var names = new[] { "DN Status", "CONFIGRET", "Device Instance ID",
            T("Ключ драйвера", "Driver key"), T("Поставщик драйвера", "Driver provider"),
            T("Версия драйвера", "Driver version"), "INF" };
        _techValues = names.Select(_ => Ui.Label("")).ToArray();
        _advanced.Add(Fields(names.Zip(_techValues).ToArray(), _technical));
        var heading = Ui.Label(T("Расширенная диагностика Windows", "Advanced Windows diagnostics"), Ui.TextStyle.Heading);
        _advanced.Add(heading);
        Ui.Wrap(_diagnostics, _technical);
        _advanced.Add(_diagnostics);
        var actions = Ui.Row(wrap: true);
        _copyMatch = Ui.Button(T("Копировать MatchingDeviceId", "Copy MatchingDeviceId"),
            () => Ui.Copy(this, _device?.Diagnostics?.MatchingDeviceId, _labels), compact: true);
        _searchMatch = Ui.Button(T("Поиск по совпадению", "Search matched ID"), () =>
        {
            if (_device?.Diagnostics?.MatchingDeviceId is { } id)
                MatchingIdRequested?.Invoke(id);
        }, compact: true);
        actions.Controls.AddRange([_copyMatch, _searchMatch, Ui.Button(T("История установки…", "Installation history…"),
            () => InstallationRequested?.Invoke(), compact: true)]);
        _advanced.Add(actions);
        Ui.Wrap(_propertyIssues, _technical);
        _advanced.Add(_propertyIssues);
        _technical.Add(_advanced);

        this.Add(_empty);
        this.Add(_summary);
        this.Add(_searchCard);
        this.Add(_technical);
        _advanced.Visible = false;
        DpiChangedAfterParent += (_, _) =>
        {
            if (_device is not null)
                UpdateIcon(_device);
        };
    }

    private string T(string ru, string en) => _labels.T(ru, en);
    private string Available(string? value) => string.IsNullOrWhiteSpace(value) ? T("Недоступно", "Unavailable") : value;
    private string TechnicalCaption() => _expanded
        ? T("▾ Расширенная диагностика", "▾ Advanced diagnostics")
        : T("▸ Расширенная диагностика", "▸ Advanced diagnostics");

    private static TableLayoutPanel Fields((string Key, Label Value)[] fields, Control container)
    {
        var grid = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            ColumnStyles = { new(SizeType.Percent, 35), new(SizeType.Percent, 65) },
            Margin = Padding.Empty
        };
        foreach (var (key, value) in fields)
        {
            var row = grid.RowCount++;
            grid.RowStyles.Add(new(SizeType.AutoSize));
            var label = Ui.Label(key, Ui.TextStyle.Muted);
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(value, 1, row);
        }

        void SizeLabels()
        {
            var width = container.ClientSize.Width - container.Padding.Horizontal;
            if (width <= 0)
                return;
            foreach (Control cell in grid.Controls)
            {
                var cellWidth = grid.GetColumn(cell) == 0 ? width * 35 / 100 : width * 65 / 100;
                cell.MaximumSize = new(Math.Max(1, cellWidth - Ui.Dip(grid, 8)), 0);
            }
        }
        container.ClientSizeChanged += (_, _) => SizeLabels();
        grid.HandleCreated += (_, _) => SizeLabels();
        return grid;
    }

    internal void SetProviders(Settings settings) => _search.SetProviders(settings);

    internal void SetComputer(ComputerInfo computer)
    {
        _computer = computer;
        _search.SetComputer(computer);
    }

    internal void SetDevice(Device? device, string empty, IdKind preferred, bool showUnknown = false, TopologyNode? connection = null)
    {
        var keepSearch = !string.IsNullOrEmpty(device?.InstanceId) &&
            device.InstanceId.Equals(_device?.InstanceId, StringComparison.OrdinalIgnoreCase);
        var keepId = keepSearch ? _search.SelectedValue : null;
        _device = device;
        SuspendLayout();
        try
        {
            _empty.Visible = device is null;
            _summary.Visible = _searchCard.Visible = _technical.Visible = device is not null;
            if (device is null)
            {
                _emptyText.Text = empty;
                _showUnknown.Visible = showUnknown;
                _search.SetIds([], [], null, preferred);
                return;
            }

            _name.Text = string.IsNullOrWhiteSpace(device.Name) ? T("Неизвестное устройство", "Unknown device") : device.Name;
            _problem.Text = device.IsAbsent ? device.Presence.Describe(_labels) : device.Status.ProblemCode is { } code
                ? $"{T("Код", "Code")} {code}  ·  {_labels.Problem(device.Status)}"
                : _labels.Problem(device.Status);
            _problem.ForeColor = device.IsAbsent ? UiTheme.Colors.Muted : UiTheme.Status(device.Status.State);
            UpdateIcon(device);
            _hint.Text = device.IsAbsent ? T("Запись Windows. Это не признак неисправности.",
                "Windows registration. Absence alone does not indicate a fault.") : _labels.DiagnosticHint(device) ?? "";
            _hint.Visible = _hint.Text.Length > 0;
            _metadata.Text = $"{T("Производитель", "Manufacturer")}: {Available(device.Manufacturer)}  ·  {T("Класс", "Class")}: {Available(device.Class)}";
            _description.Text = device.Description.Trim();
            _description.Visible = _description.Text.Length > 0 &&
                !_description.Text.Equals(device.Name.Trim(), StringComparison.OrdinalIgnoreCase);

            var status = device.Status;
            _techValues[0].Text = Available(status.Flags is { } flags ? $"0x{flags:X8}" : null);
            _techValues[1].Text = Available(status.Result is { } result ? $"0x{result:X8}" : null);
            _techValues[2].Text = Available(device.InstanceId);
            _techValues[3].Text = Available(device.DriverKey);
            _techValues[4].Text = Available(device.DriverProvider);
            _techValues[5].Text = Available(device.DriverVersion);
            _techValues[6].Text = Available(device.DriverInf);
            var lines = device.Diagnostics?.Lines(device, _labels).ToList() ?? [];
            lines.Add($"{device.Presence.Describe(_labels)} · {device.PresenceSource}");
            if (status.Disappeared == true)
                lines.Add(T("Устройство исчезло во время чтения.", "Device disappeared during the scan."));
            lines.Insert(0, "Windows · " + Available(device.Name));
            if (device.Diagnostics is null)
                lines.Add(T("Расширенные свойства не записаны.", "Extended properties were not recorded."));
            else
            {
                if (device.Diagnostics.ProblemStatus is null)
                    lines.Add("ProblemStatus · " + Available(null));
                if (string.IsNullOrWhiteSpace(device.Diagnostics.MatchingDeviceId))
                    lines.Add("MatchingDeviceId · " + Available(null));
            }
            if (device.Installation is { } history)
                lines.AddRange(history.Lines(_labels));
            else
                lines.Add(T("SetupAPI · Данных об установке пока нет.", "SetupAPI · No installation history recorded."));
            _shareableDiagnostics = string.Join(Environment.NewLine, lines);
            if (connection is not null)
                AddConnections(lines, connection);
            _diagnostics.Text = string.Join(Environment.NewLine, lines);
            _copyMatch.Enabled = _searchMatch.Enabled = !string.IsNullOrWhiteSpace(device.Diagnostics?.MatchingDeviceId);
            _propertyIssues.Text = PropertyIssues(device);
            _propertyIssues.Visible = _propertyIssues.Text.Length > 0;
            UpdateIdentification(device);
            _search.SetIds(device.HardwareIds, device.CompatibleIds, device.Name, preferred, keepId,
                device.Identification?.ModelQuery, _computer.ModelQuery);
        }
        finally
        {
            ResumeLayout(true);
        }
    }

    private void UpdateIdentification(Device device)
    {
        var match = device.Identification;
        _identity.Text = match is null ? "" : T("Совпадение базы", "Database match") + ": " +
            string.Join(" · ", new[] { match.Vendor, match.Model, match.Subsystem }.Where(s => !string.IsNullOrWhiteSpace(s)));
        _identitySource.Text = match is null ? "" : string.Join(" · ", new[] {
            match.Source, match.Snapshot, $"Vendor ID {match.VendorId}",
            match.DeviceId is { } id ? $"Device ID {id}" : null,
            match.SubsystemId is { } sub ? $"SUBSYS {sub}" : null
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        _identity.Visible = _identitySource.Visible = match is not null;
        Ui.DisposeChildren(_support);
        foreach (var site in OfficialSupport.Find(device, _computer))
        {
            _support.Controls.Add(Ui.Button(_labels.Support(site), () => Ui.Open(this, site.Url, _labels),
                Glyph.Shield, compact: true));
        }
        _support.Visible = _support.Controls.Count > 0;
    }

    private string PropertyIssues(Device device)
    {
        return string.Join(Environment.NewLine, (device.PropertyIssues ?? []).Select(issue =>
        {
            var state = issue.State switch
            {
                PropertyReadState.Missing => T("свойство отсутствует", "property missing"),
                PropertyReadState.DeviceGone => T("устройство исчезло", "device disappeared"),
                PropertyReadState.InvalidType => T("неверный тип свойства", "unexpected property type"),
                PropertyReadState.InvalidData => T("неверные данные свойства", "invalid property data"),
                _ => T("ошибка Windows API", "Windows API error")
            };
            return $"{issue.Property}: {state}" + (issue.Error is { } error ? $" (0x{error:X8})" : "");
        }));
    }

    private void AddConnections(List<string> lines, TopologyNode node)
    {
        lines.Add(T("Подключение Windows PnP · по данным снимка", "Windows PnP connection · snapshot only"));
        var parent = node.Parent is { } p ? $"#{p.Number} {p.Device.Name}" : ConnectionTree.Reason(node.Quality, _labels);
        lines.Add(T("Родитель", "Parent") + " · " + parent);
        if (node.Device.Topology is not { } data)
        {
            lines.Add(T("Топология не записана.", "Topology was not recorded."));
            return;
        }

        void Field(string name, object? value)
        {
            if (value is not null && value.ToString() is { Length: > 0 } text)
                lines.Add(name + " · " + text);
        }

        Field("ParentInstanceId", data.ParentInstanceId);
        Field(T("Шина (GUID)", "Bus type (GUID)"), data.BusTypeGuid);
        Field("Enumerator", data.EnumeratorName);
        Field("LocationInfo", data.LocationInfo);
        foreach (var path in data.LocationPaths ?? [])
            Field("LocationPaths", path);
        Field("BusNumber", data.BusNumber);
        Field("Address", data.Address is { } address ? $"0x{address:X8}" : null);
        Field("RemovalPolicy", data.RemovalPolicy);
        Field("ContainerId", data.ContainerId);
    }

    private void CopyDiagnostics()
    {
        if (_device is not { } device)
            return;
        var status = device.Status;
        var text = string.Join(Environment.NewLine, new[] {
            $"DriverScout {Program.Version}", device.Name, _problem.Text, status.Result is { } result ? $"CONFIGRET 0x{result:X8}" : "",
            status.Flags is { } flags ? $"DN Status 0x{flags:X8}" : "", _identitySource.Text,
            string.Join(Environment.NewLine, device.HardwareIds), string.Join(Environment.NewLine, device.CompatibleIds),
            device.DriverProvider, device.DriverVersion, device.DriverInf, _shareableDiagnostics, PropertyIssues(device)
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (Ui.Copy(this, text, _labels))
            _message(T("Диагностика скопирована.", "Diagnostics copied."));
    }

    internal void CopySelected() => _search.CopyId();

    internal void CopyHardware() => _search.CopyOriginals();

    internal void CopyLink() => _search.CopyLink();

    private void ToggleTechnical()
    {
        _expanded = !_expanded;
        _expand.Text = _expand.AccessibleName = TechnicalCaption();
        _advanced.Visible = _expanded;
        if (_expanded && Parent is ScrollableControl scroll)
            scroll.ScrollControlIntoView(_expand);
    }

    private void UpdateIcon(Device device)
    {
        _icon.Image?.Dispose();
        _icon.Image = Glyphs.Image(Glyphs.Device(device), device.IsAbsent ? UiTheme.Colors.Muted : UiTheme.Status(device.Status.State), Ui.Dip(this, 24));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _icon.Image?.Dispose();
        base.Dispose(disposing);
    }
}
