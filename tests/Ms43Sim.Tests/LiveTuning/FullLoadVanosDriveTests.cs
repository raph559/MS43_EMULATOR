using System.Buffers.Binary;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;

namespace Ms43Sim.Tests.LiveTuning;

public sealed class Fw061FactAttribute : FactAttribute
{
    public Fw061FactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MS43_FW061_BIN")))
            Skip = "Set MS43_FW061_BIN to the firmware 0.6.1 build to run the full-load VANOS drive.";
    }
}

/// <summary>
/// Firmware 0.6.1's full-load VANOS setpoint curves in a whole drive: the tester edits both RON98 curves over the K-line
/// while the engine idles, the car then pulls at full load, and the curves are reverted halfway. No RAM is touched: the
/// edits are the app's own requests, and the setpoints are the firmware's (8971 intake, 8ADF exhaust).
/// </summary>
public sealed class FullLoadVanosDriveTests(FullLoadVanosDriveTests.Runs runs) : IClassFixture<FullLoadVanosDriveTests.Runs>
{
    const int Intake = 198, Exhaust = 199, IntakeAt = 0x7635C, ExhaustAt = 0x76268, SpeedAxis = 0x74C12, Bytes = 16;

    // Flat curves, so the setpoint does not depend on the exact engine speed: 96.0 and -93.0 °CRK.
    const byte IntakeEdit = 96, ExhaustEdit = 88;

    // Seconds from key-on, each in the steady part of its phase.
    const double PartLoad = 14.0, Edited = 21.0, Reverted = 26.0;

    public sealed class Runs
    {
        public DriveResult? Live { get; }
        public DriveResult? Flashed { get; }

        public Runs()
        {
            if (Environment.GetEnvironmentVariable("MS43_FW061_BIN") is not { Length: > 0 } path) return;
            var image = File.ReadAllBytes(path);
            var results = new[] { true, false }.AsParallel().AsOrdered().WithDegreeOfParallelism(2)
                .Select(live => DriveRun.RunWithChecks(TestImages.AsFlashed(image.ToArray()), DriveParser.Parse(Text(live)))).ToArray();
            (Live, Flashed) = (results[0], results[1]);
        }
    }

    static byte[] Flat(byte value) => Enumerable.Repeat(value, Bytes).ToArray();

    /// <summary>The same drive with and without the edits: the status is polled in both, as the app does.</summary>
    static string Text(bool live)
    {
        var edits = string.Empty;
        var revert = string.Empty;
        if (live)
        {
            uint revision = 0;
            edits = Send(Open());
            foreach (var (id, offset, value) in new[] { (Intake, 0, IntakeEdit), (Exhaust, 16, ExhaustEdit) })
            {
                edits += Send(Mutate(Load(id, offset), revision++));
                edits += Send(Mutate(LiveOverlay.Write(id, 0, Flat(value)), revision++));
                edits += Send(Mutate(LiveOverlay.On(id, LiveOverlay.Crc32(Flat(value))), revision++));
            }
            revert = Send(Mutate(LiveOverlay.Revert(), revision));
        }
        return "drive full-load-vanos\n" + Warm + "3 on\nkline every 1 6D 00\n1.5 crank rpm=200\n4 idle\n" + edits + "2 idle\n"
            + "4 drive gear=3 rpm=2500 pedal=15\n"                      // part load: the part-load maps
            + "1 drive gear=3 speed=50..85 pedal=95\n"
            + "6 drive gear=3 rpm=4000 pedal=95\n" + revert             // full load, both curves live, then flashed
            + "5 drive gear=3 rpm=4000 pedal=95\n"
            + "3 drive gear=3 speed=85..25 pedal=0\n2 idle\n";         // a coast: a jump down to idle stalls any bin
    }

    static double At(DriveResult run, double seconds, string column)
    {
        var index = VariableTrace.Columns.ToList().IndexOf(column);
        return run.Trace.MinBy(row => Math.Abs(row.Seconds - seconds))!.Values[index]!.Value;
    }

    /// <summary>The flashed curve at an engine speed, interpolated over its own axis, as a raw cell.</summary>
    static double Curve(DriveResult run, int address, double rpm)
    {
        var bytes = run.Image.Image.Bytes.ToArray();
        double Speed(int i) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(SpeedAxis + 2 * i));
        var at = Enumerable.Range(0, Bytes - 2).Last(i => i == 0 || Speed(i) <= rpm);
        var share = Math.Clamp((rpm - Speed(at)) / (Speed(at + 1) - Speed(at)), 0, 1);
        return bytes[address + at] + share * (bytes[address + at + 1] - bytes[address + at]);
    }

    static double IntakeDegrees(double raw) => 0.375 * raw + 60;
    static double ExhaustDegrees(double raw) => -0.375 * raw - 60;

    [Fw061Fact]
    public void AtFullLoadTheEcuFollowsTheLiveCurvesAndGoesBackToTheFlashedOnesAfterARevert()
    {
        var (live, flashed) = (runs.Live!, runs.Flashed!);
        foreach (var run in new[] { live, flashed })
            Assert.InRange(At(run, Edited, "rpm_ecu"), 3900, 4100);

        var speed = At(flashed, Edited, "rpm_ecu");
        var (intake, exhaust) = (IntakeDegrees(Curve(flashed, IntakeAt, speed)), ExhaustDegrees(Curve(flashed, ExhaustAt, speed)));
        Assert.True(Math.Abs(intake - IntakeDegrees(IntakeEdit)) > 2 && Math.Abs(exhaust - ExhaustDegrees(ExhaustEdit)) > 2,
            $"the edits must differ from the flashed curves ({intake:F1}, {exhaust:F1}) to prove anything");

        Assert.Equal(intake, At(flashed, Edited, "cam_in_sp_deg"), 0.75);
        Assert.Equal(exhaust, At(flashed, Edited, "cam_ex_sp_deg"), 0.75);
        Assert.Equal(IntakeDegrees(IntakeEdit), At(live, Edited, "cam_in_sp_deg"), 0.2);
        Assert.Equal(ExhaustDegrees(ExhaustEdit), At(live, Edited, "cam_ex_sp_deg"), 0.2);
        Assert.Equal(intake, At(live, Reverted, "cam_in_sp_deg"), 0.75);
        Assert.Equal(exhaust, At(live, Reverted, "cam_ex_sp_deg"), 0.75);
    }

    [Fw061Fact]
    public void AtPartLoadTheFullLoadCurvesChangeNothing()
    {
        Assert.Equal(At(runs.Flashed!, PartLoad, "cam_in_sp_deg"), At(runs.Live!, PartLoad, "cam_in_sp_deg"), 0.75);
        Assert.Equal(At(runs.Flashed!, PartLoad, "cam_ex_sp_deg"), At(runs.Live!, PartLoad, "cam_ex_sp_deg"), 0.75);
    }

    [Fw061Fact]
    public void EveryRequestIsAcceptedAndTheDrivePassesAsWithoutEdits()
    {
        foreach (var exchange in runs.Live!.KLine)
        {
            Assert.Equal(KLineOutcome.Replied, exchange.Outcome);
            Assert.True(exchange.Reply![2] == 0xA0, $"{Convert.ToHexString(exchange.Request.ToArray())} -> {Convert.ToHexString(exchange.Reply.ToArray())}");
        }
        Assert.Equal(RunVerdict.Pass, runs.Flashed!.Verdict);
        Assert.Equal(RunVerdict.Pass, runs.Live.Verdict);
        Assert.Equal(runs.Flashed.Checks.Select(c => (c.Name, c.Status)), runs.Live.Checks.Select(c => (c.Name, c.Status)));
    }
}
