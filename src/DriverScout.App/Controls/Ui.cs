using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DriverScout.Core;

namespace DriverScout.App;

internal static class Ui
{
    internal enum TextStyle { Body, Muted, Heading, Title }
    internal enum ButtonStyle { Standard, Selected, Primary }

    private static readonly Lazy<Font> Heading = new(() => new("Segoe UI", 13, FontStyle.Bold));
    private static readonly Lazy<Font> Title = new(() => new("Segoe UI", 20, FontStyle.Bold));
    private static readonly Lazy<Font> Monospace = new(() =>
    {
        var font = new Font("Consolas", 10);
        if (font.Name == "Consolas")
            return font;
        font.Dispose();
        return new Font(FontFamily.GenericMonospace, 10);
    });

    internal static Font IdFont => Monospace.Value;

    internal static Button Button(string text, Action? action, Glyph? glyph = null,
        ButtonStyle style = ButtonStyle.Standard, bool compact = false)
    {
        var button = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Text = text,
            Padding = compact ? new(6, 2, 6, 2) : new(8, 4, 8, 4),
            Margin = compact ? new(0, 0, 6, 4) : new(0, 0, 8, 8),
            TextImageRelation = TextImageRelation.ImageBeforeText,
            AccessibleName = text
        };
        UiTheme.Style(button, style);
        if (glyph is { } icon)
        {
            void UpdateImage()
            {
                button.Image?.Dispose();
                button.Image = Glyphs.Image(icon, button.ForeColor, Dip(button, 16));
            }
            UpdateImage();
            button.DpiChangedAfterParent += (_, _) => UpdateImage();
            button.ForeColorChanged += (_, _) => UpdateImage();
            button.Disposed += (_, _) => button.Image?.Dispose();
        }
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }

    internal static Label Label(string text, TextStyle style = TextStyle.Body) => new()
    {
        AutoSize = true,
        Text = text,
        Anchor = AnchorStyles.Left,
        Tag = style,
        Margin = new(0, 0, 0, 4),
        ForeColor = style == TextStyle.Muted ? UiTheme.Colors.Muted : UiTheme.Colors.Text,
        Font = style switch { TextStyle.Heading => Heading.Value, TextStyle.Title => Title.Value, _ => Control.DefaultFont }
    };

    internal static void Wrap(Label label, Control container, int gutter = 0)
    {
        void Update()
        {
            var width = container.ClientSize.Width - container.Padding.Horizontal - Dip(container, gutter);
            if (width > 0 && label.MaximumSize.Width != width)
                label.MaximumSize = new(width, 0);
        }
        container.ClientSizeChanged += (_, _) => Update();
        label.HandleCreated += (_, _) => Update();
    }

    internal static FlowLayoutPanel Row(bool wrap = false) => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        WrapContents = wrap,
        Margin = Padding.Empty,
        Height = 1
    };

    internal static TableLayoutPanel Stack(int padding = 0) => new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        ColumnStyles = { new(SizeType.Percent, 100) },
        Padding = new(padding),
        Margin = Padding.Empty
    };

    internal static Surface Card(int padding = 12) => new()
    {
        Dock = DockStyle.Top,
        ColumnCount = 1,
        ColumnStyles = { new(SizeType.Percent, 100) },
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new(padding),
        BackColor = UiTheme.Colors.Surface,
        Margin = new(0, 0, 0, 8)
    };

    internal static Surface Field(Control control, int padding = 1)
    {
        var frame = Card(padding);
        frame.Dock = DockStyle.Fill;
        frame.Margin = new(0, 0, 0, 4);
        frame.Add(control);
        return frame;
    }

    internal static Panel Scroll(Control content) => new()
    {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        Margin = Padding.Empty,
        Controls = { content }
    };

    internal static void Add(this TableLayoutPanel stack, Control control, SizeType type = SizeType.AutoSize, float size = 0)
    {
        var row = stack.RowCount++;
        var style = new RowStyle(type, size);
        stack.RowStyles.Add(style);
        stack.Controls.Add(control, 0, row);
        if (type != SizeType.AutoSize || control is not FlowLayoutPanel flow || stack.ColumnCount != 1)
            return;

        // Measure wrapped rows at their real width. The table can otherwise retain heights from early, narrow layouts.
        style.SizeType = SizeType.Absolute;
        flow.AutoSize = false;
        void FitRow()
        {
            var width = stack.ClientSize.Width - stack.Padding.Horizontal - flow.Margin.Horizontal;
            if (width <= 0)
                return;
            var height = flow.Visible ? flow.GetPreferredSize(new Size(width, 0)).Height + flow.Margin.Vertical : 0;
            if (style.Height != height)
                style.Height = height;
        }
        flow.Layout += (_, _) => FitRow();
        flow.VisibleChanged += (_, _) => FitRow();
        stack.ClientSizeChanged += (_, _) => FitRow();
        FitRow();
    }

    internal static void PrepareDialog(Form dialog)
    {
        dialog.AutoScaleDimensions = new(96, 96);
        dialog.ShowInTaskbar = false;
        dialog.Load += (_, _) =>
        {
            if (dialog.AutoSize)
                return;
            var area = Screen.FromControl(dialog).WorkingArea;
            dialog.Size = new(Math.Min(dialog.Width, area.Width), Math.Min(dialog.Height, area.Height));
        };
        UiTheme.Apply(dialog);
        dialog.SystemColorsChanged += (_, _) => UiTheme.Apply(dialog);
    }

    internal static ComboBox Combo(string accessibleName)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            DrawMode = DrawMode.OwnerDrawFixed,
            AccessibleName = accessibleName,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new(0, 0, 8, 4)
        };
        void UpdateHeight() => combo.ItemHeight = combo.Font.Height + Dip(combo, 4);
        combo.HandleCreated += (_, _) => UpdateHeight();
        combo.DpiChangedAfterParent += (_, _) => UpdateHeight();
        combo.FontChanged += (_, _) => UpdateHeight();
        combo.DrawItem += (_, e) => UiTheme.DrawChoice(e, e.Index >= 0 ? combo.GetItemText(combo.Items[e.Index]) ?? "" : "");
        return combo;
    }

    internal static void Choices<T>(ComboBox combo, IEnumerable<T> items, Func<T, string> display, T? selected)
    {
        try
        {
            combo.BeginUpdate();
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
        finally
        {
            combo.EndUpdate();
        }
    }

    internal static T Value<T>(ComboBox combo, T fallback) =>
        combo.SelectedItem is Choice<T> choice ? choice.Value : fallback;

    internal static int Dip(Control control, int value) => (int)Math.Round(value * (control.DeviceDpi / 96d));

    internal static bool HasTextSelection(Control control)
    {
        if (!control.ContainsFocus)
            return false;
        return control switch
        {
            TextBoxBase { SelectionLength: > 0 } => true,
            ComboBox { DropDownStyle: not ComboBoxStyle.DropDownList, SelectionLength: > 0 } => true,
            _ => control.Controls.Cast<Control>().Any(HasTextSelection)
        };
    }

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

    internal static bool Copy(IWin32Window owner, string? text, Labels labels)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException ex)
        {
            Error(owner, labels.T("Буфер обмена недоступен.", "Clipboard unavailable.") + "\n" + ex.Message);
            return false;
        }
    }

    internal static void Error(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "DriverScout", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    internal static void DisposeChildren(Control container)
    {
        foreach (Control child in container.Controls.Cast<Control>().ToArray())
            child.Dispose();
    }

    internal sealed class Surface : TableLayoutPanel
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, UiTheme.Colors.Border, ButtonBorderStyle.Solid);
        }
    }

    private sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }
}
