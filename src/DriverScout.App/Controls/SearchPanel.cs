using DriverScout.Core;

namespace DriverScout.App;

internal sealed class SearchPanel : TableLayoutPanel
{
    private readonly Labels _labels;
    private readonly ComboBox _ids;
    private readonly ComboBox _provider;
    private readonly FlowLayoutPanel _providerButtons;
    private readonly CheckBox _append;
    private readonly Button _copyId;
    private readonly Button _copyAll;
    private readonly Button _copyLink;
    private readonly ToolTip _tips = new();
    private readonly string _system;
    private SearchProvider[] _providers = [];
    private string[] _originals = [];

    public SearchPanel(Labels labels, ComputerInfo computer)
    {
        _labels = labels;
        _system = $"{computer.Windows.Split('·')[0].Trim()} {computer.Architecture.ToLowerInvariant()}";
        Dock = DockStyle.Fill;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _ids = Ui.Combo(labels.T("Поисковый идентификатор", "Search identifier"));
        _provider = Ui.Combo(labels.T("Поисковый сервис", "Search provider"));
        _append = new CheckBox { AutoSize = true, Text = labels.T($"Добавить ОС ({_system})", $"Include OS ({_system})") };
        _copyId = Ui.Button(labels.T("Копировать ID", "Copy ID"), CopyId);
        _copyAll = Ui.Button(labels.T("Все Hardware IDs", "All hardware IDs"), CopyAll);
        _copyLink = Ui.Button(labels.T("Копировать ссылку", "Copy link"), CopyLink);
        _providerButtons = Ui.Row(wrap: true);
        _ids.SelectedIndexChanged += (_, _) => RefreshActions();
        _provider.SelectedIndexChanged += (_, _) => RefreshActions();
        _append.CheckedChanged += (_, _) => RefreshActions();
        var actions = Ui.Row(wrap: true);
        actions.Controls.AddRange([_copyId, _copyAll, _copyLink]);

        ColumnCount = 1;
        Margin = Padding.Empty;
        this.Add(Ui.Label(labels.T("Поисковый идентификатор", "Search identifier")));
        this.Add(_ids);
        this.Add(_append);
        this.Add(Ui.Label(labels.T("Сервис для копирования ссылки", "Provider for copied link")));
        this.Add(_provider);
        this.Add(_providerButtons);
        this.Add(actions);
        RefreshActions();
    }

    private SearchId? SelectedId => Ui.Value<SearchId?>(_ids, null);
    private SearchProvider? SelectedProvider => Ui.Value<SearchProvider?>(_provider, null);

    public void SetProviders(Settings settings)
    {
        _providers = settings.Providers().Where(p => p.Enabled).ToArray();
        Ui.Choices<SearchProvider>(_provider, _providers, _labels.Provider,
            _providers.FirstOrDefault(p => p.Key.Equals(settings.DefaultProvider, StringComparison.OrdinalIgnoreCase)));
        foreach (Control old in _providerButtons.Controls.Cast<Control>().ToArray())
        {
            _tips.SetToolTip(old, null);
            old.Dispose();
        }

        foreach (var provider in _providers)
        {
            var name = _labels.Provider(provider);
            var button = Ui.Button(name, () =>
            {
                _provider.SelectedIndex = Array.IndexOf(_providers, provider);
                if (Link(provider, SelectedId?.Value) is { } url)
                    Ui.Open(this, url.AbsoluteUri, _labels);
            });
            _tips.SetToolTip(button, name + "\n" + _labels.Advice);
            LegacyTheme.Apply(button);
            _providerButtons.Controls.Add(button);
        }

        RefreshActions();
    }

    public void SetIds(string[] originals, string[] compatible, string? name, IdKind preferred)
    {
        _originals = originals;
        var options = HardwareIds.Options(originals, compatible, name);
        var selected = HardwareIds.Preferred(options, preferred);
        Ui.Choices<SearchId>(_ids, options, id => $"{_labels.Kind(id.Kind)}  ·  {id.Value}", selected);
        RefreshActions();
    }

    public void CopyId() => Ui.Copy(this, SelectedId is { Kind: not IdKind.Name } id ? id.Value : null, _labels);
    public void CopyAll() => Ui.Copy(this, string.Join(Environment.NewLine, _originals), _labels);
    public void CopyLink() => Ui.Copy(this, Link(SelectedProvider, SelectedId?.Value)?.AbsoluteUri, _labels);

    public void CopyLinks(IEnumerable<string> ids)
    {
        var links = from id in ids
                    from provider in _providers
                    let url = Link(provider, id)
                    where url is not null
                    select url.AbsoluteUri;
        Ui.Copy(this, string.Join(Environment.NewLine, links), _labels);
    }

    private Uri? Link(SearchProvider? provider, string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : provider?.Build(_append.Checked ? $"{id} {_system}" : id);

    private void RefreshActions()
    {
        var id = SelectedId;
        _copyId.Enabled = id is { Kind: not IdKind.Name };
        _copyAll.Enabled = _originals.Length > 0;
        _copyLink.Enabled = Link(SelectedProvider, id?.Value) is not null;
        _append.Enabled = id is not null && _providers.Length > 0;
        for (var i = 0; i < _providerButtons.Controls.Count && i < _providers.Length; i++)
            _providerButtons.Controls[i].Enabled = Link(_providers[i], id?.Value) is not null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tips.Dispose();
        base.Dispose(disposing);
    }
}
