using System.ComponentModel;
using System.Text.Json;
using DriverScout.Cli;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class CliTests
{
    private static readonly ComputerInfo Host = new("Windows 11", "X64", "", "");
    private static readonly Device Missing = new("Контроллер", "", "", "Net", "SECRET-INSTANCE",
        [@"PCI\VEN_10EC&DEV_8922"], [], new(0, DeviceStatus.HasProblem, 28));

    [Theory]
    [InlineData("--unknown")]
    [InlineData("search")]
    [InlineData("search --id")]
    [InlineData("search --id X --format html")]
    [InlineData("search --id X --os vista")]
    [InlineData("search --id X --arch nope")]
    [InlineData("search --id X --provider unrecognized")]
    [InlineData("scan --all --problems")]
    [InlineData("scan --format json --format json")]
    public async Task InvalidArgumentsWriteOnlyToStderr(string input)
    {
        var result = await Run(input.Split(' '));
        Assert.Equal(2, result.Code);
        Assert.Empty(result.Output);
        Assert.NotEmpty(result.Error);
    }

    [Fact]
    public async Task SearchReturnsMachineReadableRawCatalogQuery()
    {
        var id = Assert.Single(Missing.HardwareIds);
        var result = await Run(["search", "--format", "json", "--id", id, "--os", "win7", "--arch", "x86", "--provider", "catalog"]);
        Assert.Equal(0, result.Code);
        Assert.Empty(result.Error);
        using var json = JsonDocument.Parse(result.Output);
        var link = Assert.Single(json.RootElement.EnumerateArray());
        var url = SearchProvider.BuiltIn.Single(provider => provider.Key == "catalog").Build(id)?.AbsoluteUri;
        Assert.Equal(url, link.GetProperty("url").GetString());
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 6)]
    public async Task ScanWritesReportAndOnlyFailsOnMissingWhenRequested(bool fail, int exit)
    {
        var args = new List<string> { "scan", "--all", "--format", "json" };
        if (fail)
            args.Add("--fail-on-missing");
        var result = await Run(args.ToArray(), _ => [Missing]);
        Assert.Equal(exit, result.Code);
        Assert.Empty(result.Error);
        Assert.DoesNotContain("SECRET-INSTANCE", result.Output);
        using var json = JsonDocument.Parse(result.Output);
        Assert.True(json.RootElement.GetProperty("isComplete").GetBoolean());
        Assert.Equal("Контроллер", json.RootElement.GetProperty("devices")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task ScanOffersExplicitOptInAndCustomTarget()
    {
        var result = await Run(["scan", "--all", "--format", "json", "--os", "win7", "--arch", "x86", "--include-instance-ids"],
            _ => [Missing]);
        Assert.Equal(0, result.Code);
        using var json = JsonDocument.Parse(result.Output);
        Assert.Equal("Windows 7 x86", json.RootElement.GetProperty("target").GetProperty("display").GetString());
        Assert.Contains("SECRET-INSTANCE", result.Output);
    }

    [Fact]
    public async Task ReportsDocumentedReadWriteScanAndCancelFailures()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "absent.json");
        var reading = await Run(["inspect", "--input", missing]);
        var writing = await Run(["scan", "--output", missing], _ => []);
        var scanning = await Run(["scan"], _ => throw new Win32Exception(5));
        var cancel = await Run(["--help"], cancellation: cancelled.Token);
        Assert.Equal(new[] { 3, 4, 5, 130 }, new[] { reading.Code, writing.Code, scanning.Code, cancel.Code });
        foreach (var result in new[] { reading, writing, scanning, cancel })
        {
            Assert.NotEmpty(result.Error);
            Assert.Empty(result.Output);
        }
    }

    [Fact]
    public async Task InspectAndCompareReadHistoricalFilesWithoutScanning()
    {
        var before = Path.Combine(AppContext.BaseDirectory, "fixtures", "report-v1.json");
        var after = Path.Combine(AppContext.BaseDirectory, "fixtures", "report-v2.json");
        var inspect = await Run(["inspect", "--input", before]);
        var compare = await Run(["compare", "--before", before, "--after", after]);
        Assert.Equal(0, inspect.Code);
        Assert.Equal(0, compare.Code);
        Assert.Empty(inspect.Error);
        Assert.Empty(compare.Error);
        using var json = JsonDocument.Parse(inspect.Output);
        using var changes = JsonDocument.Parse(compare.Output);
        Assert.Equal(1, json.RootElement.GetProperty("deviceCount").GetInt32());
        Assert.Equal(0, changes.RootElement.GetProperty("fixed").GetInt32());
    }

    private static async Task<(int Code, string Output, string Error)> Run(string[] args,
        Func<CancellationToken, Device[]>? scan = null, CancellationToken cancellation = default)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var commands = new Commands(output, error, scan ?? (_ => throw new InvalidOperationException("Unexpected local scan.")),
            () => Host, "0.1.4");
        var code = await commands.RunAsync(args, cancellation);
        return (code, output.ToString(), error.ToString());
    }
}
