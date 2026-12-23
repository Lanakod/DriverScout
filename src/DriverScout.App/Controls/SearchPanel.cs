using DriverScout.Core;

namespace DriverScout.App;

internal sealed class SearchPanel : TableLayoutPanel
{
    private enum Variant { Full, WithoutRevision, VendorDevice, Other }

    private readonly Labels _labels;
    private readonly Action<string> _message;
    private readonly string _system;
    private readonly bool _showFullList;
    private readonly FlowLayoutPanel _variants = Ui.Row(wrap: true);
    private readonly FlowLayoutPanel _providersRow = Ui.Row(wrap: true);
    private readonly FlowLayoutPanel _queryRow = Ui.Row(wrap: true);
    private readonly ListBox _alternatives = new()
    {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        Height = 74,
        HorizontalScrollbar = true,
        Font = Ui.IdFont
    };
    private readonly TextBox _preview = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        Font = Ui.IdFont,
        Margin = new(0, 0, 0, 8)
    };
    private readonly CheckBox _append;
    private readonly Label _empty = Ui.Label("", Ui.TextStyle.Muted);
    private readonly Button _copyId;
    private readonly Button _copyLink;
    private readonly ContextMenuStrip _linkMenu = new();
    private readonly ToolTip _tips = new();
    private readonly Dictionary<Variant, Button> _variantButtons = [];
    private readonly List<(SearchProvider Provider, Button Button)> _providerButtons = [];
    private IReadOnlyList<SearchId> _options = [];
    private SearchId[] _visible = [];
    private SearchProvider[] _providers = [];
    private SearchProvider? _defaultProvider;
    private SearchId? _selected;
    private bool _changing;

    internal SearchPanel(Labels labels, ComputerInfo computer, Action<string> message, bool showFullList = true)
    {
        _labels = labels;
        _message = message;
        _showFullList = showFullList;
        _system = $"{computer.Windows.Split('·')[0].Trim()} {computer.Architecture.ToLowerInvariant()}";
        Dock = DockStyle.Top;
        ColumnCount = 1;
        ColumnStyles.Add(new(SizeType.Percent, 100));
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;

        _empty.Text = T("Для поиска нужен аппаратный идентификатор или название устройства.",
            "A hardware ID or device name is needed to search.");
        _alternatives.AccessibleName = T("Доступные поисковые идентификаторы", "Available search identifiers");
        _preview.AccessibleName = T("Поисковый идентификатор", "Search identifier");
        _append = new CheckBox
        {
            AutoSize = true,
            Text = T($"Добавить {_system}", $"Include {_system}"),
            Margin = new(0, 4, 8, 8)
        };
        _copyId = Ui.Button(T("Копировать ID", "Copy ID"), CopyId, Glyph.Clipboard);
        _copyLink = Ui.Button(T("Копировать ссылку ▾", "Copy link ▾"), ShowCopyMenu, Glyph.Clipboard);
        _queryRow.Controls.AddRange([_copyId, _append, _copyLink]);

        _alternatives.SelectedIndexChanged += (_, _) =>
        {
            if (!_changing && _alternatives.SelectedIndex >= 0)
                SelectOption(_visible[_alternatives.SelectedIndex]);
        };
        _append.CheckedChanged += (_, _) => RefreshActions();

        this.Add(_empty);
        this.Add(_variants);
        this.Add(_alternatives);
        this.Add(_preview);
        this.Add(_queryRow);
        this.Add(_providersRow);
        Ui.Wrap(_empty, this);
    }

    private string T(string ru, string en) => _labels.T(ru, en);
    internal string? SelectedValue => _selected?.Value;

    internal void SetProviders(Settings settings)
    {
        _providers = settings.Providers().Where(p => p.Enabled)
            .OrderBy(p => p.Category == ProviderCategory.Official ? 0 : 1)
            .ThenBy(p => p.Order).ToArray();
        _defaultProvider = _providers.FirstOrDefault(p => p.Key.Equals(settings.DefaultProvider, StringComparison.OrdinalIgnoreCase))
            ?? _providers.FirstOrDefault();

        foreach (var (_, button) in _providerButtons)
            _tips.SetToolTip(button, null);
        Ui.DisposeChildren(_providersRow);
        _providerButtons.Clear();
        foreach (var provider in _providers)
        {
            var name = _labels.Provider(provider);
            var button = Ui.Button(name, () =>
            {
                if (Link(provider, SelectedValue) is { } url)
                    Ui.Open(this, url.AbsoluteUri, _labels);
            }, provider.Category == ProviderCategory.Official ? Glyph.Shield : Glyph.External);
            _tips.SetToolTip(button, name + "\n" + _labels.Advice);
            _providerButtons.Add((provider, button));
            _providersRow.Controls.Add(button);
        }

        RefreshActions();
    }

    internal void SetIds(string[] originals, string[] compatible, string? name, IdKind preferred, string? keep = null)
    {
        _options = SearchChoices.VisibleOptions(originals, compatible, name);
        var selected = (keep is null ? null : _options.FirstOrDefault(id => id == _selected)
                ?? _options.FirstOrDefault(id => id.Value.Equals(keep, StringComparison.OrdinalIgnoreCase)))
            ?? _options.FirstOrDefault(id => id.Kind == preferred)
            ?? HardwareIds.Preferred(_options, preferred);
        SuspendLayout();
        try
        {
            Ui.DisposeChildren(_variants);
            _variantButtons.Clear();
            foreach (var variant in Enum.GetValues<Variant>().Where(category => _options.Any(id => Category(id.Kind) == category)))
            {
                var button = Ui.Button(VariantText(variant), () =>
                    SelectOption(_options.First(option => Category(option.Kind) == variant)));
                _variantButtons[variant] = button;
                _variants.Controls.Add(button);
            }
            SelectOption(selected);
        }
        finally
        {
            ResumeLayout(true);
        }
    }

    internal void SelectId(string value, IdKind kind)
    {
        var option = _options.FirstOrDefault(id => id.Kind == kind && id.Value.Equals(value, StringComparison.OrdinalIgnoreCase))
            ?? _options.FirstOrDefault(id => id.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (option is not null)
            SelectOption(option);
    }

    private static Variant Category(IdKind kind) => kind switch
    {
        IdKind.Full => Variant.Full,
        IdKind.WithoutRevision => Variant.WithoutRevision,
        IdKind.VendorDevice => Variant.VendorDevice,
        _ => Variant.Other
    };

    private string VariantText(Variant variant) => variant switch
    {
        Variant.Full => T("Полный ID", "Full ID"),
        Variant.WithoutRevision => T("Без REV", "Without REV"),
        Variant.VendorDevice => VendorCaption(),
        _ => T("Другие ID", "Other IDs")
    };

    private string VendorCaption()
    {
        var ids = _options.Where(id => id.Kind == IdKind.VendorDevice);
        if (ids.All(id => id.Value.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)))
            return "VEN + DEV";
        if (ids.All(id => id.Value.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)))
            return "VID + PID";
        return T("Производитель + устройство", "Vendor + device");
    }

    private void SelectOption(SearchId? option)
    {
        _selected = option;
        _changing = true;
        try
        {
            var group = option is null ? Variant.Full : Category(option.Kind);
            foreach (var (variant, button) in _variantButtons)
            {
                UiTheme.Style(button, variant == group ? Ui.ButtonStyle.Selected : Ui.ButtonStyle.Standard);
                button.AccessibleDescription = variant == group ? T("Выбран", "Selected") : "";
            }

            var visible = _options.Where(id => Category(id.Kind) == group).ToArray();
            if (!_visible.SequenceEqual(visible))
            {
                _visible = visible;
                Ui.SetListItems(_alternatives, visible.Select(id => $"{_labels.Kind(id.Kind)}  ·  {id.Value}").ToArray());
            }
            _alternatives.Visible = visible.Length > 1 && (group != Variant.Full || _showFullList) ||
                group == Variant.Other && visible.Length > 0;
            _alternatives.SelectedIndex = Array.IndexOf(visible, option);
            _preview.Text = option?.Value ?? "";
            _empty.Visible = option is null;
            _variants.Visible = option is not null;
            _preview.Visible = option is not null;
            _queryRow.Visible = option is not null;
            _providersRow.Visible = option is not null;
            RefreshActions();
        }
        finally
        {
            _changing = false;
        }
    }

    internal void CopyId()
    {
        if (_selected is { Kind: not IdKind.Name } id && Ui.Copy(this, id.Value, _labels))
            _message(T("Идентификатор скопирован.", "Identifier copied."));
    }

    internal void CopyLink() => CopyLink(_defaultProvider);

    private void CopyLink(SearchProvider? provider)
    {
        if (Ui.Copy(this, Link(provider, SelectedValue)?.AbsoluteUri, _labels))
            _message(T("Поисковая ссылка скопирована.", "Search link copied."));
    }

    private void ShowCopyMenu()
    {
        foreach (ToolStripItem old in _linkMenu.Items.Cast<ToolStripItem>().ToArray())
            old.Dispose();
        foreach (var provider in _providers.OrderByDescending(p => p == _defaultProvider))
        {
            var item = _linkMenu.Items.Add(_labels.Provider(provider), null, (_, _) => CopyLink(provider));
            item.Enabled = Link(provider, SelectedValue) is not null;
        }
        UiTheme.Apply(_linkMenu);
        _linkMenu.Show(_copyLink, new Point(0, _copyLink.Height));
    }

    internal void CopyLinks(IEnumerable<string> ids)
    {
        var links = from id in ids
                    from provider in _providers
                    let url = Link(provider, id)
                    where url is not null
                    select url.AbsoluteUri;
        if (Ui.Copy(this, string.Join(Environment.NewLine, links), _labels))
            _message(T("Поисковые ссылки скопированы.", "Search links copied."));
    }

    private Uri? Link(SearchProvider? provider, string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : provider?.Build(_append.Checked ? $"{id} {_system}" : id);

    private void RefreshActions()
    {
        _copyId.Enabled = _selected is { Kind: not IdKind.Name };
        _copyLink.Enabled = _providers.Any(p => Link(p, SelectedValue) is not null);
        _append.Enabled = _selected is not null && _providers.Length > 0;
        foreach (var (provider, button) in _providerButtons)
            button.Enabled = Link(provider, SelectedValue) is not null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _linkMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
