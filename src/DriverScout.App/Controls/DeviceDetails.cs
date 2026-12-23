using DriverScout.Core;

namespace DriverScout.App;

internal sealed class DeviceDetails : TableLayoutPanel
{
    private readonly Labels _labels;
    private readonly Action<string> _message;
    private readonly Ui.Surface _empty = Ui.Card(16);
    private readonly Ui.Surface _summary = Ui.Card();
    private readonly Ui.Surface _identity = Ui.Card();
    private readonly Ui.Surface _searchCard = Ui.Card();
    private readonly Ui.Surface _technical = Ui.Card();
    private readonly Label _emptyText = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _name = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _problem = Ui.Label("");
    private readonly Label _manufacturer = Ui.Label("");
    private readonly Label _class = Ui.Label("");
    private readonly Label _description = Ui.Label("");
    private readonly PictureBox _icon = new() { Size = new(28, 28), SizeMode = PictureBoxSizeMode.Zoom, Margin = new(0, 0, 8, 4) };
    private readonly ListBox _hardware = IdList();
    private readonly ListBox _compatible = IdList();
    private readonly Label _noHardware;
    private readonly Label _noCompatible;
    private readonly SearchPanel _search;
    private readonly TableLayoutPanel _advanced = Ui.Stack();
    private readonly Label[] _techValues;
    private readonly Button _expand;
    private readonly Button _copySelected;
    private readonly Button _copyAll;
    private bool _expanded;
    private bool _updating;
    private Device? _device;

    internal DeviceDetails(Labels labels, ComputerInfo computer, Action<string> message)
    {
        _labels = labels;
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
        _summary.Add(Fields([
            (T("Производитель", "Manufacturer"), _manufacturer),
            (T("Класс", "Class"), _class),
            (T("Описание", "Description"), _description)
        ], _summary));

        _hardware.AccessibleName = "Hardware IDs";
        _compatible.AccessibleName = "Compatible IDs";
        _noHardware = Ui.Label(T("Аппаратные идентификаторы недоступны.", "No hardware IDs are available."), Ui.TextStyle.Muted);
        _noCompatible = Ui.Label(T("Совместимые идентификаторы недоступны.", "No compatible IDs are available."), Ui.TextStyle.Muted);
        Ui.Wrap(_noHardware, _identity);
        Ui.Wrap(_noCompatible, _technical);
        var actions = Ui.Row(wrap: true);
        var hardwareTitle = Ui.Label("Hardware IDs", Ui.TextStyle.Heading);
        hardwareTitle.Margin = new(0, 7, 16, 8);
        _copySelected = Ui.Button(T("Копировать выбранный", "Copy selected"), () => CopyHardware(false), Glyph.Clipboard);
        _copyAll = Ui.Button(T("Копировать все", "Copy all"), () => CopyHardware(true));
        actions.Controls.AddRange([hardwareTitle, _copySelected, _copyAll]);
        _identity.Add(actions);
        _identity.Add(_hardware);
        _identity.Add(_noHardware);

        _search = new(labels, computer, message, showFullList: false);
        _searchCard.Add(Ui.Label(T("Поиск драйверов", "Driver search"), Ui.TextStyle.Heading));
        _searchCard.Add(_search);

        _expand = Ui.Button(TechnicalCaption(), ToggleTechnical);
        _technical.Add(_expand);
        _advanced.AutoSize = true;
        var names = new[] { "DN Status", "CONFIGRET", "Device Instance ID",
            T("Ключ драйвера", "Driver key"), T("Поставщик драйвера", "Driver provider"),
            T("Версия драйвера", "Driver version"), "INF" };
        _techValues = names.Select(_ => Ui.Label("")).ToArray();
        _advanced.Add(Fields(names.Zip(_techValues).ToArray(), _technical));
        _advanced.Add(Ui.Label("Compatible IDs"));
        _advanced.Add(_compatible);
        _advanced.Add(_noCompatible);
        _technical.Add(_advanced);

        _hardware.SelectedIndexChanged += (_, _) =>
        {
            _copySelected.Enabled = _hardware.SelectedIndex >= 0;
            if (!_updating && _hardware.SelectedItem is string id)
                _search.SelectId(id, IdKind.Full);
        };
        _compatible.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating && _compatible.SelectedItem is string id)
                _search.SelectId(id, IdKind.Compatible);
        };

        this.Add(_empty);
        this.Add(_summary);
        this.Add(_identity);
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
        ? T("▾ Технические сведения", "▾ Technical details")
        : T("▸ Технические сведения", "▸ Technical details");

    private static ListBox IdList() => new()
    {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        Height = 48,
        HorizontalScrollbar = true,
        Font = Ui.IdFont,
        Margin = new(0, 0, 0, 8)
    };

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

    internal void SetDevice(Device? device, string empty, IdKind preferred)
    {
        var keepSearch = !string.IsNullOrEmpty(device?.InstanceId) &&
            device.InstanceId.Equals(_device?.InstanceId, StringComparison.OrdinalIgnoreCase);
        var keepId = keepSearch ? _search.SelectedValue : null;
        _device = device;
        SuspendLayout();
        _updating = true;
        try
        {
            _empty.Visible = device is null;
            _summary.Visible = _identity.Visible = _searchCard.Visible = _technical.Visible = device is not null;
            if (device is null)
            {
                _emptyText.Text = empty;
                _search.SetIds([], [], null, preferred);
                return;
            }

            _name.Text = string.IsNullOrWhiteSpace(device.Name) ? T("Неизвестное устройство", "Unknown device") : device.Name;
            _problem.Text = device.Status.ProblemCode is { } code
                ? $"{T("Код", "Code")} {code}  ·  {_labels.Problem(device.Status)}"
                : _labels.Problem(device.Status);
            _problem.ForeColor = UiTheme.Status(device.Status.State);
            UpdateIcon(device);
            _manufacturer.Text = Available(device.Manufacturer);
            _class.Text = Available(device.Class);
            _description.Text = Available(device.Description);

            Ui.SetListItems(_hardware, device.HardwareIds);
            Ui.SetListItems(_compatible, device.CompatibleIds);
            _hardware.Visible = _copyAll.Visible = _copySelected.Visible = device.HardwareIds.Length > 0;
            _compatible.Visible = device.CompatibleIds.Length > 0;
            _noHardware.Visible = device.HardwareIds.Length == 0;
            _noCompatible.Visible = device.CompatibleIds.Length == 0;
            if (device.HardwareIds.Length > 0)
            {
                var matching = Array.FindIndex(device.HardwareIds, id => id.Equals(keepId, StringComparison.OrdinalIgnoreCase));
                _hardware.SelectedIndex = Math.Max(0, matching);
            }

            var status = device.Status;
            _techValues[0].Text = Available(status.Result == 0 ? $"0x{status.Flags:X8}" : null);
            _techValues[1].Text = $"0x{status.Result:X8}";
            _techValues[2].Text = Available(device.InstanceId);
            _techValues[3].Text = Available(device.DriverKey);
            _techValues[4].Text = Available(device.DriverProvider);
            _techValues[5].Text = Available(device.DriverVersion);
            _techValues[6].Text = Available(device.DriverInf);
            _search.SetIds(device.HardwareIds, device.CompatibleIds, device.Name, preferred, keepId);
        }
        finally
        {
            _updating = false;
            ResumeLayout(true);
        }
    }

    internal void CopySelected()
    {
        if (_device is null)
            return;
        if (_hardware.Focused)
            CopyHardware(false);
        else if (_compatible.Focused && _compatible.SelectedItem is string id)
        {
            if (Ui.Copy(this, id, _labels))
                _message(T("Идентификатор скопирован.", "Identifier copied."));
        }
        else
            _search.CopyId();
    }

    internal void CopyHardware(bool all)
    {
        if (_device is null)
            return;
        var value = all ? string.Join(Environment.NewLine, _device.HardwareIds) : _hardware.SelectedItem as string;
        if (Ui.Copy(this, value, _labels))
            _message(all ? T("Аппаратные идентификаторы скопированы.", "Hardware IDs copied.") :
                T("Идентификатор скопирован.", "Identifier copied."));
    }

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
        _icon.Image = Glyphs.Image(Glyphs.Device(device.Class), UiTheme.Status(device.Status.State), Ui.Dip(this, 24));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _icon.Image?.Dispose();
        base.Dispose(disposing);
    }
}
