using DriverScout.Core;

namespace DriverScout.App;

internal sealed class DeviceGrid : DataGridView
{
    private readonly Labels _labels;
    private readonly Dictionary<Glyph, Bitmap> _icons = [];
    private readonly HashSet<Device> _expanded = new(ReferenceEqualityComparer.Instance);

    private DeviceOrder _order;
    private bool _descending;
    internal event Action? OrderChanged;

    internal DeviceGrid(Labels labels)
    {
        _labels = labels;
        AccessibleName = T("Устройства", "Devices");
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        RowHeadersVisible = false;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToResizeColumns = false;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        ScrollBars = ScrollBars.Both;
        VirtualMode = false;
        DoubleBuffered = true;
        ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable;
        AutoGenerateColumns = false;
        DefaultCellStyle.Padding = new(4, 0, 4, 0);
        Columns.Add(new DataGridViewImageColumn
        {
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Width = 36,
            MinimumWidth = 28,
            ImageLayout = DataGridViewImageCellLayout.Normal
        });
        Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("Устройство", "Device"), FillWeight = 72, MinimumWidth = 62 });
        Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = T("Код", "Code"),
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Width = 49,
            MinimumWidth = 42
        });
        Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("Состояние", "Status"), FillWeight = 28, MinimumWidth = 108 });
        foreach (DataGridViewColumn column in Columns)
            column.SortMode = DataGridViewColumnSortMode.Programmatic;
        ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && e.ColumnIndex is >= 0 and < 4)
                ChooseOrder(e.ColumnIndex switch
                {
                    0 => DeviceOrder.Count,
                    1 => DeviceOrder.Name,
                    2 => DeviceOrder.ProblemCode,
                    _ => DeviceOrder.State
                });
        };
        CellFormatting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 3 && RowDevice(Rows[e.RowIndex]) is { } device)
            {
                var color = device.IsAbsent ? UiTheme.Colors.Muted : UiTheme.Status(device.Status.State);
                e.CellStyle!.ForeColor = color;
                if (!UiTheme.HighContrast && !device.IsAbsent)
                    e.CellStyle.SelectionForeColor = color;
            }
        };
        CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                CurrentCell = Rows[e.RowIndex].Cells[1];
        };
        DpiChangedAfterParent += (_, _) => ResizeMetrics();
    }

    private string T(string ru, string en) => _labels.T(ru, en);
    internal Device? SelectedDevice => RowDevice(CurrentRow);
    internal bool CanToggleGroup => CurrentRow?.Tag is DeviceGroup;
    internal IReadOnlyList<Device> SelectedDevices => SelectedRows.Cast<DataGridViewRow>().OrderBy(row => row.Index)
        .SelectMany(row => row.Tag is DeviceGroup group ? group.Devices : row.Tag is Device device ? [device] : [])
        .Distinct<Device>(ReferenceEqualityComparer.Instance).ToArray();

    private static Device? RowDevice(DataGridViewRow? row) =>
        row?.Tag is DeviceGroup group ? group.Devices[0] : row?.Tag as Device;

    internal void ClearExpanded() => _expanded.Clear();

    internal void ToggleGroup()
    {
        if (CurrentRow?.Tag is DeviceGroup group && !_expanded.Remove(group.Devices[0]))
            _expanded.Add(group.Devices[0]);
    }

    internal void SelectAllRows() => SelectAll();
    internal string DeviceName(Device device) => string.IsNullOrWhiteSpace(device.Name)
        ? T("Неизвестное устройство", "Unknown device") : device.Name;

    internal void ResizeMetrics()
    {
        Columns[0].Width = Ui.Dip(this, 36);
        Columns[1].MinimumWidth = Ui.Dip(this, 62);
        Columns[2].Width = Ui.Dip(this, 49);
        Columns[3].MinimumWidth = Ui.Dip(this, 108);
        RowTemplate.Height = Ui.Dip(this, 36);
        ColumnHeadersHeight = Ui.Dip(this, 34);
        foreach (DataGridViewRow row in Rows)
            row.Height = RowTemplate.Height;
        ClearIcons();
        foreach (DataGridViewRow row in Rows)
        {
            if (RowDevice(row) is { } device)
                row.Cells[0].Value = IconFor(device);
        }
    }

    private Bitmap IconFor(Device device)
    {
        var glyph = Glyphs.Device(device);
        if (!_icons.TryGetValue(glyph, out var icon))
        {
            icon = Glyphs.Image(glyph, UiTheme.Colors.Muted, Ui.Dip(this, 16));
            _icons.Add(glyph, icon);
        }
        return icon;
    }

    internal ToolStripMenuItem OrderMenu()
    {
        var menu = new ToolStripMenuItem(T("Сортировка", "Sort by"));
        foreach (var order in Enum.GetValues<DeviceOrder>())
        {
            var name = order switch
            {
                DeviceOrder.Name => T("Название", "Name"),
                DeviceOrder.Class => T("Класс", "Class"),
                DeviceOrder.Manufacturer => T("Производитель", "Manufacturer"),
                DeviceOrder.State => T("Состояние", "State"),
                DeviceOrder.ProblemCode => "Problem Code",
                DeviceOrder.Count => T("Размер группы", "Group size"),
                _ => T("Исходный порядок", "Original order")
            };
            var item = new ToolStripMenuItem(name, null, (_, _) => ChooseOrder(order));
            menu.DropDownItems.Add(item);
            menu.DropDownOpening += (_, _) =>
            {
                item.Checked = _order == order;
                item.Text = name + (item.Checked && order != DeviceOrder.Original ? _descending ? " ↓" : " ↑" : "");
            };
        }
        return menu;
    }

    private void ChooseOrder(DeviceOrder order)
    {
        _descending = order != DeviceOrder.Original && order == _order && !_descending;
        _order = order;
        var column = order switch
        {
            DeviceOrder.Count => 0,
            DeviceOrder.Name => 1,
            DeviceOrder.ProblemCode => 2,
            DeviceOrder.State => 3,
            _ => -1
        };
        foreach (DataGridViewColumn item in Columns)
            item.HeaderCell.SortGlyphDirection = item.Index == column
                ? _descending ? SortOrder.Descending : SortOrder.Ascending : SortOrder.None;
        OrderChanged?.Invoke();
    }

    internal void SetDevices(IEnumerable<Device> devices, string? selectedInstance, bool grouped, HashSet<Device> processed, Device? preferred = null)
    {
        SuspendLayout();
        try
        {
            var previous = (object?)preferred ?? CurrentRow?.Tag;
            var selected = new HashSet<Device>(ReferenceEqualityComparer.Instance);
            var headers = new HashSet<Device>(ReferenceEqualityComparer.Instance);
            if (MultiSelect)
            {
                foreach (DataGridViewRow row in SelectedRows)
                {
                    if (row.Tag is DeviceGroup group)
                        headers.Add(group.Devices[0]);
                    else if (row.Tag is Device device)
                        selected.Add(device);
                }
            }
            Rows.Clear();
            var pending = new List<DataGridViewRow>();
            int? select = null;
            var groups = grouped ? DeviceGroups.Create(devices) : devices.Select(device => new DeviceGroup("", [device]));
            foreach (var group in DeviceGroups.Sort(groups, _order, _descending))
            {
                if (group.Devices.Count == 1)
                {
                    Add(group.Devices[0], null, "");
                    continue;
                }

                var first = group.Devices[0];
                var expanded = _expanded.Contains(first) || preferred is not null && group.Devices.Any(d => ReferenceEquals(d, preferred));
                if (expanded)
                    _expanded.Add(first);
                Add(first, group, expanded ? "▾ " : "▸ ");
                if (expanded)
                    foreach (var device in group.Devices)
                        Add(device, null, "    ");
            }
            if (pending.Count > 0)
            {
                // Add in one batch so the grid need not recalculate its scrollbars for every row.
                Rows.AddRange([.. pending]);
                CurrentCell = Rows[select ?? 0].Cells[1];
                if (MultiSelect && (selected.Count > 0 || headers.Count > 0))
                {
                    ClearSelection();
                    foreach (DataGridViewRow row in Rows)
                        row.Selected = row.Tag is DeviceGroup group ? headers.Contains(group.Devices[0]) :
                            RowDevice(row) is { } device && selected.Contains(device);
                }
            }

            void Add(Device device, DeviceGroup? group, string prefix)
            {
                var name = DeviceName(device);
                var title = group is null ? name : $"×{group.Devices.Count} {name} · {group.Identifier}";
                var code = device.Status.ProblemCode?.ToString() ?? "—";
                var complete = group?.Devices.All(processed.Contains) ?? processed.Contains(device);
                var status = device.IsAbsent ? "○ " + device.Presence.Describe(_labels) :
                    (device.Presence == Presence.Unknown ? "? " : "● ") + _labels.State(device.Status.State);
                if (complete)
                    status += " · " + T("Обработано", "Processed");
                var index = pending.Count;
                var row = (DataGridViewRow)RowTemplate.Clone();
                row.CreateCells(this, IconFor(device), prefix + title, code, status);
                pending.Add(row);
                row.Tag = (object?)group ?? device;
                row.Cells[0].ToolTipText = device.Class;
                row.Cells[1].ToolTipText = group is null ? name : title + "\n" + T("Enter раскрывает группу", "Press Enter to expand");
                row.Cells[3].ToolTipText = device.Presence.Describe(_labels) + " · " + (complete || device.IsAbsent ? status : _labels.Problem(device.Status));
                if (ReferenceEquals(device, previous) ||
                    (group is not null && previous is DeviceGroup old && ReferenceEquals(device, old.Devices[0])) ||
                    (select is null && device.InstanceId.Length > 0 &&
                        device.InstanceId.Equals(selectedInstance, StringComparison.OrdinalIgnoreCase)))
                    select = index;
            }
        }
        finally
        {
            ResumeLayout(true);
        }
    }

    private void ClearIcons()
    {
        foreach (var icon in _icons.Values)
            icon.Dispose();
        _icons.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            ClearIcons();
    }
}

internal sealed class StatCard : Button
{
    private static readonly Lazy<Font> CountFont = new(() => new("Segoe UI", 15, FontStyle.Bold));
    private string _caption;
    private readonly DeviceState? _state;
    private int _count;

    internal StatCard(string caption, Action select, DeviceState? state = null)
    {
        _caption = caption;
        _state = state;
        Dock = DockStyle.Fill;
        Height = 52;
        Margin = new(0, 0, 6, 6);
        AccessibleName = caption;
        UiTheme.Style(this, Ui.ButtonStyle.Standard);
        Click += (_, _) => select();
    }

    internal void SetCaption(string caption)
    {
        _caption = AccessibleName = caption;
    }

    internal void UpdateCount(int count, bool active)
    {
        _count = count;
        AccessibleDescription = count.ToString();
        UiTheme.Style(this, active ? Ui.ButtonStyle.Selected : Ui.ButtonStyle.Standard);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var inset = Ui.Dip(this, 6);
        var width = Math.Max(1, ClientSize.Width - inset * 2);
        TextRenderer.DrawText(e.Graphics, _count.ToString(), CountFont.Value,
            new Rectangle(inset, inset, width, Ui.Dip(this, 23)),
            _count > 0 && !UiTheme.HighContrast && _state is { } state ? UiTheme.Status(state) : ForeColor,
            TextFormatFlags.Left | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(e.Graphics, _caption, Font, new Rectangle(inset, inset + Ui.Dip(this, 24),
            width, Math.Max(1, ClientSize.Height - inset * 2 - Ui.Dip(this, 24))), ForeColor,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}
