using System.Buffers.Binary;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;
using static Ms43Sim.Tests.LiveTuning.PopsWindowTests;

namespace Ms43Sim.Tests.LiveTuning;

public sealed class AutoBlip065TheoryAttribute : TheoryAttribute
{
    public AutoBlip065TheoryAttribute()
    {
        if (!AutoBlip065Tests.Builds.Any()) Skip = "Set MS43_FW065_BIN or MS43_FW07_BIN to a firmware 0.6.5 or 0.7 build.";
    }
}

/// <summary>The blip's road speed since firmware 0.6.5: the lower of the wired signal and the CAN speed of the ASC.</summary>
public sealed class AutoBlip065Tests
{
    public static IEnumerable<object[]> Builds => new[] { "MS43_FW065_BIN", "MS43_FW07_BIN" }
        .Where(name => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))).Select(name => new object[] { name });

    const uint Wired = 0x4047F, AscSpeed = 0x406F4;
    const ushort Clutch = 1 << 6, Braking = Clutch | (1 << 3) | (1 << 4);

    static byte[] Image(string build, bool enabled = true)
    {
        var image = File.ReadAllBytes(Environment.GetEnvironmentVariable(build)!);
        image[0x71360] = enabled ? (byte)1 : (byte)0;
        return image;
    }

    static Machine Fourth(string build, bool asc = true, bool enabled = true)
    {
        var image = Image(build, enabled);
        var m = V10Fixture.Boot(image, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x6E3E2)));
        PutByte(m, 0x401AE, 4);
        PutByte(m, Wired, 90);
        PutByte(m, 0x4007F, 30);
        PutByte(m, 0x40433, 180);
        PutByte(m, 0xE0FF, 0);
        m.Bus.Poke16(0xFD9C, (ushort)(asc ? 4 : 0));
        m.Bus.Poke16(0xFD2E, 0);
        Tick(m);
        m.Bus.Poke16(0xFD2E, Braking);
        return m;
    }

    // Execute the stock validity check and decoder, including the actual 0D:50E8 store.
    static void Receive(Machine m, double kmh, bool invalid = false)
    {
        var frame = CanPartners.Asc1(new CarState { SpeedKmh = kmh });
        PutByte(m, 0xE1A4, (byte)(frame.Data[1] | (invalid ? 4 : 0)));
        PutByte(m, 0xE1A5, frame.Data[2]);
        var sp = m.Cpu.R(0);
        m.Cpu.Jump(0x0D, 0x50A4);
        m.Run(5000, x => x.Cpu.Address == 0xD519A);
        Assert.Equal(0xD519Au, m.Cpu.Address);
        Assert.Equal(sp, m.Cpu.R(0));
        if (!invalid) Assert.Equal((ushort)(128 * kmh), m.Bus.Peek16(AscSpeed));
    }

    static void Stopped(Machine m)
    {
        Assert.False(Flag(m, BlipOn));
        Assert.Equal(0, m.Bus.Peek16(BlipAdd));
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void StartAndHoldUseTheSameLowerSpeedAndStopBelowTheMinimum(string build)
    {
        var m = Fourth(build);
        Receive(m, 29.9375);
        Tick(m);
        Stopped(m);
        Receive(m, 75.5);
        Tick(m);
        Assert.True(Flag(m, BlipOn));
        Assert.Equal(75 * 89 / 64, Byte(m, BlipTgt));
        PutByte(m, 0x4007F, 100);
        Receive(m, 60);
        Tick(m);
        Assert.Equal(60 * 89 / 64, Byte(m, BlipTgt));
        Assert.True(Flag(m, BlipHold));
        Assert.Equal(0, m.Bus.Peek16(BlipAdd));
        Receive(m, 29);
        Tick(m);
        Stopped(m);
        Assert.Equal(90, Byte(m, Wired));
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void AConstantSpeedAtTwentyMillisecondsIsFreshButSilenceStopsAndCannotRetrigger(string build)
    {
        var m = Fourth(build);
        for (int i = 0; i < 10; i++)
        {
            Receive(m, 70);
            Tick(m);
            Tick(m);
            Assert.True(Flag(m, BlipOn));
        }
        for (int i = 0; i < 3; i++) Tick(m);
        Assert.True(Flag(m, BlipOn));
        Tick(m);
        Stopped(m);
        Receive(m, 65);
        Tick(m);
        Stopped(m);
        m.Bus.Poke16(0xFD2E, 0);
        for (int i = 0; i < 300; i++) Tick(m);
        m.Bus.Poke16(0xFD2E, Braking);
        Tick(m);
        Stopped(m);
        Receive(m, 60);
        Tick(m);
        Assert.True(Flag(m, BlipOn));
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void AnInvalidFrameOrFaultDropsTheAdditionImmediately(string build)
    {
        foreach (var fault in new Action<Machine>[]
        {
            m => Receive(m, 60, invalid: true),
            m => Receive(m, 0),
            m => Receive(m, 330),
            m => m.Bus.Poke16(0xFDBA, 0x8000),
            m => m.Bus.Poke16(0xFD16, 0x4000),
            m => m.Bus.Poke16(0xFD9C, 0)
        })
        {
            var m = Fourth(build);
            Receive(m, 70);
            Tick(m);
            Assert.True(Flag(m, BlipOn));
            Assert.True(m.Bus.Peek16(BlipAdd) > 0);
            fault(m);
            Tick(m);
            Stopped(m);
        }
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void WiredOnlyCarsKeepTheirSpeedAndCanNeverRaisesTheWiredTarget(string build)
    {
        var m = Fourth(build, asc: false);
        Tick(m);
        Assert.True(Flag(m, BlipOn));
        Assert.Equal(90 * 89 / 64, Byte(m, BlipTgt));
        m = Fourth(build);
        Tick(m);
        Stopped(m);
        Receive(m, 110);
        Tick(m);
        Assert.Equal(90 * 89 / 64, Byte(m, BlipTgt));
        PutByte(m, Wired, 0);
        Tick(m);
        Stopped(m);
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void TheOriginalSwitchBrakeAndGearConditionsStillApply(string build)
    {
        var m = Fourth(build, enabled: false);
        Receive(m, 65);
        Tick(m);
        Stopped(m);
        m = Fourth(build);
        foreach (ushort switches in new ushort[] { 0x18, Clutch, Clutch | 8, Clutch | 16 })
        {
            m.Bus.Poke16(0xFD2E, switches);
            Receive(m, 65);
            Tick(m);
            Stopped(m);
        }
        m.Bus.Poke16(0xFD2E, Braking);
        PutByte(m, 0x401AE, 2);
        Receive(m, 65);
        Tick(m);
        Stopped(m);
    }

    [AutoBlip065Theory, MemberData(nameof(Builds))]
    public void FourthToThirdUnderBrakingFollowsCanWhileThePulseSpeedStillReadsHigh(string build)
    {
        // Only the blip switch is changed in flash. Both speed inputs come from the simulated car.
        const string drive = """
            drive blip-hard-braking
            start blank
            set coolant=90 oil=90 intake=33 ambient=20
            3 on
            1.5 crank rpm=200
            6 idle
            6 drive gear=4 speed=25..90 pedal=20
            2 drive gear=4 speed=90 pedal=0
            0.4 drive gear=N clutch=1 brake=1 rpm=3015..3450 speed=90..78
            0.6 drive gear=N clutch=1 brake=1 rpm=3450..2670 speed=78..60
            1.5 drive gear=3 clutch=0 brake=0 speed=60..40 pedal=0
            2 drive gear=N clutch=1 rpm=1800..800 speed=40..0 pedal=0
            3 idle clutch=0
            """;
        var samples = new List<(int Wired, int Can, int Target)>();
        void Attach(DriveContext dc) => dc.PowerCycleStarted += (machine, _) =>
            machine.OnInstruction(0xD80DE, m =>
            {
                if (Flag(m, BlipOn) && m.Cycles / 24e6 is >= 18.6 and <= 19.5)
                    samples.Add((Byte(m, Wired), m.Bus.Peek16(AscSpeed) >> 7, Byte(m, BlipTgt)));
            });
        var run = DriveRun.RunWithChecks(TestImages.AsFlashed(Image(build)), DriveParser.Parse(drive),
            new DriveRunOptions(Observers: [Attach]));
        Assert.True(run.Verdict == RunVerdict.Pass, string.Join("; ", Verdict.Reasons(run.Checks, run.Coverage!)));
        Assert.True(samples.Count >= 70);
        Assert.Contains(samples, s => s.Wired >= 83 && s.Can <= 62 && s.Target * 32 < 2800);
        Assert.All(samples, s => Assert.Equal(Math.Min(s.Wired, s.Can) * 89 / 64, s.Target));
    }
}
