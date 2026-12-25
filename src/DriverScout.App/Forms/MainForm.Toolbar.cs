using DriverScout.Core;

namespace DriverScout.App;

internal sealed partial class MainForm
{
    private readonly ToolStripLabel _originLabel = new();
    private readonly ToolStripDropDownButton _presenceChoice = new();
    private readonly ToolStripButton _connectionMode = new();
    private readonly ToolStripButton _parentButton = new();
    private readonly ToolStripButton _automaticButton = new();
    private readonly ToolStripButton _eventsButton = new();

    private ToolStrip ConnectionBar()
    {
        var strip = new ToolStrip
        {
            AccessibleName = T("Снимок и подключение", "Snapshot and connection"),
            GripStyle = ToolStripGripStyle.Hidden,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            CanOverflow = true,
            TabStop = true,
            Stretch = true
        };
        _originLabel.Overflow = ToolStripItemOverflow.Never;
        _originLabel.AccessibleRole = AccessibleRole.StaticText;
        strip.TabIndex = 0;
        var heading = new Font(strip.Font, FontStyle.Bold);
        _originLabel.Font = heading;
        strip.Disposed += (_, _) => heading.Dispose();
        _connectionMode.Click += (_, _) => _byConnection.PerformClick();
        _parentButton.Click += (_, _) => GoToParent();
        _automaticButton.Click += (_, _) => _autoRefresh.PerformClick();
        _eventsButton.Click += (_, _) => _journal.PerformClick();
        foreach (ToolStripMenuItem option in _presenceMenu.DropDownItems)
        {
            var choice = new ToolStripMenuItem(option.Text) { Tag = option.Tag, AccessibleName = option.Text };
            choice.Click += (_, _) => option.PerformClick();
            _presenceChoice.DropDownItems.Add(choice);
        }
        _presenceChoice.DropDownOpening += (_, _) => UiTheme.Apply(_presenceChoice.DropDown);
        strip.Items.AddRange([_originLabel, _connectionMode, _presenceChoice, _parentButton, _eventsButton, _automaticButton]);
        _byConnection.CheckedChanged += (_, _) => UpdateConnectionBar();
        _autoRefresh.CheckedChanged += (_, _) => UpdateConnectionBar();
        _tree.AfterSelect += (_, _) => UpdateParentAction();
        UpdateConnectionBar();
        return strip;
    }

    private void GoToParent()
    {
        if (!_connections)
            _byConnection.Checked = true;
        _tree.GoUp();
    }

    private void UpdateParentAction() =>
        _parentButton.Enabled = _connections && _tree.SelectedNode?.Parent?.Tag is TopologyNode;

    private void UpdateOrigin(DiagnosticSnapshot? snapshot)
    {
        var scope = _openedReport is not null ? T("Отчёт", "Report") : T("Локально", "Local");
        var state = _scanning ? T(" · скан", " · scanning") :
            !_hasScan ? "" : snapshot is { IsStale: true } ? T(" · устарел", " · stale") :
            snapshot?.SnapshotFreshness == SnapshotFreshness.Current
                ? T(" · на момент скана", " · at scan") : T(" · актуальность ?", " · freshness ?");
        Caption(_originLabel, scope + state, _status.ToolTipText);
    }

    private void UpdateConnectionBar()
    {
        if (_originLabel.Owner is null)
            return;
        UpdateOrigin(CurrentSnapshot);
        Caption(_connectionMode, _connections ? T("Дерево", "Tree") : T("Таблица", "Table"),
            _byConnection.Text + " · Ctrl+T");
        _connectionMode.Checked = _connections;
        Caption(_parentButton, T("↑ Родитель", "↑ Parent"), T("К родителю", "Go to parent") + " · Alt+↑");
        UpdateParentAction();
        Caption(_presenceChoice, ViewName(_presenceView), _presenceMenu.Text + " · Ctrl+Shift+P");
        _presenceChoice.Enabled = _presenceMenu.Enabled;
        foreach (ToolStripMenuItem option in _presenceChoice.DropDownItems)
            option.Checked = option.Tag is PresenceView view && view == _presenceView;
        Caption(_eventsButton, T("Журнал", "Events"), _journal.Text + " · Ctrl+J");
        _eventsButton.Enabled = _journal.Enabled;
        var active = _autoRefresh.Enabled && _autoRefresh.Checked;
        Caption(_automaticButton, active ? T("Авто: вкл", "Auto: on") : T("Авто: выкл", "Auto: off"),
            _autoRefresh.Enabled ? _autoRefresh.Text : T("Автосканирование недоступно", "Auto-refresh unavailable"));
        _automaticButton.Enabled = _autoRefresh.Enabled;
        _automaticButton.Checked = active;

    }

    private static void Caption(ToolStripItem item, string title, string? action)
    {
        item.Text = title;
        item.ToolTipText = action;
        item.AccessibleName = title + " · " + action;
    }
}
