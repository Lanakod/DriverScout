using DriverScout.Core;

namespace DriverScout.App;

internal sealed class ManualForm : Form
{
    private readonly TextBox _input;
    private readonly SearchPanel _search;
    private readonly Button _copyLinks;
    private string[] _ids = [];

    public ManualForm(Labels labels, ComputerInfo computer, Settings settings, string? initialId = null)
    {
        Text = labels.T("Ручной поиск", "Manual search");
        StartPosition = FormStartPosition.CenterParent;
        Size = new(755, 535);
        MinimumSize = new(445, 330);
        AutoScaleMode = AutoScaleMode.Dpi;
        var prompt = labels.T("Вставьте Hardware IDs, по одному на строку.", "Paste one hardware ID per line.");
        _input = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = Ui.IdFont,
            AccessibleName = prompt,
            MaxLength = 100_000
        };
        var status = Ui.Label("", Ui.TextStyle.Muted);
        _search = new SearchPanel(labels, computer, text => status.Text = text, manual: true);
        _search.SetProviders(settings);
        _copyLinks = Ui.Button(labels.T("Копировать все ссылки", "Copy all links"), () => _search.CopyLinks(_ids), Glyph.Clipboard, Ui.ButtonStyle.Primary);
        _copyLinks.Enabled = false;
        var close = Ui.Button(labels.T("Закрыть", "Close"), Close);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        var actions = Ui.Row();
        var decode = Ui.Button(labels.T("Распознать офлайн", "Decode offline"), () =>
        {
            var result = string.Join(Environment.NewLine + Environment.NewLine,
                _ids.Select(id => OfflineDecoder.Decode(id).Describe(labels)));
            DiagnosticPreview.Show(this, labels, labels.T("Офлайн-декодер", "Offline decoder"), result);
        }, Glyph.Chip);
        decode.Enabled = false;
        actions.WrapContents = true;
        actions.Controls.AddRange([decode, _copyLinks, close]);
        var search = Ui.Card();
        search.Add(_search);
        var body = Ui.Stack(16);
        body.Add(Ui.Label(Text, Ui.TextStyle.Heading));
        body.Add(Ui.Label(prompt, Ui.TextStyle.Muted));
        body.Add(_input, SizeType.Percent, 33);
        body.Add(Ui.Scroll(search), SizeType.Percent, 67);
        body.Add(actions);
        body.Add(status);
        Controls.Add(body);
        Ui.PrepareDialog(this);
        _input.TextChanged += (_, _) =>
        {
            _ids = _input.Lines.Select(id => id.Trim()).Where(id => id.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var valid = _ids.Length is > 0 and <= ReportImport.MaxIdsPerList &&
                _ids.All(id => id.Length <= ReportImport.MaxStringLength && !id.Any(char.IsControl));
            decode.Enabled = valid;
            if (!valid)
            {
                _ids = [];
                if (_input.TextLength > 0)
                    status.Text = labels.T("Проверьте ID и ограничения ввода.", "Check the IDs and input limits.");
            }
            else
                status.Text = "";
            _search.SetIds(_ids, [], null, settings.PreferredId);
            _copyLinks.Enabled = _ids.Length > 0 && settings.Providers().Any(p => p.Enabled);
        };
        _search.SetIds([], [], null, settings.PreferredId);
        if (initialId is not null)
            _input.Text = initialId;
        ActiveControl = _input;
    }
}

internal sealed class ExportOptions : Form
{
    private readonly CheckBox _instance;
    private readonly CheckBox _driverKey;
    private readonly CheckBox _customProviders;
    private readonly CheckBox _logExcerpt;
    private readonly ComboBox _scope;
    public bool IncludeInstance => _instance.Checked;
    public bool IncludeDriverKey => _driverKey.Checked;
    public bool IncludeCustomProviders => _customProviders.Checked;
    public bool IncludeLogExcerpt => _logExcerpt.Checked;
    public ReportScope Scope => Ui.Value(_scope, ReportScope.Actionable);

    public ExportOptions(Labels labels, ReportScope initialScope, DiagnosticSnapshot? snapshot)
    {
        Text = labels.T("Экспорт отчёта", "Export report");
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Size = new(620, snapshot?.IsStale == true ? 555 : 450);
        _scope = Ui.Combo(labels.T("Область отчёта", "Report scope"));
        Ui.Choices(_scope, Enum.GetValues<ReportScope>(), scope => scope switch
        {
            ReportScope.MissingDriver => labels.T("Только без драйвера", "Missing drivers only"),
            ReportScope.AllProblems => labels.Filter(DeviceFilter.AllProblems),
            ReportScope.CurrentFilter => labels.T("По фильтру (без контекста дерева)", "Filter matches (exclude tree context)"),
            ReportScope.All => labels.Filter(DeviceFilter.All),
            _ => labels.Filter(DeviceFilter.Actionable)
        }, initialScope);
        _instance = Option("Instance ID и серийные номера. В JSON также пути, расположение и ContainerId",
            "Instance IDs and serials. JSON includes paths, location and ContainerId too");
        _driverKey = Option("Ключ драйвера (DriverKey)", "Driver key (DriverKey)");
        _logExcerpt = Option("Очищенная выдержка SetupAPI (уровни и коды)", "Sanitized SetupAPI excerpt (severity and codes)");
        _logExcerpt.Enabled = snapshot?.Devices.Any(d => d.Installation?.SanitizedExcerpt is { Length: > 0 }) == true;
        _customProviders = Option("Ссылки из пользовательских шаблонов", "Links from custom search templates");
        var ok = Ui.Button(labels.T("Продолжить", "Continue"), () => DialogResult = DialogResult.OK, Glyph.Export, Ui.ButtonStyle.Primary);
        var cancel = Ui.Button(labels.T("Отмена", "Cancel"), () => DialogResult = DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        var buttons = Ui.Row();
        buttons.Controls.AddRange([ok, cancel]);
        var body = Ui.Card(16);
        body.Add(Ui.Label(Text, Ui.TextStyle.Heading));
        body.Add(Ui.Label(_scope.AccessibleName!));
        body.Add(_scope);
        if (snapshot?.FailedAttempt is { } failure)
        {
            var warning = Ui.Label(failure.DescribeStale(snapshot.ScannedAt, labels), Ui.TextStyle.Heading);
            warning.ForeColor = UiTheme.Status(DeviceState.Problem);
            Ui.Wrap(warning, body);
            body.Add(warning);
        }

        if (snapshot?.SnapshotFreshness == SnapshotFreshness.HardwareChanged)
            body.Add(Ui.Label(labels.T("Изменения PnP: данные могли устареть.", "PnP changes: snapshot may be stale."), Ui.TextStyle.Heading));
        body.Add(Ui.Label(labels.T("Профиль для передачи", "Sharing profile"), Ui.TextStyle.Heading));
        var preview = Ui.Label(labels.T(
            "В отчёте: сведения о ПК, устройствах и драйверах, диагностические данные. HTML и JSON включают встроенные поисковые ссылки.",
            "Included: computer, device and driver details, and diagnostic data. HTML and JSON include built-in search links."), Ui.TextStyle.Muted);
        Ui.Wrap(preview, body);
        body.Add(preview);
        body.Add(Ui.Label(labels.T("Дополнительно", "Optional data")));
        body.Add(_instance);
        body.Add(_driverKey);
        body.Add(_customProviders);
        body.Add(_logExcerpt);
        var hint = Ui.Label(labels.T("Проверьте текст отчёта перед передачей. Свои ссылки могут содержать закрытые адреса и секреты.",
            "Review report text before sharing. Custom links can contain private addresses and secrets."), Ui.TextStyle.Muted);
        Ui.Wrap(hint, body);
        body.Add(hint);
        body.Add(buttons);
        Controls.Add(Ui.Scroll(body));
        Ui.PrepareDialog(this);

        CheckBox Option(string ru, string en) => new() { AutoSize = true, Text = labels.T(ru, en) };
    }
}

internal sealed class SettingsForm : Form
{
    private readonly Settings _settings;
    private readonly Labels _labels;
    private readonly ComboBox _language;
    private readonly ComboBox _theme;
    private readonly ComboBox _filter;
    private readonly ComboBox _id;
    private readonly ComboBox _default;
    private readonly DataGridView _providers = new()
    {
        Dock = DockStyle.Fill,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect
    };

    public SettingsForm(Labels labels, Settings settings)
    {
        _settings = settings;
        _labels = labels;
        Text = T("Настройки", "Settings");
        StartPosition = FormStartPosition.CenterParent;
        Size = new(825, 620);
        MinimumSize = new(465, 385);
        AutoScaleMode = AutoScaleMode.Dpi;

        _language = Ui.Combo(T("Язык", "Language"));
        Ui.Choices(_language, new[] { "ru", "en" }, v => v == "ru" ? "Русский" : "English", settings.Language);
        _theme = Ui.Combo(T("Тема", "Theme"));
        Ui.Choices(_theme, Enum.GetValues<Theme>(), theme => theme switch
        {
            Theme.Light => T("Светлая", "Light"),
            Theme.Dark => T("Тёмная", "Dark"),
            _ => T("Системная", "System")
        }, settings.Theme);
        _filter = Ui.Combo(T("Фильтр по умолчанию", "Default device filter"));
        Ui.Choices(_filter, Enum.GetValues<DeviceFilter>(), labels.Filter, settings.Filter);
        _id = Ui.Combo(T("Предпочтительный ID", "Preferred ID"));
        Ui.Choices(_id, Enum.GetValues<IdKind>(), labels.Kind, settings.PreferredId);
        _default = Ui.Combo(T("Сервис по умолчанию", "Default provider"));
        var providers = settings.Providers();
        Ui.Choices<SearchProvider>(_default, providers, labels.Provider,
            providers.FirstOrDefault(p => p.Key == settings.DefaultProvider));
        _providers.AccessibleName = T("Поисковые сервисы", "Search providers");
        _providers.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = T("Вкл.", "On"), FillWeight = 22 });
        _providers.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("Сервис", "Provider"), FillWeight = 92 });
        _providers.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("HTTPS-шаблон", "HTTPS template"), FillWeight = 158 });
        _providers.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = T("Порядок", "Order"), FillWeight = 38 });
        foreach (var provider in providers)
        {
            var builtIn = SearchProvider.BuiltIn.Any(p => p.Key.Equals(provider.Key, StringComparison.OrdinalIgnoreCase));
            var index = _providers.Rows.Add(provider.Enabled, provider.Name, provider.Template, provider.Order);
            var row = _providers.Rows[index];
            row.Tag = provider.Key;
            row.Cells[1].ReadOnly = builtIn;
            row.Cells[2].ReadOnly = builtIn;
        }

        var edit = Ui.Row(wrap: true);
        edit.Controls.AddRange([Ui.Button(T("Добавить сервис", "Add provider"), () =>
        {
            var index = _providers.Rows.Add(true, "", "", 100);
            _providers.Rows[index].Tag = Guid.NewGuid().ToString("N");
            _providers.CurrentCell = _providers.Rows[index].Cells[1];
            _providers.BeginEdit(true);
        }), Ui.Button(T("Удалить свой сервис", "Remove custom provider"), () =>
        {
            if (_providers.CurrentRow is { } row && !row.Cells[1].ReadOnly)
                _providers.Rows.Remove(row);
        })]);

        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        fields.ColumnStyles.Add(new(SizeType.AutoSize));
        fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        foreach (var field in new[] { _language, _theme, _filter, _id, _default })
        {
            var index = fields.RowCount++;
            fields.RowStyles.Add(new(SizeType.AutoSize));
            fields.Controls.Add(Ui.Label(field.AccessibleName!), 0, index);
            fields.Controls.Add(field, 1, index);
        }

        var save = Ui.Button(T("Сохранить", "Save"), Save, style: Ui.ButtonStyle.Primary);
        var cancel = Ui.Button(T("Отмена", "Cancel"), () => DialogResult = DialogResult.Cancel);
        AcceptButton = save;
        CancelButton = cancel;
        var buttons = Ui.Row();
        buttons.Controls.AddRange([save, cancel]);
        var general = Ui.Card();
        general.Add(Ui.Label(T("Общие настройки", "General settings"), Ui.TextStyle.Heading));
        general.Add(fields);
        var restart = Ui.Label(T("Язык и тема применяются при следующем запуске.", "Language and theme apply on next launch."), Ui.TextStyle.Muted);
        Ui.Wrap(restart, general);
        general.Add(restart);
        var body = Ui.Stack(16);
        body.Add(general);
        body.Add(Ui.Label(T("Поисковые сервисы", "Search providers"), Ui.TextStyle.Heading));
        var templates = Ui.Label(T("Пользовательские HTTPS-шаблоны должны содержать {id}.", "Custom HTTPS templates require {id}."), Ui.TextStyle.Muted);
        Ui.Wrap(templates, body);
        body.Add(templates);
        body.Add(_providers, SizeType.Percent, 100);
        body.Add(edit);
        body.Add(buttons);
        Controls.Add(body);
        Ui.PrepareDialog(this);
    }

    private string T(string ru, string en) => _labels.T(ru, en);

    private void Save()
    {
        if (!_providers.EndEdit())
            return;

        var disabled = new List<string>();
        var custom = new List<SearchProvider>();
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _providers.Rows)
        {
            var key = (string)row.Tag!;
            var name = Convert.ToString(row.Cells[1].Value)?.Trim() ?? "";
            var template = Convert.ToString(row.Cells[2].Value)?.Trim() ?? "";
            if (!int.TryParse(Convert.ToString(row.Cells[3].Value), out var rank))
            {
                InvalidRow(row, 3, T("Порядок должен быть целым числом.", "Order must be an integer."));
                return;
            }

            order[key] = rank;
            if (row.Cells[0].Value is not true)
                disabled.Add(key);
            if (row.Cells[1].ReadOnly)
                continue;

            var provider = new SearchProvider(key, name, template, ProviderCategory.ThirdParty, Order: rank);
            if (name.Length == 0 || provider.Build(@"PCI\VEN_1234&DEV_5678") is null)
            {
                InvalidRow(row, name.Length == 0 ? 1 : 2,
                    T("Укажите название и допустимый HTTPS-шаблон с {id}.", "Enter a name and a valid HTTPS template with {id}."));
                return;
            }

            custom.Add(provider);
        }

        _settings.Language = Ui.Value(_language, "ru");
        _settings.Theme = Ui.Value(_theme, Theme.System);
        _settings.Filter = Ui.Value(_filter, DeviceFilter.Actionable);
        _settings.PreferredId = Ui.Value(_id, IdKind.Full);
        var preferred = Ui.Value<SearchProvider?>(_default, null)?.Key;
        _settings.DisabledProviders = disabled.ToArray();
        _settings.ProviderOrder = order;
        _settings.CustomProviders = custom.ToArray();
        var enabled = _settings.Providers().Where(p => p.Enabled).ToArray();
        _settings.DefaultProvider = enabled.FirstOrDefault(p => p.Key == preferred)?.Key ?? enabled.FirstOrDefault()?.Key ?? "";
        DialogResult = DialogResult.OK;
    }

    private void InvalidRow(DataGridViewRow row, int column, string error)
    {
        _providers.CurrentCell = row.Cells[column];
        Ui.Error(this, error);
    }
}
