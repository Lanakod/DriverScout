using System.Buffers.Binary;

namespace DriverScout.Core;

public enum DriverMatch { Unknown, Hardware, Compatible, Other }

public sealed record WindowsDiagnostics(uint? ProblemStatus = null, string? MatchingDeviceId = null, uint? DriverRank = null,
    DateTimeOffset? DriverDate = null, string? DriverDescription = null, string? DriverInfSection = null,
    string? BusReportedDeviceDescription = null, string? DeviceService = null, string? StatusMessage = null)
{
    public DriverMatch Match(Device device)
    {
        if (string.IsNullOrWhiteSpace(MatchingDeviceId))
            return DriverMatch.Unknown;
        if (device.HardwareIds.Contains(MatchingDeviceId, StringComparer.OrdinalIgnoreCase))
            return DriverMatch.Hardware;
        if (device.CompatibleIds.Contains(MatchingDeviceId, StringComparer.OrdinalIgnoreCase))
            return DriverMatch.Compatible;
        return device.HardwareIds.Length == 0 && device.CompatibleIds.Length == 0 ? DriverMatch.Unknown : DriverMatch.Other;
    }

    public string MatchText(Device device, Labels labels) => Match(device) switch
    {
        DriverMatch.Hardware => labels.T("Точный Hardware ID", "Exact Hardware ID"),
        DriverMatch.Compatible => labels.T("Compatible ID · допустимо для общего драйвера", "Compatible ID · valid for a generic driver"),
        DriverMatch.Other => labels.T("Другое совпадение", "Other match"),
        _ => labels.T("Совпадение неизвестно", "Unknown match")
    };

    public static string Hex(uint value) => $"0x{value:X8}";

    public string StatusText(Labels labels)
    {
        if (ProblemStatus is not { } code)
            return labels.T("Нет данных", "Unavailable");
        var detail = code switch
        {
            0 => "STATUS_SUCCESS · " + labels.T("Нет дополнительного контекста", "No additional context"),
            0xC0000001 => "STATUS_UNSUCCESSFUL · " + labels.T("Операция завершилась неудачно", "Operation failed"),
            0xC000000D => "STATUS_INVALID_PARAMETER · " + labels.T("Недопустимый параметр", "Invalid parameter"),
            0xC000000E => "STATUS_NO_SUCH_DEVICE · " + labels.T("Устройство не найдено", "No such device"),
            0xC0000022 => "STATUS_ACCESS_DENIED · " + labels.T("Доступ запрещён", "Access denied"),
            0xC000009D => "STATUS_DEVICE_NOT_CONNECTED · " + labels.T("Нет подключения к устройству", "Device not connected"),
            0xC00000B5 => "STATUS_IO_TIMEOUT · " + labels.T("Истекло время операции ввода-вывода", "I/O timeout"),
            _ => StatusMessage
        };
        return string.IsNullOrWhiteSpace(detail) ? Hex(code) : $"{Hex(code)} · {detail}";
    }

    public IEnumerable<string> Lines(Device device, Labels labels)
    {
        if (ProblemStatus.HasValue)
            yield return "ProblemStatus (NTSTATUS) · " + StatusText(labels);
        if (BusReportedDeviceDescription is not null)
            yield return labels.T("Название от шины", "Bus name") + " · " + BusReportedDeviceDescription;
        if (DriverDescription is not null)
            yield return labels.T("Описание драйвера", "Driver description") + " · " + DriverDescription;
        if (MatchingDeviceId is not null)
            yield return $"MatchingDeviceId · {MatchingDeviceId} · {MatchText(device, labels)}";
        if (DriverRank is { } rank)
            yield return "DriverRank · " + Hex(rank);
        if (DriverDate is { } date)
            yield return labels.T("Дата драйвера", "Driver date") + $" · {date:yyyy-MM-dd}";
        if (DriverInfSection is not null)
            yield return "INF section · " + DriverInfSection;
        if (DeviceService is not null)
            yield return labels.T("Служба устройства", "Device service") + " · " + DeviceService;
    }
}

public static class PropertyData
{
    public const uint BooleanType = 0x11, GuidType = 0x0D, UInt32Type = 7, NtStatusType = 0x18, FileTimeType = 0x10,
        StringType = 0x12, StringListType = 0x2012;

    public static PropertyReadState Validate(uint expected, uint actual, ReadOnlySpan<byte> bytes)
    {
        if (actual != expected)
            return PropertyReadState.InvalidType;
        var valid = expected switch
        {
            BooleanType => Boolean(bytes) is not null,
            GuidType => bytes.Length == 16,
            UInt32Type or NtStatusType => bytes.Length == 4,
            FileTimeType => FileTime(bytes) is not null,
            StringType => bytes.Length >= 2 && bytes.Length % 2 == 0 && bytes[^2..].IndexOfAnyExcept((byte)0) < 0,
            StringListType => bytes.Length >= 4 && bytes.Length % 2 == 0 && bytes[^4..].IndexOfAnyExcept((byte)0) < 0,
            _ => false
        };
        return valid ? PropertyReadState.Success : PropertyReadState.InvalidData;
    }

    public static bool? Boolean(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0] => false,
        [0xFF] => true,
        _ => null
    };

    public static Guid? ReadGuid(ReadOnlySpan<byte> bytes) => bytes.Length == 16 ? new Guid(bytes) : null;

    public static uint? Number(ReadOnlySpan<byte> bytes) =>
        bytes.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : null;

    public static DateTimeOffset? FileTime(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 8)
            return null;
        var time = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        return time is >= 0 and <= 2650467743999999999L ? new DateTimeOffset(DateTime.FromFileTimeUtc(time)) : null;
    }
}
