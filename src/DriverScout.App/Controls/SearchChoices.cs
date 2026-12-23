using DriverScout.Core;

namespace DriverScout.App;

internal static class SearchChoices
{
    internal static IReadOnlyList<SearchId> VisibleOptions(string[] hardware, string[] compatible, string? name)
    {
        var options = HardwareIds.Options(hardware, compatible, name);
        var firstFull = options.FirstOrDefault(id => id.Kind == IdKind.Full);
        if (firstFull is null)
            return options;

        var aliases = new List<SearchId>();
        foreach (var kind in new[] { IdKind.WithoutRevision, IdKind.VendorDevice })
        {
            // Windows can return the shortened identifier in its list of original IDs.
            var preferred = HardwareIds.Preferred(options, kind);
            if (preferred is { Kind: IdKind.Full } && preferred != firstFull)
                aliases.Add(preferred with { Kind = kind });
        }
        return aliases.Count == 0 ? options : [.. aliases, .. options];
    }
}
