using DriverScout.Core;
using DriverScout.Windows;

namespace DriverScout.App;

internal static class DiagnosticPreview
{
    internal static void Show(Form owner, Labels labels, string caption, string content)
    {
        using var form = new Form
        {
            Text = caption,
            Size = new(760, 545),
            MinimumSize = new(380, 280),
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var body = Ui.Stack(12);
        var area = TextArea(caption);
        area.Text = content;
        form.Shown += (_, _) => area.Select(0, 0);
        body.Add(Ui.Field(area), SizeType.Percent, 100);
        var buttons = Ui.Row(wrap: true);
        buttons.Controls.Add(Ui.Button(labels.T("Копировать", "Copy"), () => Ui.Copy(form, content, labels), Glyph.Clipboard));
        var close = Ui.Button(labels.T("Закрыть", "Close"), form.Close);
        close.DialogResult = DialogResult.Cancel;
        form.CancelButton = close;
        buttons.Controls.Add(close);
        body.Add(buttons);
        form.Controls.Add(body);
        Ui.PrepareDialog(form);
        form.ShowDialog(owner);
    }

    internal static TextBox TextArea(string caption) => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = true,
        AccessibleName = caption,
        BorderStyle = BorderStyle.None,
        MaxLength = InstallationLog.MaxSectionBytes
    };
}

internal sealed class TicketForm : Form
{
    internal TicketForm(Device device, DiagnosticSnapshot snapshot, Labels labels)
    {
        string T(string ru, string en) => labels.T(ru, en);
        Text = T("Карточка устройства", "Support card");
        Size = new(900, 590);
        MinimumSize = new(440, 350);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        var body = Ui.Stack(12);
        var sections = SupportCard.Fields(device, snapshot.Computer, labels, Program.Version, snapshot.ScannedAt,
            snapshot.Imported, snapshot.IsStale, snapshot);
        body.Add(Ui.Label(Text, Ui.TextStyle.Heading));
        var note = Ui.Label(T("Снимите отметки с ненужных полей. Проверьте текст перед отправкой.",
            "Uncheck fields to omit them. Review the text before sharing."), Ui.TextStyle.Muted);
        Ui.Wrap(note, body);
        body.Add(note);
        var columns = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            ColumnStyles = { new(SizeType.Percent, 34), new(SizeType.Percent, 66) },
            RowStyles = { new(SizeType.Percent, 100) }
        };
        var choose = Ui.Stack(4);
        choose.AutoSize = true;
        choose.Dock = DockStyle.Top;
        var options = new Dictionary<TicketField, CheckBox>();
        var preview = DiagnosticPreview.TextArea(T("Предпросмотр", "Preview"));
        var markdown = new CheckBox { Text = "Markdown", AutoSize = true };
        var copy = Ui.Button(T("Копировать карточку", "Copy card"), () => Ui.Copy(this, preview.Text, labels), Glyph.Clipboard);
        foreach (var (field, entry) in sections)
        {
            var check = new CheckBox { Text = entry.Caption, Checked = true, AutoSize = true };
            options[field] = check;
            check.CheckedChanged += (_, _) => RefreshText();
            choose.Add(check);
        }
        columns.Controls.Add(Ui.Scroll(choose), 0, 0);
        columns.Controls.Add(Ui.Field(preview), 1, 0);
        body.Add(columns, SizeType.Percent, 100);
        var actions = Ui.Row(wrap: true);
        var close = Ui.Button(T("Закрыть", "Close"), Close);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.AddRange([markdown, copy, close]);
        markdown.CheckedChanged += (_, _) => RefreshText();
        body.Add(actions);
        Controls.Add(body);
        Ui.PrepareDialog(this);
        RefreshText();

        void RefreshText()
        {
            preview.Text = SupportCard.Render(sections, options.Where(pair => pair.Value.Checked).Select(pair => pair.Key),
                markdown.Checked).ReplaceLineEndings();
            copy.Enabled = preview.Text.Length > 0;
        }
    }
}

internal sealed class InstallationForm : Form
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Labels _labels;
    private readonly bool _imported;
    private readonly TextBox _instance = new() { Dock = DockStyle.Fill, MaxLength = ReportImport.MaxStringLength };
    private readonly TextBox _summary;
    private readonly Button _local;
    private readonly Button _file;
    private readonly Button _cancel;
    private readonly CheckBox _raw;
    private readonly CheckBox _publish;
    private LogAnalysis? _analysis;
    private CancellationTokenSource? _inFlight;

    internal InstallHistory? Result { get; private set; }

    internal InstallationForm(Device device, bool imported, Labels labels)
    {
        _labels = labels;
        _imported = imported;
        Result = device.Installation;
        Text = T("История установки", "Installation history");
        Size = new(830, 610);
        MinimumSize = new(430, 365);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        var body = Ui.Stack(12);
        body.Add(Ui.Label(Text, Ui.TextStyle.Heading));
        var note = Ui.Label(imported ? T("Источник: импортированный отчёт. Выберите журнал исходного ПК. Проверьте принадлежность файла и точный Instance ID.",
            "Source: imported report. Choose a log from the source PC. Verify the file and the exact Instance ID.") :
            T("Поиск по точному Instance ID · только по запросу · последние 32 МиБ",
                "Exact Instance ID only · on demand · last 32 MiB"), Ui.TextStyle.Muted);
        Ui.Wrap(note, body);
        body.Add(note);
        _instance.Text = device.InstanceId;
        if (imported && string.IsNullOrWhiteSpace(device.InstanceId))
        {
            var manual = Ui.Label(T("ID введён вручную: связь с устройством не подтверждена.",
                "Manually entered IDs cannot confirm the device identity."), Ui.TextStyle.Muted);
            Ui.Wrap(manual, body);
            body.Add(manual);
        }
        _instance.AccessibleName = "Device Instance ID";
        _instance.ReadOnly = device.InstanceId.Length > 0 || !imported;
        _instance.PlaceholderText = T("Введите точный Instance ID с исходного компьютера", "Enter the exact Instance ID from the source computer");
        body.Add(Ui.Field(_instance, 4));
        var row = Ui.Row(wrap: true);
        _local = Ui.Button(T("Прочитать локальный журнал", "Read local log"), null, compact: true);
        if (!imported)
            row.Controls.Add(_local);
        _file = Ui.Button(T("Выбрать журнал…", "Choose log…"), null, compact: true);
        _cancel = Ui.Button(T("Отменить чтение", "Cancel reading"), () => _inFlight?.Cancel(), compact: true);
        _cancel.Enabled = false;
        row.Controls.AddRange([_file, _cancel]);
        body.Add(row);
        _summary = DiagnosticPreview.TextArea(T("События установки", "Installation events"));
        body.Add(Ui.Field(_summary), SizeType.Percent, 100);
        _raw = new CheckBox
        {
            Text = T("Исходный фрагмент · содержит личные данные", "Raw excerpt · may contain personal data"),
            AutoSize = true,
            Enabled = false
        };
        _raw.CheckedChanged += (_, _) => Display();
        body.Add(_raw);
        _publish = new CheckBox
        {
            Text = T("Сохранить сводку в текущем снимке для экспорта", "Keep summary in this snapshot for export"),
            AutoSize = true,
            Enabled = false
        };
        body.Add(_publish);
        _local.Click += async (_, _) => await ReadLog(null);
        _file.Click += async (_, _) =>
        {
            using var open = new OpenFileDialog
            {
                Title = T("Выберите SetupAPI.dev.log", "Choose SetupAPI.dev.log"),
                Filter = "SetupAPI (*.log)|*.log|TXT (*.txt)|*.txt",
                CheckFileExists = true
            };
            if (open.ShowDialog(this) == DialogResult.OK)
                await ReadLog(open.FileName);
        };
        var actions = Ui.Row(wrap: true);
        var close = Ui.Button(T("Закрыть", "Close"), Close);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.AddRange([Ui.Button(T("Копировать сводку", "Copy summary"), () => Ui.Copy(this, Summary(), labels),
            Glyph.Clipboard), close]);
        body.Add(actions);
        Controls.Add(body);
        Ui.PrepareDialog(this);
        Display();

        string Summary()
        {
            var history = _analysis?.Summary ?? device.Installation;
            if (history is not null)
                return string.Join(Environment.NewLine, history.Lines(labels));
            return string.IsNullOrWhiteSpace(_instance.Text)
                ? T("Без точного ID нельзя связать запись с устройством.", "An exact Instance ID is needed to associate a section.")
                : T("Чтение журнала ещё не запрошено.", "Log reading has not been requested.");
        }

        void Display() => _summary.Text = _raw.Checked && _analysis is { } result ? result.RawExcerpt : Summary();

        async Task ReadLog(string? file)
        {
            if (_inFlight is not null)
                return;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _inFlight = operation;
            _local.Enabled = _file.Enabled = _raw.Enabled = _publish.Enabled = _instance.Enabled = false;
            _cancel.Enabled = true;
            _summary.Text = T("Чтение…", "Reading…");
            try
            {
                var analysis = await SetupLogReader.ReadAsync(_instance.Text.Trim(), file, imported, operation.Token);
                if (operation.IsCancellationRequested || IsDisposed)
                    return;
                _analysis = analysis with
                {
                    Summary = analysis.Summary with { ManualInstance = imported && device.InstanceId.Length == 0 }
                };
                _raw.Checked = _publish.Checked = false;
                Display();
            }
            catch (OperationCanceledException) when (operation.IsCancellationRequested)
            {
                if (!IsDisposed)
                    Display();
            }
            finally
            {
                _inFlight = null;
                if (!IsDisposed)
                {
                    _local.Enabled = _file.Enabled = _instance.Enabled = true;
                    _raw.Enabled = _analysis?.RawExcerpt.Length > 0;
                    _publish.Enabled = _analysis?.Summary.State == LogReadState.Found;
                    _cancel.Enabled = false;
                }
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _stop.Cancel();
        if (_publish.Checked && _analysis is not null)
            Result = _analysis.Summary;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _local.Dispose();
            _stop.Dispose();
        }
        base.Dispose(disposing);
    }

    private string T(string ru, string en) => _labels.T(ru, en);
}
