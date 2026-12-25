using System.Text;
using DriverScout.Core;

namespace DriverScout.Tests;

public sealed class InstallationLogTests
{
    private const string Id = @"USB\VID_1000&PID_2000\SERIAL123";
    private const string Header = ">>>  [Device Install (Hardware initiated) - " + Id + "]";
    private const string Success = """
        >>> [Device Install - USB\VID_1000&PID_2000\SERIAL123]
        >>> Section start 2026/01/01 13:15:30.123
        inf: opened C:\Users\PrivateUser\oem42.inf
        !   dvi: unexpected entry https://private.test/secret?token=TOKEN1
        <<< Section end 2026/01/01 13:16:00.000
        <<< [Exit status: SUCCESS]
        """;

    [Fact]
    public void WarningDoesNotOverrideSectionSuccess()
    {
        var result = Read(Success);
        var attempt = Assert.IsType<InstallAttempt>(result.Summary.Last);
        Assert.Equal(InstallOutcome.Success, attempt.Outcome);
        Assert.Equal(1, attempt.Warnings);
        Assert.Equal(0, attempt.Errors);
        Assert.Equal(new DateTime(2026, 1, 1, 13, 15, 30, 123), attempt.Started);
        Assert.Equal(new DateTime(2026, 1, 1, 13, 16, 0), attempt.Ended);
        Assert.Contains("oem42.inf", attempt.InfFiles);
        Assert.Equal(["!"], Assert.IsType<string[]>(result.Summary.SanitizedExcerpt));
        Assert.Contains("PrivateUser", result.RawExcerpt);
    }

    [Fact]
    public void HandlesOldTimeOrderAndKeepsLastCompletionSeparate()
    {
        var result = Read(Success + "\n" + Header + "\n>>>  2026/01/02 12:00:00.000: Section start\n" +
            "!!! dvi: 0x00000005\n<<< [2026/01/02 12:01:00.000: Section end]\n<<< [Exit Status: FAILURE(0xe000020b)]\n" +
            Header + "\n! pending");
        var completed = Assert.IsType<InstallAttempt>(result.Summary.LastCompleted);
        Assert.Equal(InstallOutcome.Incomplete, result.Summary.Last?.Outcome);
        Assert.Equal(InstallOutcome.Failed, completed.Outcome);
        Assert.Equal(0xe000020bu, completed.ExitCode);
        Assert.Equal(1, completed.Errors);
        Assert.Contains(5u, completed.Codes);
        Assert.Equal(1, completed.Ended?.Minute);
        Assert.Equal(2, completed.Started?.Day);
        Assert.DoesNotContain("PrivateUser", result.RawExcerpt);
    }

    [Theory]
    [InlineData("0x00000000", InstallOutcome.Success)]
    [InlineData("0x00000005", InstallOutcome.Failed)]
    [InlineData(": FAILURE", InstallOutcome.Failed)]
    [InlineData(": SUCCESS(0x00000001)", InstallOutcome.Unknown)]
    [InlineData(": X", InstallOutcome.Unknown)]
    public void ExitStatusIsParsedOnlyFromTheFooter(string value, InstallOutcome outcome) =>
        Assert.Equal(outcome, Read(Header + "\n<<< [Exit status" + (value.StartsWith(':') ? value : $"({value})") + "]").Summary.Last?.Outcome);

    [Fact]
    public void IgnoresNearbyIdsAndReferencesInTheBody()
    {
        const string other = @"USB\VID_1000&PID_2000\SERIAL1234";
        var data = Success.Replace(Id, other) + "\n" + Id + "\n>>> [Other section - " + Id + "]\n!!! failure";
        Assert.Equal(LogReadState.NotFound, Read(data).Summary.State);
        Assert.Equal(LogReadState.MissingInstance, Read(data, "").Summary.State);
        Assert.Equal(LogReadState.Found, Read(Success, Id.ToLowerInvariant()).Summary.State);
    }

    [Fact]
    public void BoundedTailIgnoresPartialHeadingAndVeryLongLines()
    {
        var tail = Read(new string('x', 4000) + "\n" + Success, budget: 600);
        Assert.True(tail.Summary.Limited);
        Assert.Equal(InstallOutcome.Success, tail.Summary.Last?.Outcome);
        Assert.Equal(LogReadState.NotFound, Read(Success, budget: 100).Summary.State);
        var corrupt = Read(Header + "\n" + new string('Y', 90_000) + "\n<<< [Exit status: SUCCESS]");
        Assert.True(corrupt.Summary.Limited);
        Assert.Equal(InstallOutcome.Incomplete, corrupt.Summary.Last?.Outcome);
        var verbose = Read(Header + "\n" + string.Concat(Enumerable.Repeat("!!! 0x22\n", 50000)));
        Assert.True(verbose.Summary.Limited);
        Assert.Equal(InstallationLog.MaxLines, verbose.Summary.SanitizedExcerpt?.Length);
        Assert.True(Encoding.Unicode.GetByteCount(verbose.RawExcerpt) <= InstallationLog.MaxSectionBytes);
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-8")]
    [InlineData("windows-1251")]
    public void DecodesWindowsAndUnicodeLogs(string codePage)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(codePage);
        using var stream = new MemoryStream([.. encoding.GetPreamble(), .. encoding.GetBytes(Success.Replace("unexpected", "Проверка"))]);
        var read = InstallationLog.Parse(stream, Id, LogOrigin.Supplied, default, encoding);
        Assert.Contains("Проверка", read.RawExcerpt);
        Assert.Equal(InstallOutcome.Success, read.Summary.Last?.Outcome);
    }

    [Fact]
    public void CancellationIsObservedBeforeReading()
    {
        using var stream = new MemoryStream();
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => InstallationLog.Parse(stream, Id, LogOrigin.Local, stop.Token));
    }

    [Fact]
    public void HardwareIdAloneCannotEstablishIdentity()
    {
        Assert.Equal(LogReadState.MissingInstance, Read(Success, @"USB\VID_1000&PID_2000").Summary.State);
    }

    [Fact]
    public void FileShrinkAndGrowthAreMarkedPartial()
    {
        using var smaller = new ChangedLog(Encoding.UTF8.GetBytes(Success), 100);
        using var larger = new ChangedLog(Encoding.UTF8.GetBytes(Success), -10);
        Assert.True(InstallationLog.Parse(smaller, Id, LogOrigin.Supplied, default).Summary.Limited);
        Assert.True(InstallationLog.Parse(larger, Id, LogOrigin.Supplied, default).Summary.Limited);
    }

    private sealed class ChangedLog(byte[] bytes, int delta) : MemoryStream(bytes)
    {
        public override long Length => Position == 0 ? base.Length + delta : base.Length;
    }

    private static LogAnalysis Read(string text, string id = Id, int budget = InstallationLog.MaxBytes)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return InstallationLog.Parse(stream, id, LogOrigin.Supplied, default, budget: budget);
    }
}
