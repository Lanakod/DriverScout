using System.Drawing.Drawing2D;
using DriverScout.Core;

namespace DriverScout.App;

internal enum Glyph { Chip, Network, Ethernet, Usb, Display, Audio, Shield, Search, External, Clipboard, Refresh, Export, Settings, Info }

internal static class Glyphs
{
    internal static Glyph Device(Device device)
    {
        if (device.Class.Equals("Net", StringComparison.OrdinalIgnoreCase))
        {
            var name = device.Name;
            if (new[] { "Wi-Fi", "WiFi", "WLAN", "Wireless LAN", "802.11" }
                .Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                return Glyph.Network;
            if (name.Contains("Ethernet", StringComparison.OrdinalIgnoreCase) ||
                device.CompatibleIds.Any(id => id.StartsWith(@"PCI\CC_0200", StringComparison.OrdinalIgnoreCase)))
                return Glyph.Ethernet;
        }

        return device.Class.ToUpperInvariant() switch
        {
            "USB" or "USBDEVICE" or "HIDCLASS" => Glyph.Usb,
            "DISPLAY" or "MONITOR" => Glyph.Display,
            "MEDIA" or "AUDIOENDPOINT" => Glyph.Audio,
            _ => Glyph.Chip
        };
    }

    internal static Bitmap Image(Glyph glyph, Color color, int size = 16)
    {
        var result = new Bitmap(size, size);
        using var graphics = Graphics.FromImage(result);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.ScaleTransform(size / 16f, size / 16f);
        using var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        void Line(params Point[] points) => graphics.DrawLines(pen, points);
        switch (glyph)
        {
            case Glyph.Network:
                graphics.DrawArc(pen, 1, 2, 14, 11, 222, 96);
                graphics.DrawArc(pen, 4, 6, 8, 6, 220, 100);
                graphics.DrawEllipse(pen, 7, 11, 2, 2);
                break;
            case Glyph.Ethernet:
                graphics.DrawRectangle(pen, 2, 4, 12, 8);
                Line(new(5, 4), new(5, 7), new(11, 7), new(11, 4));
                Line(new(6, 12), new(6, 14), new(10, 14), new(10, 12));
                break;
            case Glyph.Usb:
                Line(new(8, 14), new(8, 2), new(6, 4));
                Line(new(8, 2), new(10, 4));
                Line(new(8, 10), new(4, 8), new(4, 5));
                Line(new(8, 12), new(12, 9), new(12, 6));
                break;
            case Glyph.Display:
                graphics.DrawRectangle(pen, 2, 3, 12, 8);
                Line(new(8, 11), new(8, 14));
                Line(new(5, 14), new(11, 14));
                break;
            case Glyph.Audio:
                graphics.DrawPolygon(pen, [new Point(2, 6), new(5, 6), new(8, 3), new(8, 13), new(5, 10), new(2, 10)]);
                graphics.DrawArc(pen, 6, 4, 8, 8, -56, 112);
                break;
            case Glyph.Shield:
                Line(new(8, 2), new(13, 4), new(13, 9), new(11, 12), new(8, 14), new(5, 12), new(3, 9), new(3, 4), new(8, 2));
                Line(new(5, 8), new(7, 10), new(11, 6));
                break;
            case Glyph.Search:
                graphics.DrawEllipse(pen, 2, 2, 9, 9);
                Line(new(10, 10), new(14, 14));
                break;
            case Glyph.External:
                Line(new(7, 3), new(3, 3), new(3, 13), new(13, 13), new(13, 9));
                Line(new(9, 3), new(13, 3), new(13, 7));
                Line(new(13, 3), new(7, 9));
                break;
            case Glyph.Clipboard:
                graphics.DrawRectangle(pen, 4, 4, 8, 10);
                graphics.DrawRectangle(pen, 6, 2, 4, 3);
                break;
            case Glyph.Refresh:
                graphics.DrawArc(pen, 2, 2, 12, 12, 24, 296);
                Line(new(14, 3), new(14, 7), new(10, 7));
                break;
            case Glyph.Export:
                Line(new(3, 9), new(3, 13), new(13, 13), new(13, 9));
                Line(new(8, 2), new(8, 10));
                Line(new(5, 7), new(8, 10), new(11, 7));
                break;
            case Glyph.Settings:
                graphics.DrawEllipse(pen, 3, 3, 10, 10);
                graphics.DrawEllipse(pen, 6, 6, 4, 4);
                break;
            case Glyph.Info:
                graphics.DrawEllipse(pen, 2, 2, 12, 12);
                Line(new(8, 7), new(8, 11));
                graphics.DrawEllipse(pen, 7.7f, 4.7f, .6f, .6f);
                break;
            default:
                graphics.DrawRectangle(pen, 4, 4, 8, 8);
                Line(new(2, 6), new(4, 6));
                Line(new(2, 10), new(4, 10));
                Line(new(12, 6), new(14, 6));
                Line(new(12, 10), new(14, 10));
                Line(new(6, 2), new(6, 4));
                Line(new(10, 12), new(10, 14));
                break;
        }

        return result;
    }
}
