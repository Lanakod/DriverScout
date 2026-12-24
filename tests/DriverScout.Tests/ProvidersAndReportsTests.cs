using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class ProvidersAndReportsTests
{
    private static readonly ComputerInfo Computer = new("Windows 11", "X64", "OEM", "<Model>");
    private static readonly Device Device = new("=CMD,\"<b>", "Description", "OEM", "Net", "PRIVATE-SERIAL",
        [@"PCI\VEN_1234&DEV_5678"], ["C&<>"], new(0, DeviceStatus.HasProblem, 28));

    [Theory]
    [InlineData("google", "https://www.google.com/search?q=")]
    [InlineData("yandex", "https://yandex.ru/search/?text=")]
    [InlineData("duckduckgo", "https://duckduckgo.com/?q=")]
    [InlineData("bing", "https://www.bing.com/search?q=")]
    [InlineData("driver-ru", "https://driver.ru/Search/")]
    [InlineData("catalog", "https://www.catalog.update.microsoft.com/Search.aspx?q=")]
    public void BuiltInProvidersEncodeExactlyOnce(string key, string prefix)
    {
        var provider = Assert.Single(SearchProvider.BuiltIn, p => p.Key == key);
        Assert.Equal(prefix + "PCI%5CVEN_10EC%26DEV_8922%26SUBSYS_892210EC%26REV_01",
            provider.Build(@"PCI\VEN_10EC&DEV_8922&SUBSYS_892210EC&REV_01")?.AbsoluteUri);
        Assert.Equal(prefix + "%D0%AF%20%2F%3F%23%25", provider.Build("Я /?#%")?.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://example.test/?q={id}")]
    [InlineData("file:///C:/test/{id}")]
    [InlineData("https://{id}.example.test/")]
    [InlineData("https://u@example.test/?q={id}")]
    [InlineData("https://example.test/#q={id}")]
    [InlineData("https://example.test/?q={id}&again={id}")]
    [InlineData("https://example.test/?q=missing")]
    [InlineData("https://example.test\\/?q={id}")]
    [InlineData("https://example.test/?q={id}\r\n")]
    [InlineData("https:///example.test/?q={id}")]
    public void RejectsUnsafeTemplates(string template)
    {
        Assert.Null(new SearchProvider("test", "Test", template, ProviderCategory.ThirdParty).Build("test"));
    }

    [Fact]
    public void HtmlEscapesTextAndUrlsAndDoesNotIncludePrivateId()
    {
        var html = Render(ReportFormat.Html, false,
            [new("example", "<Provider>", "https://example.test/?q={id}&lang=en", ProviderCategory.ThirdParty)]);
        Assert.Contains("&lt;Model&gt;", html);
        Assert.Contains("&lt;Provider&gt;", html);
        Assert.Contains("%26DEV_5678%20Windows%2011%20x64&amp;lang=en", html);
        Assert.Contains("C&amp;&lt;&gt;", html);
        Assert.DoesNotContain("PRIVATE-SERIAL", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("PRIVATE-SERIAL", Render(ReportFormat.Html, true));
    }

    [Fact]
    public void CsvEscapesQuotesAndMitigatesSpreadsheetFormulas()
    {
        var csv = Render(ReportFormat.Csv);
        Assert.Contains("\"'=CMD,\"\"<b>\"", csv);
        Assert.DoesNotContain("InstanceId", csv);
        Assert.Contains("\"PRIVATE-SERIAL\"", Render(ReportFormat.Csv, true));
    }

    [Fact]
    public void JsonIncludesOnlyProblemDevicesAndExplicitlyOptedInIdentifiers()
    {
        using var report = JsonDocument.Parse(Render(ReportFormat.Json));
        var row = Assert.Single(report.RootElement.GetProperty("devices").EnumerateArray());
        Assert.Equal(28, row.GetProperty("problemCode").GetInt32());
        Assert.Equal(Device.Name, row.GetProperty("name").GetString());
        Assert.False(row.TryGetProperty("instanceId", out _));
        using var optedIn = JsonDocument.Parse(Render(ReportFormat.Json, true));
        Assert.Equal("PRIVATE-SERIAL", optedIn.RootElement.GetProperty("devices")[0].GetProperty("instanceId").GetString());
    }

    [Fact]
    public void TextReportContainsCompatibleIdsAndHonorsPrivacy()
    {
        Assert.Contains("C&<>", Render(ReportFormat.Text));
        Assert.DoesNotContain("PRIVATE-SERIAL", Render(ReportFormat.Text));
        Assert.Contains("PRIVATE-SERIAL", Render(ReportFormat.Text, true));
    }

    [Fact]
    public void SettingsRoundTripAndInvalidFileFallback()
    {
        var folder = Directory.CreateTempSubdirectory("driverscout-test-");
        try
        {
            var path = Path.Combine(folder.FullName, "driverscout.json");
            Assert.Equal("ru", Settings.Load(path, out var missing).Language);
            Assert.Null(missing);
            new Settings
            {
                Language = "en",
                DisabledProviders = ["catalog"],
                ProviderOrder = new() { ["bing"] = 0 },
                CustomProviders = [new("custom", "Custom", "https://example.test/{id}", ProviderCategory.Official)]
            }.Save(path);
            var settings = Settings.Load(path, out var error);
            Assert.Null(error);
            Assert.Equal("en", settings.Language);
            Assert.Equal(ProviderCategory.ThirdParty, settings.Providers().Single(p => p.Key == "custom").Category);
            Assert.False(settings.Providers().Single(p => p.Key == "catalog").Enabled);
            Assert.Equal(0, settings.Providers().Single(p => p.Key == "bing").Order);
            File.WriteAllText(path, "{");
            Assert.Equal("ru", Settings.Load(path, out error).Language);
            Assert.NotNull(error);
        }
        finally
        {
            foreach (var file in folder.GetFiles())
                file.Delete();
            folder.Delete();
        }
    }

    private static string Render(ReportFormat format, bool instance = false, SearchProvider[]? providers = null) =>
        Reports.Render(format, Computer, [Device, Device with { Status = new(13, 1024, 28) }],
            providers ?? SearchProvider.BuiltIn, new Labels("en"), instance,
            new(IncludeCustomProviders: providers is not null));
}
