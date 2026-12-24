using DriverScout.Core;

namespace DriverScout.App;

internal sealed class DeviceDetails : TableLayoutPanel
{
    private readonly Labels _labels;
    private readonly Ui.Surface _empty = Ui.Card(16);
    private readonly Ui.Surface _summary = Ui.Card(10);
    private readonly Ui.Surface _searchCard = Ui.Card(10);
    private readonly Ui.Surface _technical = Ui.Card(8);
    private readonly Label _emptyText = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _name = Ui.Label("", Ui.TextStyle.Heading);
    private readonly Label _problem = Ui.Label("");
    private readonly Label _metadata = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _description = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Label _hint = Ui.Label("", Ui.TextStyle.Muted);
    private readonly PictureBox _icon = new() { Size = new(28, 28), SizeMode = PictureBoxSizeMode.Zoom, Margin = new(0, 0, 8, 4) };
    private readonly SearchPanel _search;
    private readonly TableLayoutPanel _advanced = Ui.Stack();
    private readonly Label[] _techValues;
    private readonly Button _expand;
    private bool _expanded;
    private Device? _device;

    internal DeviceDetails(Labels labels, ComputerInfo computer, Action<string> message)
    {
        _labels = labels;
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
        foreach (var label in new[] { _hint, _metadata, _description })
        {
            _summary.Add(label);
            Ui.Wrap(label, _summary);
        }

        _search = new(labels, computer, message, copyOriginals: true);
        _searchCard.Add(Ui.Label(T("Идентификаторы и поиск", "IDs and driver search"), Ui.TextStyle.Heading));
        _searchCard.Add(_search);

        _expand = Ui.Button(TechnicalCaption(), ToggleTechnical, compact: true);
        _technical.Add(_expand);
        _advanced.AutoSize = true;
        var names = new[] { "DN Status", "CONFIGRET", "Device Instance ID",
            T("Ключ драйвера", "Driver key"), T("Поставщик драйвера", "Driver provider"),
            T("Версия драйвера", "Driver version"), "INF" };
        _techValues = names.Select(_ => Ui.Label("")).ToArray();
        _advanced.Add(Fields(names.Zip(_techValues).ToArray(), _technical));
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
        ? T("▾ Технические сведения", "▾ Technical details")
        : T("▸ Технические сведения", "▸ Technical details");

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
        try
        {
            _empty.Visible = device is null;
            _summary.Visible = _searchCard.Visible = _technical.Visible = device is not null;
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
            _hint.Text = _labels.DiagnosticHint(device) ?? "";
            _hint.Visible = _hint.Text.Length > 0;
            _metadata.Text = $"{T("Производитель", "Manufacturer")}: {Available(device.Manufacturer)}  ·  {T("Класс", "Class")}: {Available(device.Class)}";
            _description.Text = device.Description.Trim();
            _description.Visible = _description.Text.Length > 0 &&
                !_description.Text.Equals(device.Name.Trim(), StringComparison.OrdinalIgnoreCase);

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
            ResumeLayout(true);
        }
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
        _icon.Image = Glyphs.Image(Glyphs.Device(device.Class), UiTheme.Status(device.Status.State), Ui.Dip(this, 24));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _icon.Image?.Dispose();
        base.Dispose(disposing);
    }
}
