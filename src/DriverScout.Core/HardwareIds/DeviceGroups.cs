namespace DriverScout.Core;

public sealed record DeviceGroup(string Identifier, IReadOnlyList<Device> Devices);

public static class DeviceGroups
{
    internal static string? HardwareKey(Device device)
    {
        var ids = device.HardwareIds.Select(id => HardwareIds.RevisionIndependent(id.Trim()).ToUpperInvariant())
            .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0 || ids.All(id => id is @"USB\DEVICE_DESCRIPTOR_FAILURE" or @"USB\UNKNOWN"))
            return null;
        return string.Join('\0', new[] { device.Class.Trim().ToUpperInvariant() }.Concat(ids));
    }

    public static IEnumerable<DeviceGroup> Create(IEnumerable<Device> devices) =>
        devices.Select((device, index) => (Device: device, Key: HardwareKey(device), Index: index))
            .GroupBy(entry => (entry.Key, entry.Device.Status.State, entry.Device.Status.ProblemCode,
                Ungrouped: entry.Key is null ? entry.Index : -1))
            .Select(group => new DeviceGroup(group.First().Device.HardwareIds.FirstOrDefault() ?? "",
                group.Select(entry => entry.Device).ToArray()));

    public static IEnumerable<string> OriginalIds(IEnumerable<Device> devices) =>
        devices.SelectMany(device => device.HardwareIds).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<Uri> SearchLinks(IEnumerable<Device> devices, SearchProvider provider, SearchTarget target) =>
        OriginalIds(devices).Select(id => provider.BuildSearch(new(id, IdKind.Full), target)).OfType<Uri>()
            .DistinctBy(uri => uri.AbsoluteUri, StringComparer.Ordinal);
}
