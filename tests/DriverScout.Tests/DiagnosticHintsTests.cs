using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class DiagnosticHintsTests
{
    [Theory]
    [InlineData(10, "compatible driver", "подходящего драйвера")]
    [InlineData(22, "Device Manager", "диспетчере устройств")]
    [InlineData(28, "manufacturer", "производителя")]
    [InlineData(43, "Possible causes", "Причина может")]
    [InlineData(52, "signed driver", "подписанный драйвер")]
    public void LocalizesKnownProblemHints(uint code, string english, string russian)
    {
        var device = NewDevice(code);
        Assert.Contains(english, new Labels("en").DiagnosticHint(device));
        Assert.Contains(russian, new Labels("ru").DiagnosticHint(device));
    }

    [Theory]
    [InlineData(@"usb\device_descriptor_failure", false)]
    [InlineData(@"USB\DEVICE_DESCRIPTOR_FAILURE&DETAIL", true)]
    public void DescriptorFailureExplainsTheIdAndSuggestsConnectionChecks(string id, bool compatible)
    {
        var device = NewDevice(43) with
        {
            HardwareIds = compatible ? [] : [id],
            CompatibleIds = compatible ? [id] : []
        };
        var hint = new Labels("en").DiagnosticHint(device);
        Assert.Contains("cannot identify the model", hint);
        Assert.Contains("USB port", hint);
        Assert.Contains("cable and power", hint);
        Assert.Contains("reconnect", hint);
        Assert.Contains("дескриптор", new Labels("ru").DiagnosticHint(device));
    }

    [Fact]
    public void NoHintForUnrecognizedOrUnconfirmedCodes()
    {
        var labels = new Labels("en");
        Assert.Null(labels.DiagnosticHint(NewDevice(37)));
        Assert.Null(labels.DiagnosticHint(NewDevice(43) with
        {
            Status = new(13, DeviceStatus.HasProblem, 43),
            HardwareIds = [@"USB\DEVICE_DESCRIPTOR_FAILURE_EXTRA"]
        }));
    }

    private static Device NewDevice(uint code) =>
        new("Test device", "", "", "", "", [], [], new(0, DeviceStatus.HasProblem, code));
}
