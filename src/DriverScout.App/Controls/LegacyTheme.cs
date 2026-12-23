using DriverScout.Core;
using Microsoft.Win32;

namespace DriverScout.App;

internal static class LegacyTheme
{
    private static readonly Color Canvas = Color.FromArgb(31, 35, 44);
    private static readonly Color Field = Color.FromArgb(44, 49, 60);
    private static readonly Color Border = Color.FromArgb(93, 109, 133);
    private static readonly Color Text = Color.FromArgb(241, 245, 251);
    private static bool _enabled;

    internal static void Configure(Theme theme)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || SystemInformation.HighContrast || theme == Theme.Light)
            return;

        if (theme == Theme.Dark)
        {
            _enabled = true;
            return;
        }

        try
        {
            using var personalization = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            _enabled = personalization?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Use the ordinary Windows colors if the user preference is unavailable.
        }
    }

    internal static void Apply(Control control)
    {
        if (!_enabled)
            return;

        control.ForeColor = Text;
        control.BackColor = control is TextBoxBase or ComboBox or ListView or Button ? Field : Canvas;
        if (control is Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Border;
        }

        if (control is DataGridView grid)
        {
            grid.BackgroundColor = Canvas;
            grid.GridColor = Border;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Field;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
            grid.DefaultCellStyle.BackColor = Field;
            grid.DefaultCellStyle.ForeColor = Text;
        }

        foreach (Control child in control.Controls)
            Apply(child);
    }
}
