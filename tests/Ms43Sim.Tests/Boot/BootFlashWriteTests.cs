using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using Xunit.Abstractions;

namespace Ms43Sim.Tests.Boot;

/// <summary>
/// Exercises calibration writes against the modelled AM29F400BB using the original boot block.
/// A DME left in its boot loop by a cut calibration write is unlocked, erased and
/// written again, and starts; a cut during the erase or part way through the write leaves it in the boot, from where the
/// same write finishes the job; the boot refuses the boot block and the tag.
/// </summary>
public class BootFlashWriteTests(ITestOutputHelper output)
{
    static byte[] Car => FlashImageBuilder.AsFlashedFull(FirmwareImage.FromBytes(TestBins.CarBytes)).Image.ToArray();

    static byte[] CalibrationCutAtHalf()
    {
        var b = Car;
        Array.Fill(b, (byte)0xFF, 0x78000, 0x80000 - 0x78000);
        return b;
    }

    [ThreadStatic] static bool ProgramRan;
    [ThreadStatic] static int FlashCommandsInBoot;

    static BootWriter KeyOn(byte[] flash)
    {
        var m = Machine.Create(FlashImageBuilder.Raw(FirmwareImage.FromBytes(flash)), new MachineOptions { ModelFlashChip = true });
        m.PowerOn();
        m.WatchdogServiced += pc => { if (pc == 0x0E0144) ProgramRan = true; };
        m.OnInstruction(0x000A88, _ => FlashCommandsInBoot++);
        var w = new BootWriter(m);
        w.Bench.Wait(3);
        return w;
    }

    static BootOutcome NextKeyOn(byte[] flash) =>
        BootRun.Run(FlashImageBuilder.Raw(FirmwareImage.FromBytes(flash)), new(MaxCycles: 20_000_000)).Outcome;

    void Show(BootWriter w)
    {
        foreach (var (request, reply) in w.Bench.Log.Where(e => e.Request[2] != 0x07 || e.Request[3] != 0x02))
        {
            if (reply is [_, 0x04, 0xA1, _])
                continue;                                    // the busy answers while the seed delay or the finalize runs
            output.WriteLine($"{Ds2Bench.Hex(request.Take(Math.Min(request.Length, 10)))} → {Ds2Bench.Hex(reply?.Take(12))}");
        }
        var chip = w.Machine.Bus.Chip!;
        output.WriteLine($"chip: {chip.SectorsErased} sector(s) erased, {chip.WordsProgrammed} words programmed, {chip.Exceeded} refused, "
            + $"tag {chip.PeekArray16(0x7FFF0):X4} {chip.PeekArray16(0x7FFF2):X4}, at {w.Machine.Cycles / 24e6:F1} s; "
            + $"program main loop ran: {ProgramRan}, boot 07 handler entered {FlashCommandsInBoot} times");
    }

    static void AssertOk(byte[]? reply, byte result = 0x01)
    {
        Assert.NotNull(reply);
        Assert.Equal(0xA0, reply![2]);
        Assert.Equal(result, reply[8]);
    }

    /// <summary>Unlock, check, erase, write, finalize: the whole calibration, as a writer would.</summary>
    static void WriteWhole(BootWriter w, byte[] target, byte checkResult)
    {
        Assert.Equal(new byte[] { 0x12, 0x05, 0xA0, 0x00, 0xB7 }, w.Unlock(target));
        AssertOk(w.Check(), checkResult);
        AssertOk(w.Erase());
        Assert.Equal(0, w.WriteCalibration(target));
        AssertOk(w.Finalize());
    }

    [Fact]
    public void ACutCalibration_IsWrittenAgainThroughTheBoot_AndTheEcuStarts()
    {
        var target = Car;
        var w = KeyOn(CalibrationCutAtHalf());
        WriteWhole(w, target, checkResult: 0x0F);            // 0Fh: the calibration is not complete
        Show(w);
        var after = w.Machine.Bus.FlashContents();
        Assert.Equal(target, after);                          // the tag included: the boot wrote it at the finalize
        Assert.Equal(1, w.Machine.Bus.Chip!.SectorsErased);
        Assert.Equal(BootOutcome.HandedOver, NextKeyOn(after));
        var s = StartupRun.Run(FlashImageBuilder.Raw(FirmwareImage.FromBytes(after)), new StartupRunOptions(Seconds: 3));
        output.WriteLine($"next key-on, 3 s: {s.Outcome}");
        Assert.Equal(StartupOutcome.SchedulerRunning, s.Outcome);
    }

    [Fact]
    public void AnIntactDme_ZeroesTheTagBeforeErasing_SoACutEraseStaysInTheBoot()
    {
        var car = Car;
        var w = KeyOn(car);
        w.Unlock(car);
        AssertOk(w.Check(), 0x01);                             // 01h: the calibration is complete
        Assert.Null(w.Erase(waitSeconds: 0.3));                // the power goes 0.3 s into the 1 s erase
        Show(w);
        var cut = w.Machine.Bus.FlashContents();
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, cut.AsSpan(0x7FFF0, 4).ToArray());
        Assert.Equal(car.AsSpan(0, 0x70000).ToArray(), cut.AsSpan(0, 0x70000).ToArray());
        Assert.Equal(BootOutcome.StayedInBoot, NextKeyOn(cut));
    }

    [Fact]
    public void AWriteCutPartWay_StaysInTheBoot_AndTheSameWriteFinishesIt()
    {
        var car = Car;
        var w = KeyOn(car);
        w.Unlock(car);
        AssertOk(w.Check());
        AssertOk(w.Erase());
        Assert.Equal(0, w.WriteCalibration(car, blocks: 250));   // the power goes after 250 of 556 blocks
        var cut = w.Machine.Bus.FlashContents();
        Assert.Equal(BootOutcome.StayedInBoot, NextKeyOn(cut));

        var again = KeyOn(cut);
        WriteWhole(again, car, checkResult: 0x0F);
        Show(again);
        var after = again.Machine.Bus.FlashContents();
        Assert.Equal(car, after);
        Assert.Equal(BootOutcome.HandedOver, NextKeyOn(after));
    }

    [Fact]
    public void TheBootRefusesTheBootBlockAndTheTag()
    {
        var car = Car;
        var w = KeyOn(car);
        w.Unlock(car);
        Assert.Equal(0xB0, w.WriteBlock(0x003000, new byte[] { 0, 0 })![2]);
        Assert.Equal(0xB0, w.WriteBlock(0x07FFF0, new byte[] { 0, 0 })![2]);
        // An erase asked for at 000000 erases the calibration sector, not the boot block [emu; why it picks that sector: unk].
        AssertOk(w.Erase(0x000000));
        Show(w);
        var after = w.Machine.Bus.FlashContents();
        Assert.Equal(car.AsSpan(0, 0x70000).ToArray(), after.AsSpan(0, 0x70000).ToArray());
        Assert.All(after.AsSpan(0x70000).ToArray(), b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void AWrongKey_LeavesTheFlashLocked()
    {
        var car = Car;
        var w = KeyOn(car);
        byte[]? seed = null;
        for (var i = 0; i < 30 && seed is not { Length: > 5 }; i++)
        {
            seed = w.Bench.Exchange(new byte[] { 0x90, 0x42, 0x4D, 0x57, 0x01 });
            w.Bench.Wait(0.5);
        }
        var key = BootWriter.Key(seed!, 0x01, car);
        key[3] ^= 0x01;
        Assert.NotEqual(0xA0, w.Bench.Exchange(new byte[] { 0x90, key[0], key[1], key[2], key[3] })![2]);
        Assert.Equal(0xA2, w.Erase()![2]);
        Show(w);
        Assert.Equal(0, w.Machine.Bus.Chip!.SectorsErased);
        Assert.Equal(0, w.Machine.Bus.Chip!.WordsProgrammed);
    }
}
