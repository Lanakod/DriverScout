using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DriverScout.Core;

namespace DriverScout.App;

internal static class Ui
{
    internal static Button Button(string text, Action action)
    {
        var button = new Button { AutoSize = true, Text = text, Padding = new(7, 3, 7, 3) };
        button.Click += (_, _) => action();
        return button;
    }

    internal static Label Label(string text) => new() { AutoSize = true, Text = text, Anchor = AnchorStyles.Left };

    internal static FlowLayoutPanel Row(bool wrap = false) => new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        WrapContents = wrap,
        Margin = new(0, 0, 0, 6)
    };

    internal static TableLayoutPanel Stack(int padding = 0) => new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        Padding = new(padding),
        Margin = Padding.Empty
    };

    internal static void Add(this TableLayoutPanel stack, Control control, SizeType type = SizeType.AutoSize, float size = 0)
    {
        var row = stack.RowCount++;
        stack.RowStyles.Add(new(type, size));
        stack.Controls.Add(control, 0, row);
    }

    internal static ComboBox Combo(string accessibleName) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = accessibleName,
        Anchor = AnchorStyles.Left | AnchorStyles.Right
    };

    internal static void Choices<T>(ComboBox combo, IEnumerable<T> items, Func<T, string> display, T? selected)
    {
        combo.Items.Clear();
        foreach (var item in items)
            combo.Items.Add(new Choice<T>(item, display(item)));
        for (var index = 0; index < combo.Items.Count; index++)
        {
            if (combo.Items[index] is Choice<T> choice && EqualityComparer<T>.Default.Equals(choice.Value, selected))
            {
                combo.SelectedIndex = index;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    internal static T Value<T>(ComboBox combo, T fallback) =>
        combo.SelectedItem is Choice<T> choice ? choice.Value : fallback;

    internal static void Open(IWin32Window owner, string url, Labels labels)
    {
        var uri = SearchProvider.ValidateHttps(url);
        if (uri is null)
        {
            Error(owner, labels.T("Некорректная HTTPS-ссылка.", "Invalid HTTPS link."));
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Error(owner, labels.T("Не удалось открыть браузер.", "Could not open the browser.") + "\n" + ex.Message);
        }
    }

    internal static void Copy(IWin32Window owner, string? text, Labels labels)
    {
        if (string.IsNullOrEmpty(text))
            return;
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException ex)
        {
            Error(owner, labels.T("Буфер обмена недоступен.", "Clipboard unavailable.") + "\n" + ex.Message);
        }
    }

    internal static void Error(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "DriverScout", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }
}
