using DriverScout.Core;

namespace DriverScout.App;

internal sealed class ComparisonForm : Form
{
    internal ComparisonForm(Labels labels, SnapshotDiff diff)
    {
        string T(string ru, string en) => labels.T(ru, en);
        Text = T("Сравнение сканирований", "Scan comparison");
        Size = new(850, 570);
        MinimumSize = new(460, 315);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;

        var body = Ui.Stack(12);
        var summary = Ui.Label(diff.Summary(labels), Ui.TextStyle.Heading);
        Ui.Wrap(summary, body);
        body.Add(summary);
        var dates = Ui.Label($"{Time(diff.BeforeTime)} → {Time(diff.AfterTime)}", Ui.TextStyle.Muted);
        dates.Text += $" · {diff.BeforeCoverage} → {diff.AfterCoverage} · {diff.BeforeFreshness} → {diff.AfterFreshness}";
        Ui.Wrap(dates, body);
        body.Add(dates);
        foreach (var warning in diff.Warnings)
        {
            var line = Ui.Label(SnapshotDiff.WarningText(warning, labels), Ui.TextStyle.Muted);
            Ui.Wrap(line, body);
            body.Add(line);
        }
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AccessibleName = T("Изменения устройств", "Device changes"),
            ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText
        };
        grid.Columns.Add("kind", T("Изменение", "Change"));
        grid.Columns.Add("device", T("Устройство", "Device"));
        grid.Columns.Add("before", T("Код до", "Before code"));
        grid.Columns.Add("after", T("Код после", "After code"));
        grid.Columns[1].FillWeight = 145;
        grid.Columns[2].FillWeight = grid.Columns[3].FillWeight = 48;
        foreach (var change in diff.Changes)
        {
            var row = grid.Rows.Add(SnapshotDiff.KindText(change.Kind, labels), change.Name,
                change.BeforeCode?.ToString() ?? "—", change.AfterCode?.ToString() ?? "—");
            grid.Rows[row].Cells[1].ToolTipText = change.Name + Environment.NewLine + change.Context(labels);
        }
        body.Add(grid, SizeType.Percent, 100);

        var actions = Ui.Row(wrap: true);
        actions.Controls.Add(Ui.Button(T("Экспорт изменений", "Export changes"), () =>
        {
            using var save = new SaveFileDialog { Filter = "JSON (*.json)|*.json|TXT (*.txt)|*.txt", FileName = "driverscout-changes" };
            if (save.ShowDialog(this) != DialogResult.OK)
                return;
            try { File.WriteAllText(save.FileName, save.FilterIndex == 1 ? diff.ToJson() : diff.ToText(labels)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Ui.Error(this, T("Ошибка экспорта.", "Export failed.") + "\n" + ex.Message);
            }
        }, Glyph.Export));
        var close = Ui.Button(T("Закрыть", "Close"), Close);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.Add(close);
        body.Add(actions);
        Controls.Add(body);
        Ui.PrepareDialog(this);

        string Time(DateTimeOffset? time) => time?.ToString("yyyy-MM-dd HH:mm zzz") ?? T("Дата недоступна", "Date unavailable");
    }
}

internal sealed class BulkForm : Form
{
    private const int TabLimit = 8;

    internal BulkForm(Labels labels, IReadOnlyList<Device> devices, HashSet<Device> processed, ComputerInfo computer,
        IEnumerable<SearchProvider> providers, Func<string> renderHtml, DiagnosticSnapshot? snapshot)
    {
        string T(string ru, string en) => labels.T(ru, en);
        Text = T("Массовый поиск", "Bulk driver search");
        Size = new(770, 560);
        MinimumSize = new(450, 365);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        var target = SearchTarget.Resolve(computer);
        var provider = Ui.Combo(T("Поисковый провайдер", "Search provider"));
        var available = providers.Where(item => item.Enabled).ToArray();
        Ui.Choices(provider, available, labels.Provider, available.FirstOrDefault());

        var body = Ui.Stack(12);
        var caption = Ui.Label(T($"Устройств в очереди: {devices.Count}", $"Devices in queue: {devices.Count}"), Ui.TextStyle.Heading);
        Ui.Wrap(caption, body);
        body.Add(caption);
        body.Add(provider);
        var queue = new ListBox
        {
            Dock = DockStyle.Fill,
            HorizontalScrollbar = true,
            IntegralHeight = false,
            AccessibleName = T("Очередь ручного поиска", "Manual search queue")
        };
        foreach (var device in devices)
            queue.Items.Add(QueueText(device));
        queue.SelectedIndex = 0;
        body.Add(Ui.Field(queue), SizeType.Percent, 100);
        var status = Ui.Label("", Ui.TextStyle.Muted);
        Ui.Wrap(status, body);

        var selected = Ui.Row(wrap: true);
        selected.Controls.Add(Ui.Button(T("Предыдущее", "Previous"), () => Step(-1), compact: true));
        selected.Controls.Add(Ui.Button(T("Следующее", "Next"), () => Step(1), compact: true));
        selected.Controls.Add(Ui.Button(T("Найти текущее", "Search current"), () =>
        {
            var url = Links([devices[queue.SelectedIndex]]).FirstOrDefault();
            if (url is not null)
                Ui.Open(this, url.AbsoluteUri, labels);
            else
                status.Text = T("Нет поисковой ссылки.", "No search link is available.");
        }, Glyph.External, compact: true));
        var mark = Ui.Button("", () => { }, compact: true);
        mark.Click += (_, _) =>
        {
            var index = queue.SelectedIndex;
            var device = devices[index];
            if (!processed.Remove(device))
                processed.Add(device);
            queue.Items[index] = QueueText(device);
            queue.SelectedIndex = index;
            UpdateMark();
        };
        selected.Controls.Add(mark);
        queue.SelectedIndexChanged += (_, _) => UpdateMark();
        UpdateMark();
        body.Add(selected);

        var batch = Ui.Row(wrap: true);
        batch.Controls.Add(Ui.Button(T("Копировать Hardware IDs", "Copy Hardware IDs"), () =>
            Copy(DeviceGroups.OriginalIds(devices)), Glyph.Clipboard, compact: true));
        batch.Controls.Add(Ui.Button(T("Копировать ссылки", "Copy links"), () =>
            Copy(Links(devices).Select(url => url.AbsoluteUri)), Glyph.Clipboard, compact: true));
        batch.Controls.Add(Ui.Button(T("Открыть ссылки…", "Open links…"), () =>
        {
            var urls = Links(devices).Take(TabLimit + 1).ToArray();
            if (urls.Length == 0)
            {
                status.Text = T("Нет поисковых ссылок.", "No search links are available.");
                return;
            }
            var count = Math.Min(urls.Length, TabLimit);
            var prompt = T($"Открыть вкладок: {count}?", $"Open {count} browser tabs?");
            if (urls.Length > TabLimit)
                prompt += "\n" + T("Откроются только первые восемь ссылок.", "Only the first eight links will open.");
            if (MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                foreach (var url in urls.Take(count))
                    Ui.Open(this, url.AbsoluteUri, labels);
        }, Glyph.External, compact: true));
        batch.Controls.Add(Ui.Button(T("Отчёт HTML", "HTML report"), () =>
        {
            if (snapshot?.FailedAttempt is { } failure &&
                MessageBox.Show(this, failure.DescribeStale(snapshot.ScannedAt, labels), Text, MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return;
            using var save = new SaveFileDialog { Filter = "HTML (*.html)|*.html", FileName = "driverscout-selection" };
            if (save.ShowDialog(this) != DialogResult.OK)
                return;
            try { File.WriteAllText(save.FileName, renderHtml()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Ui.Error(this, T("Ошибка экспорта.", "Export failed.") + "\n" + ex.Message);
            }
        }, Glyph.Export, compact: true));
        var close = Ui.Button(T("Закрыть", "Close"), Close, compact: true);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        batch.Controls.Add(close);
        body.Add(batch);
        body.Add(status);
        Controls.Add(body);
        Ui.PrepareDialog(this);

        string QueueText(Device device) => (processed.Contains(device) ? "✓ " : "") +
            (device.Name.Length > 0 ? device.Name : T("Неизвестное устройство", "Unknown device")) +
            (device.HardwareIds.FirstOrDefault() is { } id ? " · " + id : "");
        void Step(int offset) => queue.SelectedIndex = Math.Clamp(queue.SelectedIndex + offset, 0, devices.Count - 1);
        void UpdateMark()
        {
            if (queue.SelectedIndex < 0)
                return;
            mark.Text = mark.AccessibleName = processed.Contains(devices[queue.SelectedIndex]) ?
                T("Снять отметку", "Clear processed mark") : T("Обработано", "Mark processed");
        }
        IEnumerable<Uri> Links(IEnumerable<Device> items) => Ui.Value<SearchProvider?>(provider, null) is { } chosen
            ? DeviceGroups.SearchLinks(items, chosen, target) : [];
        void Copy(IEnumerable<string> lines)
        {
            var text = string.Join(Environment.NewLine, lines);
            if (text.Length == 0)
                status.Text = T("Нет данных для копирования.", "Nothing to copy.");
            else if (Ui.Copy(this, text, labels))
                status.Text = T("Скопировано.", "Copied.");
        }
    }
}
