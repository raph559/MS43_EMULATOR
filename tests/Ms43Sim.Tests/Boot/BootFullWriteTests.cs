using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using Xunit.Abstractions;

namespace Ms43Sim.Tests.Boot;

/// <summary>
/// A full write (program, then calibration) through the boot's own DS2 commands at 125,000 baud, against the modelled
/// AM29F400BB, and what a power or PC failure at each stage of it leaves: whether the DME starts, stays in its boot, and
/// what brings it back. Slow: each full write is several emulated minutes.
/// </summary>
/// <remarks>
/// xUnit runs the tests of one class one after another; each case is its own class below so the seven run in parallel.
/// </remarks>
[Trait("Category", "FullFlash")]
public abstract class BootFullWriteTests(ITestOutputHelper output)
{
    const int Program = 0x090000;

    static byte[] Car => FlashImageBuilder.AsFlashedFull(FirmwareImage.FromBytes(TestBins.CarBytes)).Image.ToArray();

    public enum Stage { ProgramErase, ProgramWriteHalf, BetweenHalves, CalibrationErase, CalibrationWriteHalf }

    static BootWriter KeyOn(byte[] flash)
    {
        var m = Machine.Create(FlashImageBuilder.Raw(FirmwareImage.FromBytes(flash)), new MachineOptions { ModelFlashChip = true });
        m.PowerOn();
        var w = new BootWriter(m);
        w.Bench.Wait(3);
        return w;
    }

    static (BootOutcome Boot, StartupOutcome Startup) NextKeyOn(byte[] flash)
    {
        var image = FlashImageBuilder.Raw(FirmwareImage.FromBytes(flash));
        return (BootRun.Run(image, new(MaxCycles: 20_000_000)).Outcome, StartupRun.Run(image, new StartupRunOptions(Seconds: 3)).Outcome);
    }

    static void AssertOk(byte[]? reply, byte result = 0x01)
    {
        Assert.NotNull(reply);
        Assert.Equal(0xA0, reply![2]);
        Assert.Equal(result, reply[8]);
    }

    /// <summary>Unlock and 125,000 baud.</summary>
    static void Open(BootWriter w, byte[] car)
    {
        Assert.Equal(0xA0, w.Unlock(car)![2]);
        Assert.True(w.SwitchTo125k());
    }

    /// <summary>The program half: check, erase the six program sectors, write 0x10000-0x6FFEF at 0x90000, finalize.</summary>
    static void WriteProgramHalf(BootWriter w, byte[] car)
    {
        Assert.NotNull(w.Check(Program));
        AssertOk(w.Erase(Program, 30));
        Assert.Equal(0, w.WriteProgram(car));
        AssertOk(w.Finalize(Program));
    }

    static void WriteCalibrationHalf(BootWriter w, byte[] car)
    {
        Assert.NotNull(w.Check());
        AssertOk(w.Erase());
        Assert.Equal(0, w.WriteCalibration(car));
        AssertOk(w.Finalize());
    }

    void Show(string name, BootWriter w)
    {
        var chip = w.Machine.Bus.Chip!;
        output.WriteLine($"{name}: {chip.SectorsErased} sectors erased, {chip.WordsProgrammed} words, {w.Resent} requests sent again, "
            + $"program tag {chip.PeekArray16(0x6FFF0):X4} {chip.PeekArray16(0x6FFF2):X4}, calibration tag {chip.PeekArray16(0x7FFF0):X4} {chip.PeekArray16(0x7FFF2):X4}, "
            + $"at {w.Machine.Cycles / 24e6:F0} s");
    }

    /// <summary>A full write from an intact DME, cut at <paramref name="stage"/>: the flash it leaves.</summary>
    static byte[] FullWriteCutAt(Stage stage, byte[] car, out BootWriter w)
    {
        w = KeyOn(car);
        Open(w, car);
        Assert.NotNull(w.Check(Program));
        if (stage == Stage.ProgramErase)
        {
            Assert.Null(w.Erase(Program, 2));                    // the 6 s erase of six sectors, cut after 2 s
            return w.Machine.Bus.FlashContents();
        }
        AssertOk(w.Erase(Program, 30));
        Assert.Equal(0, w.WriteProgram(car, stage == Stage.ProgramWriteHalf ? 1500 : null));
        if (stage == Stage.ProgramWriteHalf)
            return w.Machine.Bus.FlashContents();                // 1,500 of about 3,030 program blocks
        AssertOk(w.Finalize(Program));
        if (stage == Stage.BetweenHalves)
            return w.Machine.Bus.FlashContents();
        Assert.NotNull(w.Check());
        if (stage == Stage.CalibrationErase)
        {
            Assert.Null(w.Erase(waitSeconds: 0.3));
            return w.Machine.Bus.FlashContents();
        }
        AssertOk(w.Erase());
        Assert.Equal(0, w.WriteCalibration(car, 250));
        return w.Machine.Bus.FlashContents();
    }

    protected void AFullWrite_EndsIdentical_AndTheEcuStarts()
    {
        var car = Car;
        var w = KeyOn(car);
        Open(w, car);
        WriteProgramHalf(w, car);
        WriteCalibrationHalf(w, car);
        Show("full write", w);
        var after = w.Machine.Bus.FlashContents();
        Assert.Equal(car, after);                                 // both tags included: the boot wrote them
        Assert.Equal(7, w.Machine.Bus.Chip!.SectorsErased);       // 0x10000-0x7FFFF; never the boot block or 0x08000
        Assert.Equal((BootOutcome.HandedOver, StartupOutcome.SchedulerRunning), NextKeyOn(after));
    }

    /// <summary>
    /// A cut anywhere but between the two halves leaves the DME in its boot. A cut in the program half needs a full write
    /// again: a calibration-only write leaves it in the boot. A cut in the calibration half is fixed by a calibration-only
    /// write. Between the halves, it starts. In the boot, the program check answers 0Ch (not complete) for a minute in
    /// every case, an intact program included: it cannot tell which write is needed.
    /// </summary>
    protected void ACutFullWrite_AndWhatBringsItBack(Stage stage, bool starts, bool aCalibrationWriteFixesIt)
    {
        var car = Car;
        var cut = FullWriteCutAt(stage, car, out var w);
        Show($"cut at {stage}", w);
        var next = NextKeyOn(cut);
        output.WriteLine($"  next key-on: {next}");
        Assert.Equal(starts ? (BootOutcome.HandedOver, StartupOutcome.SchedulerRunning) : (BootOutcome.StayedInBoot, StartupOutcome.StayedInBoot), next);

        var p = KeyOn(cut);
        Open(p, car);
        // The program check, asked every 2 s for a minute: does it settle once the boot has checked the program?
        var program = new List<string>();
        for (var t = 0; t < 30; t++)
        {
            byte[]? r = null;
            for (var i = 0; i < 5 && r is not { Length: 10 }; i++)
                r = p.Check(Program);
            program.Add(r is { Length: 10 } ? r[8].ToString("X2") : "-");
            p.Bench.Wait(2);
        }
        output.WriteLine($"  program check every 2 s: {string.Join(" ", program)}");
        if (stage <= Stage.ProgramWriteHalf)
            Assert.All(program, r => Assert.Equal("0C", r));
        else if (starts)
            Assert.All(program, r => Assert.Equal("01", r));

        // A calibration-only write, as MS4x Flasher's Partial Write: check, erase, write, then the finalize.
        Assert.NotNull(p.Check());
        AssertOk(p.Erase());
        Assert.Equal(0, p.WriteCalibration(car));
        var final = p.Finalize();
        output.WriteLine($"  calibration finalize: {Ds2Bench.Hex(final?.Take(10))}");
        var fixedByCalibration = NextKeyOn(p.Machine.Bus.FlashContents());
        output.WriteLine($"  after a calibration-only write: {fixedByCalibration}");
        Assert.Equal(aCalibrationWriteFixesIt, fixedByCalibration.Boot == BootOutcome.HandedOver);
        // The finalize's answer does not say whether the DME will start: after a cut in the program erase it answers 01
        // (the calibration is whole) and the DME still stays in its boot; after a cut in the program write it answers 0Fh.
        if (aCalibrationWriteFixesIt)
            Assert.Equal(0x01, final![8]);
    }

    protected void ACutInTheProgramHalf_IsBroughtBackByAFullWrite()
    {
        var car = Car;
        var cut = FullWriteCutAt(Stage.ProgramWriteHalf, car, out _);
        var w = KeyOn(cut);
        Open(w, car);
        WriteProgramHalf(w, car);
        WriteCalibrationHalf(w, car);
        Show("full write again", w);
        var after = w.Machine.Bus.FlashContents();
        Assert.Equal(car, after);
        Assert.Equal((BootOutcome.HandedOver, StartupOutcome.SchedulerRunning), NextKeyOn(after));
    }
}

[Trait("Category", "FullFlash")]
public class AFullWrite(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void EndsIdentical_AndTheEcuStarts() => AFullWrite_EndsIdentical_AndTheEcuStarts();
}

[Trait("Category", "FullFlash")]
public class AFullWriteCutInTheProgramErase(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void StaysInTheBoot_AndNeedsAFullWrite() => ACutFullWrite_AndWhatBringsItBack(Stage.ProgramErase, false, false);
}

[Trait("Category", "FullFlash")]
public class AFullWriteCutHalfwayThroughTheProgram(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void StaysInTheBoot_AndNeedsAFullWrite() => ACutFullWrite_AndWhatBringsItBack(Stage.ProgramWriteHalf, false, false);

    [Fact] public void IsBroughtBackByAFullWrite() => ACutInTheProgramHalf_IsBroughtBackByAFullWrite();
}

[Trait("Category", "FullFlash")]
public class AFullWriteCutBetweenTheHalves(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void Starts() => ACutFullWrite_AndWhatBringsItBack(Stage.BetweenHalves, true, true);
}

[Trait("Category", "FullFlash")]
public class AFullWriteCutInTheCalibrationErase(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void StaysInTheBoot_AndACalibrationWriteFixesIt() => ACutFullWrite_AndWhatBringsItBack(Stage.CalibrationErase, false, true);
}

[Trait("Category", "FullFlash")]
public class AFullWriteCutHalfwayThroughTheCalibration(ITestOutputHelper o) : BootFullWriteTests(o)
{
    [Fact] public void StaysInTheBoot_AndACalibrationWriteFixesIt() => ACutFullWrite_AndWhatBringsItBack(Stage.CalibrationWriteHalf, false, true);
}
