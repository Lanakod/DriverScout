using System.Text;
using System.Text.Json;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class HardwareAndStatusTests
{
    [Fact]
    public void PciKeepsOriginalOrderAndAddsDerivationsOnce()
    {
        string[] ids = [@"PCI\VEN_10EC&DEV_8922&SUBSYS_892210EC&REV_01", @"PCI\VEN_10EC&DEV_8922"];
        var options = HardwareIds.Options(ids, [@"PCI\CC_0200", ids[1].ToLowerInvariant()]);
        Assert.Equal(ids, options.Take(2).Select(id => id.Value));
        Assert.Equal(new SearchId(@"PCI\VEN_10EC&DEV_8922&SUBSYS_892210EC", IdKind.WithoutRevision), options[2]);
        Assert.Equal(new SearchId(@"PCI\CC_0200", IdKind.Compatible), options[3]);
        Assert.Equal(4, options.Count);
        Assert.Equal(ids[1], HardwareIds.Preferred(options, IdKind.VendorDevice)?.Value);
        Assert.EndsWith("&REV_01", ids[0]);
    }

    [Fact]
    public void UsbKeepsInterfaceInPreciseVariant()
    {
        const string id = @"USB\VID_1234&PID_5678&REV_0100&MI_02";
        Assert.Equal(
            [new(id, IdKind.Full), new(@"USB\VID_1234&PID_5678&MI_02", IdKind.WithoutRevision),
                new(@"USB\VID_1234&PID_5678", IdKind.VendorDevice)],
            HardwareIds.Options([id]));
    }

    [Theory]
    [InlineData(@"ACPI\DEV_2000&REV_01")]
    [InlineData(@"HDAUDIO\FUNC_01&VEN_1234&DEV_5678&REV_01")]
    [InlineData(@"HID\VID_1234&PID_5678&REV_0100")]
    [InlineData(@"I2C\TEST_DEVICE")]
    [InlineData(@"BTHENUM\DEV_1234&REV_01")]
    public void OtherBusesAreUnchanged(string input)
    {
        Assert.Equal(new SearchId(input, IdKind.Full), Assert.Single(HardwareIds.Options([input])));
    }

    [Fact]
    public void MissingIdentifiersAllowNameAndCompatibleLookup()
    {
        Assert.Equal([new SearchId(@"ACPI\PNP0001", IdKind.Compatible), new("Устройство", IdKind.Name)],
            HardwareIds.Options([], [@"ACPI\PNP0001"], "Устройство"));
        Assert.Empty(HardwareIds.Options([], [], ""));
    }

    [Fact]
    public void MultiStringHonorsUtf16OrderAndDoubleTerminator()
    {
        Assert.Equal(["Первый", "𝄞", "Last"],
            DeviceStrings.ReadMultiString(Encoding.Unicode.GetBytes("Первый\0𝄞\0Last\0\0ignored")));
        Assert.Equal("Тест", DeviceStrings.ReadString(Encoding.Unicode.GetBytes("Тест\0tail")));
        Assert.Equal(["A"], DeviceStrings.ReadMultiString([0x41, 0x00, 0xff]));
    }

    [Fact]
    public void MissingNativePropertiesDecodeAsEmpty()
    {
        Assert.Empty(DeviceStrings.ReadString([]));
        Assert.Empty(DeviceStrings.ReadMultiString([0, 0, 0, 0]));
    }

    [Theory]
    [InlineData(0, 1024, 28, DeviceState.MissingDriver, true)]
    [InlineData(0, 1024, 22, DeviceState.Disabled, false)]
    [InlineData(0, 1024, 43, DeviceState.Problem, true)]
    [InlineData(0, 1024, 999, DeviceState.Problem, true)]
    [InlineData(0, 0, 28, DeviceState.Healthy, false)]
    [InlineData(13, 1024, 28, DeviceState.Unknown, false)]
    public void ClassifiesConfigurationManagerResult(int result, int flags, int code, DeviceState state, bool actionable)
    {
        var status = new DeviceStatus((uint)result, (uint)flags, (uint)code);
        Assert.Equal(state, status.State);
        Assert.Equal(actionable, status.Matches(DeviceFilter.Actionable));
        Assert.Equal(result == 0 && flags == 1024, status.Matches(DeviceFilter.AllProblems));
        Assert.True(status.Matches(DeviceFilter.All));
    }

    [Fact]
    public void FixtureCoversDistinctProblemsAndUnavailableStatus()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "devices.json"));
        var devices = JsonSerializer.Deserialize<Device[]>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(2, devices.Count(d => d.Status.Matches(DeviceFilter.Actionable)));
        Assert.Single(devices, d => d.Status.Matches(DeviceFilter.MissingDriver));
        Assert.Single(devices, d => d.Status.Matches(DeviceFilter.Disabled));
        Assert.Equal(3, devices.Count(d => d.Status.Matches(DeviceFilter.AllProblems)));
        Assert.Equal(DeviceState.Unknown, devices[^1].Status.State);
    }
}
