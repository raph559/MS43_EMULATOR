using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using Xunit.Abstractions;

namespace Ms43Sim.Tests.Boot;

/// <summary>
/// What the car file's boot does when a calibration write (0x70000-0x7FFFF, one 64 KiB erase sector of the
/// AM29F400, its tag `2442 9048` at 0x7FFF0) is cut by a power loss: during the erase, part way through a write
/// from the start of the sector to its end, while the tag itself is written, and the dangerous order (the tag
/// written before the data). The question: does the ECU stay in its boot block, where it keeps answering on the
/// K-line and can be flashed again, or does it start the program on a broken calibration.
/// </summary>
public class CalibrationFlashCutTests(ITestOutputHelper output)
{
    const int Start = 0x70000, End = 0x80000, Tag = 0x7FFF0;

    static byte[] Car => FlashImageBuilder.AsFlashedFull(FirmwareImage.FromBytes(TestBins.CarBytes)).Image.ToArray();

    /// <summary>A sequential write cut at <paramref name="cut"/>: the bytes below it written, the rest still erased.</summary>
    static FlashedImage CutAt(int cut)
    {
        var b = Car;
        Array.Fill(b, (byte)0xFF, cut, End - cut);
        return FlashImageBuilder.Raw(FirmwareImage.FromBytes(b));
    }

    BootResult Boot(string name, FlashedImage image)
    {
        var r = BootRun.Run(image, new(MaxCycles: 20_000_000));
        var p = r.Passes[0];
        output.WriteLine($"{name}: {r.Outcome}, RAM-test word {p.RamTestWord:X4}, handover {(p.HandoverCycle is null ? "none" : "yes")}, "
            + $"SRVWDT {r.SrvwdtCount}, watchdog resets {r.WatchdogResets}, traps {r.CountOf<TrapEvent>()}");
        return r;
    }

    public static TheoryData<string, int> Cuts => new()
    {
        { "erased (cut at the erase, before any write)", Start },
        { "cut at 25 %", Start + 0x4000 },
        { "cut at 50 %", Start + 0x8000 },
        { "cut at 99 %", Start + 0xFE00 },
        { "cut just before the tag", Tag },
        { "cut inside the tag (first word written)", Tag + 2 },
    };

    [Theory, MemberData(nameof(Cuts))]
    public void ACutWrite_StaysInTheBootBlock(string name, int cut)
    {
        var r = Boot(name, CutAt(cut));
        Assert.Equal(BootOutcome.StayedInBoot, r.Outcome);
        Assert.Null(r.Passes[0].HandoverCycle);
        Assert.Equal(0, r.WatchdogResets);
        Assert.True(r.SrvwdtCount >= 70, $"{r.SrvwdtCount} SRVWDT");        // alive in the boot loop, not hung
        // Bit 15 of the RAM-test word is the program tag's: the calibration tag leaves it clear (4000h here).
        Assert.Equal((ushort)0x4000, r.Passes[0].RamTestWord);
    }

    [Fact]
    public void ACutWrite_StillInTheBootBlockAfterThreeSeconds()
    {
        var s = StartupRun.Run(CutAt(Start + 0x8000), new StartupRunOptions(Seconds: 3));
        output.WriteLine($"cut at 50 %, 3 s: {s.Outcome}");
        Assert.Equal(StartupOutcome.StayedInBoot, s.Outcome);
    }

    [Theory]
    [InlineData("tag zeroed (an erase cut that left bits programmed)", 0x00)]
    [InlineData("tag 55h (an erase cut, half the bits)", 0x55)]
    public void AnEraseCutThatLeavesTheTagGarbage_StaysInTheBootBlock(string name, byte fill)
    {
        var b = Car;
        Array.Fill(b, fill, Start, End - Start);
        var r = Boot(name, FlashImageBuilder.Raw(FirmwareImage.FromBytes(b)));
        Assert.Equal(BootOutcome.StayedInBoot, r.Outcome);
        Assert.Null(r.Passes[0].HandoverCycle);
    }

    [Fact]
    public void TheWholeWriteDone_HandsOver()
    {
        var r = Boot("complete write", CutAt(End));
        Assert.NotNull(r.Passes[0].HandoverCycle);
    }

    [Fact]
    public void TheTagWrittenFirst_ThenCut_HandsOverOnABrokenCalibration()
    {
        // The wrong order: the tag is in place but half the calibration is still erased. The boot cannot tell.
        var b = Car;
        Array.Fill(b, (byte)0xFF, Start + 0x8000, Tag - (Start + 0x8000));
        var image = FlashImageBuilder.Raw(FirmwareImage.FromBytes(b));
        var r = Boot("tag first, data cut at 50 %", image);
        Assert.NotNull(r.Passes[0].HandoverCycle);
        var s = StartupRun.Run(image, new StartupRunOptions(Seconds: 3));
        output.WriteLine($"  then the program: {s.Outcome}");
        // Every reset boots again, finds the tag valid and hands over again: no stop in the boot block to reflash from.
        Assert.Equal(StartupOutcome.ResetLoop, s.Outcome);
    }
}
