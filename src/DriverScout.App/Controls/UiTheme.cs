using DriverScout.Core;
using Microsoft.Win32;

namespace DriverScout.App;

internal readonly record struct Palette(Color Canvas, Color Surface, Color Elevated, Color Border, Color Text,
    Color Muted, Color Accent, Color OnAccent, Color Selection, Color Warning, Color Error, Color Success);

internal static class UiTheme
{
    private static readonly Palette Dark = new(
        Hex(0x111318), Hex(0x181C24), Hex(0x222832), Hex(0x303743), Hex(0xF3F4F6), Hex(0xAAB3C2),
        Hex(0x3B82F6), Hex(0x0B1524), Hex(0x253D62), Hex(0xFBBF24), Hex(0xF87171), Hex(0x4ADE80));
    private static readonly Palette Light = new(
        Hex(0xF3F5F9), Color.White, Hex(0xECF1F8), Hex(0xCDD6E2), Hex(0x172334), Hex(0x4F6075),
        Hex(0x235DCB), Color.White, Hex(0xDCE9FF), Hex(0x805600), Hex(0xAF283A), Hex(0x12633D));
    private static bool _dark;
    private static readonly ToolStripRenderer Strips = new StripRenderer();
#if DEBUG
    internal static bool FixtureHighContrast { get; set; }
#endif

    internal static bool HighContrast => SystemInformation.HighContrast
#if DEBUG
        || FixtureHighContrast
#endif
        ;
    private static Color SelectionText => HighContrast ? SystemColors.HighlightText : Colors.Text;

    internal static Palette Colors => HighContrast
        ? new(SystemColors.Control, SystemColors.Window, SystemColors.Control, SystemColors.WindowText,
            SystemColors.WindowText, SystemColors.WindowText, SystemColors.Highlight, SystemColors.HighlightText,
            SystemColors.Highlight, SystemColors.WindowText, SystemColors.WindowText, SystemColors.WindowText)
        : _dark ? Dark : Light;

    internal static void Configure(Theme theme)
    {
        _dark = theme == Theme.Dark || theme == Theme.System && SystemPrefersDark();
#pragma warning disable WFO5001 // Native caption and themed widgets on Windows 11.
        Application.SetColorMode(HighContrast || !_dark ? SystemColorMode.Classic : SystemColorMode.Dark);
#pragma warning restore WFO5001
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            using var preference = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return preference?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    internal static Color Status(DeviceState state) => state switch
    {
        DeviceState.MissingDriver => Colors.Warning,
        DeviceState.Problem => Colors.Error,
        DeviceState.Healthy => Colors.Success,
        DeviceState.Disabled => Colors.Muted,
        _ => Colors.Text
    };

    internal static void Apply(Control control)
    {
        var p = Colors;
        switch (control)
        {
            case Form or SplitContainer or SplitterPanel:
                control.BackColor = p.Canvas;
                control.ForeColor = p.Text;
                break;
            case Ui.Surface:
                control.BackColor = p.Surface;
                control.ForeColor = p.Text;
                break;
            case Label:
                control.ForeColor = control.Tag is Ui.TextStyle.Muted ? p.Muted : p.Text;
                break;
            case Button button:
                Style(button, button.Tag is Ui.ButtonStyle style ? style : Ui.ButtonStyle.Standard);
                break;
            case TextBoxBase or ListBox or ComboBox:
                control.BackColor = p.Surface;
                control.ForeColor = p.Text;
                break;
            case TreeView tree:
                tree.BackColor = p.Surface;
                tree.ForeColor = p.Text;
                tree.LineColor = p.Muted;
                break;
            case DataGridView grid:
                grid.BackgroundColor = p.Surface;
                grid.GridColor = p.Border;
                grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = p.Elevated;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = p.Text;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Elevated;
                grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = p.Text;
                grid.RowsDefaultCellStyle.BackColor = p.Surface;
                grid.AlternatingRowsDefaultCellStyle.BackColor = p.Surface;
                grid.DefaultCellStyle.BackColor = p.Surface;
                grid.DefaultCellStyle.ForeColor = p.Text;
                grid.DefaultCellStyle.SelectionBackColor = p.Selection;
                grid.DefaultCellStyle.SelectionForeColor = SelectionText;
                break;
            case ToolStrip strip:
                strip.Renderer = Strips;
                strip.BackColor = p.Surface;
                strip.ForeColor = p.Text;
                foreach (ToolStripItem item in strip.Items)
                    item.ForeColor = p.Text;
                break;
            case CheckBox:
                control.ForeColor = p.Text;
                break;
        }

        foreach (Control child in control.Controls)
            Apply(child);
    }

    internal static void Style(Button button, Ui.ButtonStyle style)
    {
        var p = Colors;
        button.Tag = style;
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = style == Ui.ButtonStyle.Standard ? p.Border : p.Accent;
        button.FlatAppearance.MouseOverBackColor = style switch
        {
            Ui.ButtonStyle.Primary => p.Accent,
            Ui.ButtonStyle.Selected => p.Selection,
            _ => p.Elevated
        };
        button.FlatAppearance.MouseDownBackColor = style == Ui.ButtonStyle.Primary ? p.Accent : p.Selection;
        button.BackColor = style switch
        {
            Ui.ButtonStyle.Primary => p.Accent,
            Ui.ButtonStyle.Selected => p.Selection,
            _ => p.Surface
        };
        button.ForeColor = style == Ui.ButtonStyle.Primary ||
            style == Ui.ButtonStyle.Selected && HighContrast ? p.OnAccent : p.Text;
    }

    internal static void DrawChoice(DrawItemEventArgs e, string text, int extent = 0)
    {
        var p = Colors;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var disabled = (e.State & DrawItemState.Disabled) != 0;
        var bounds = e.Bounds;
        using var fill = new SolidBrush(selected ? p.Selection : p.Surface);
        e.Graphics.FillRectangle(fill, bounds);

        // ListBox clips its graphics at the viewport when the horizontal scrollbar is used.
        bounds.Width = Math.Max(bounds.Width, extent);
        bounds.Inflate(-3, 0);
        if (bounds.Width > 0)
        {
            TextRenderer.DrawText(e.Graphics, text, e.Font, bounds,
                disabled ? SystemColors.GrayText : selected ? SelectionText : p.Text,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.PreserveGraphicsClipping | (extent == 0 ? TextFormatFlags.EndEllipsis : 0));
        }

        if ((e.State & (DrawItemState.Focus | DrawItemState.NoFocusRect)) == DrawItemState.Focus)
            ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, selected ? SelectionText : p.Text,
                selected ? p.Selection : p.Surface);
    }

    private sealed class StripRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Colors.Surface);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) =>
            ControlPaint.DrawBorder(e.Graphics, e.AffectedBounds, Colors.Border, ButtonBorderStyle.Solid);

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var brush = new SolidBrush(e.Item.Selected ? Colors.Selection : Colors.Surface);
            e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? SystemColors.GrayText :
                e.Item.Selected && e.Item is ToolStripMenuItem ? SelectionText : Colors.Text;
            if (e.TextDirection == ToolStripTextDirection.Horizontal)
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat);
            else
                base.OnRenderItemText(e);
        }
    }

    private static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);
}
