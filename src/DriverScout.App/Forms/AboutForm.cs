using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using DriverScout.Core;

namespace DriverScout.App;

internal sealed class AboutForm : Form
{
    private const string Website = "https://lanakod.com";
    private const string Profile = "https://github.com/Lanakod";
    private const string Repository = Profile + "/DriverScout";
    private readonly Labels _labels;

    internal AboutForm(Labels labels, Image? logo)
    {
        _labels = labels;
        Text = T("О программе", "About");
        Size = new(690, 500);
        MinimumSize = new(400, 280);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;

        var assembly = typeof(Program).Assembly;
        var build = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "DriverScout.Edition")?.Value
            ?? T("Сборка разработчика", "Development build");
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var candidate = version.Split('+', 2).Skip(1).FirstOrDefault()?.Split('.').LastOrDefault();
        var commit = candidate is { Length: 40 or 64 } && candidate.All(char.IsAsciiHexDigit) ? candidate : null;

        var card = Ui.Card(16);
        var heading = Ui.Row(wrap: true);
        if (logo is not null)
            heading.Controls.Add(new PictureBox
            {
                Image = logo,
                Size = new(44, 44),
                SizeMode = PictureBoxSizeMode.Zoom,
                Margin = new(0, 0, 12, 4),
                TabStop = false
            });
        heading.Controls.Add(Ui.Label($"DriverScout {Program.Version}", Ui.TextStyle.Title));
        card.Add(heading);
        var release = Ui.Label("Hardware Topology & Performance", Ui.TextStyle.Heading);
        Ui.Wrap(release, card);
        card.Add(release);
        var description = Ui.Label(T("Офлайн-диагностика устройств Windows и поиск источников драйверов.",
            "Offline Windows device diagnostics and driver-source lookup."));
        Ui.Wrap(description, card);
        card.Add(description);
        card.Add(Ui.Label(T("Максим Малахов (Maxim Malakhov) · Lanakod · DevOps / NetOps",
            "Maxim Malakhov (Максим Малахов) · Lanakod · DevOps / NetOps"), Ui.TextStyle.Heading));
        var copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        card.Add(Ui.Label($"MIT + NO CLAUDE License (MITNC-1.0) · {copyright}", Ui.TextStyle.Muted));

        var buildLine = $"{build} · {RuntimeInformation.FrameworkDescription} · {RuntimeInformation.ProcessArchitecture}";
        var buildLabel = Ui.Label(buildLine);
        Ui.Wrap(buildLabel, card);
        card.Add(buildLabel);
        if (commit is not null)
        {
            var revision = Ui.Label($"Git {commit}", Ui.TextStyle.Muted);
            Ui.Wrap(revision, card);
            card.Add(revision);
        }
        card.Add(Ui.Label(T("Без телеметрии", "No telemetry"), Ui.TextStyle.Muted));

        Button Open(string ru, string en, string url) =>
            Ui.Button(T(ru, en), () => Ui.Open(this, url, labels), Glyph.External, compact: true);

        var links = Ui.Row(wrap: true);
        links.Controls.AddRange([
            Open("Сайт разработчика", "Developer website", Website),
            Open("GitHub разработчика", "Developer GitHub", Profile),
            Open("Исходный код", "Source code", Repository),
            Open("Скачать последнюю версию", "Download latest release", Repository + "/releases/latest"),
            Open("Сообщить об ошибке", "Report a bug", Repository + "/issues/new/choose"),
            Open("Лицензия", "License", Repository + "/blob/master/LICENSE"),
            Ui.Button(T("Лицензии сторонних компонентов", "Third-party licenses"), ShowNotices, compact: true)
        ]);
        card.Add(links);
        var status = Ui.Label("", Ui.TextStyle.Muted);
        var actions = Ui.Row(wrap: true);
        actions.Controls.Add(Ui.Button(T("Копировать сведения о сборке", "Copy build information"), () =>
        {
            var information = $"DriverScout {Program.Version}{Environment.NewLine}{buildLine}";
            if (commit is not null)
                information += $"{Environment.NewLine}Git: {commit}";
            if (Ui.Copy(this, information, labels))
                status.Text = T("Скопировано.", "Copied.");
        }, Glyph.Clipboard, compact: true));
        var close = Ui.Button(T("Закрыть", "Close"), Close, compact: true);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.Add(close);
        card.Add(actions);
        card.Add(status);
        Controls.Add(Ui.Scroll(card));
        Ui.PrepareDialog(this);
    }

    private string T(string ru, string en) => _labels.T(ru, en);

    private void ShowNotices()
    {
        var notices = new StringBuilder();
        var assembly = typeof(Program).Assembly;
        foreach (var (resource, heading) in new[]
        {
            ("DriverScout.DataNotices", ""),
            ("DriverScout.RuntimeLicense.Core", ".NET Runtime"),
            ("DriverScout.RuntimeLicense.Desktop", ".NET Desktop Runtime"),
            ("DriverScout.RuntimeLicense.Notices", ".NET third-party notices")
        })
        {
            using var input = assembly.GetManifestResourceStream(resource);
            if (input is null)
                continue;
            using var reader = new StreamReader(input);
            if (heading.Length > 0)
                notices.AppendLine(heading);
            notices.AppendLine(reader.ReadToEnd()).AppendLine();
        }

        using var dialog = new Form
        {
            Text = T("Лицензии сторонних компонентов", "Third-party licenses"),
            Size = new(755, 535),
            MinimumSize = new(400, 240),
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var body = Ui.Stack(16);
        body.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = Ui.IdFont,
            Text = notices.ToString(),
            AccessibleName = dialog.Text
        }, SizeType.Percent, 100);
        var actions = Ui.Row(wrap: true);
        actions.Controls.Add(Ui.Button(T("Условия .NET для Windows", ".NET license terms for Windows"), () =>
            Ui.Open(dialog, "https://github.com/dotnet/core/blob/main/license-information-windows.md", _labels), compact: true));
        var close = Ui.Button(T("Закрыть", "Close"), dialog.Close, compact: true);
        close.DialogResult = DialogResult.Cancel;
        dialog.CancelButton = close;
        actions.Controls.Add(close);
        body.Add(actions);
        dialog.Controls.Add(body);
        Ui.PrepareDialog(dialog);
        dialog.ShowDialog(this);
    }
}
