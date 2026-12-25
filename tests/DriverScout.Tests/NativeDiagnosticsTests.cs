using System.Text;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class NativeDiagnosticsTests
{
    [Theory]
    [InlineData(PropertyData.UInt32Type)]
    [InlineData(PropertyData.NtStatusType)]
    public void NumericPropertiesRequireFourBytesAndTheExpectedType(uint type)
    {
        byte[] bytes = [0x22, 0, 0, 0xC0];
        Assert.Equal(PropertyReadState.Success, PropertyData.Validate(type, type, bytes));
        Assert.Equal(0xC0000022u, PropertyData.Number(bytes));
        Assert.Equal(PropertyReadState.InvalidType, PropertyData.Validate(type, PropertyData.StringType, bytes));
        Assert.Equal(PropertyReadState.InvalidData, PropertyData.Validate(type, type, bytes[..2]));
        Assert.Null(PropertyData.Number(bytes[..3]));
        Assert.Null(PropertyData.Number(new byte[8]));
        Assert.Equal(0u, PropertyData.Number(new byte[4]));
    }

    [Fact]
    public void NativeDateIsUtcAndMustFitFileTime()
    {
        var date = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(date, PropertyData.FileTime(BitConverter.GetBytes(date.ToFileTime())));
        Assert.Null(PropertyData.FileTime(new byte[7]));
        Assert.Null(PropertyData.FileTime(BitConverter.GetBytes(-1L)));
        Assert.Null(PropertyData.FileTime(BitConverter.GetBytes(long.MaxValue)));
    }

    [Fact]
    public void StringListsNeedTheDoubleTerminator()
    {
        var bytes = Encoding.Unicode.GetBytes("ID\0");
        Assert.Equal(PropertyReadState.Success, PropertyData.Validate(0x12, 0x12, bytes));
        Assert.Equal(PropertyReadState.InvalidData, PropertyData.Validate(0x2012, 0x2012, bytes));
        Assert.Equal(PropertyReadState.InvalidData, PropertyData.Validate(0x12, 0x12, bytes[..^1]));
        Assert.Equal(PropertyReadState.Success, PropertyData.Validate(0x2012, 0x2012, [.. bytes, 0, 0]));
    }

    [Theory]
    [InlineData(null, "Unavailable")]
    [InlineData(0L, "0x00000000 · STATUS_SUCCESS · No additional context")]
    [InlineData(0xDEADBEEFL, "0xDEADBEEF")]
    public void NativeContextNeverOverridesProblemCode(long? value, string expected)
    {
        var sample = Sample with { Diagnostics = new((uint?)value) };
        Assert.Equal(expected, sample.Diagnostics.StatusText(new("en")));
        Assert.Equal(28u, sample.Status.ProblemCode);
    }

    [Theory]
    [InlineData(null, DriverMatch.Unknown)]
    [InlineData("usb\\vid_1234&pid_5678", DriverMatch.Hardware)]
    [InlineData("usb\\class_01", DriverMatch.Compatible)]
    [InlineData("USB\\CLASS_012", DriverMatch.Other)]
    public void MatchesUseWholeIds(string? match, DriverMatch expected)
    {
        var diagnostics = new WindowsDiagnostics(MatchingDeviceId: match, DriverRank: 0xFF00, BusReportedDeviceDescription: "Bus device");
        var device = Sample with { Diagnostics = diagnostics };
        Assert.Equal(expected, diagnostics.Match(device));
        Assert.Equal("Windows device", device.Name);
        Assert.Equal("Bus device", device.Diagnostics.BusReportedDeviceDescription);
        Assert.Contains("DriverRank · 0x0000FF00", diagnostics.Lines(device, new("en")));
    }

    private static readonly Device Sample = new("Windows device", "", "", "", "", [@"USB\VID_1234&PID_5678"],
        [@"USB\Class_01"], new(0, DeviceStatus.HasProblem, 28));
}
