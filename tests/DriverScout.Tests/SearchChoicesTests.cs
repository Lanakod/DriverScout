using DriverScout.App;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class SearchChoicesTests
{
    [Fact]
    public void ShortenedChoicesRemainAvailableWhenWindowsAlsoReturnsThem()
    {
        string[] ids = [@"PCI\VEN_1234&DEV_5678&SUBSYS_00011234&REV_01",
            @"PCI\VEN_1234&DEV_5678&SUBSYS_00011234", @"PCI\VEN_1234&DEV_5678"];
        var options = SearchChoices.VisibleOptions(ids, [@"PCI\CC_0200"], null);

        Assert.Equal(ids, options.Where(id => id.Kind == IdKind.Full).Select(id => id.Value));
        Assert.Contains(new SearchId(ids[1], IdKind.WithoutRevision), options);
        Assert.Contains(new SearchId(ids[2], IdKind.VendorDevice), options);
        Assert.Contains(new SearchId(@"PCI\CC_0200", IdKind.Compatible), options);
    }

    [Fact]
    public void AnIdSharedByBothSourcesRemainsAvailableInEachCategory()
    {
        const string id = @"USB\Class_03";
        var options = SearchChoices.VisibleOptions([id], [id, id.ToLowerInvariant()], null);
        Assert.Equal(new SearchId(id, IdKind.Full), Assert.Single(options, option => option.Kind == IdKind.Full));
        Assert.Equal(new SearchId(id, IdKind.Compatible), Assert.Single(options, option => option.Kind == IdKind.Compatible));
    }

    [Fact]
    public void UnavailableVariantsAreNotInvented()
    {
        Assert.Equal([new SearchId(@"ACPI\TEST0001", IdKind.Full)],
            SearchChoices.VisibleOptions([@"ACPI\TEST0001"], [], null));
        Assert.Equal([new SearchId("Fallback device", IdKind.Name)],
            SearchChoices.VisibleOptions([], [], "Fallback device"));
        Assert.Empty(SearchChoices.VisibleOptions([], [], null));
    }
}
