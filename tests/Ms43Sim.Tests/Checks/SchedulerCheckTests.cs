using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.Support.CheckRuns;

namespace Ms43Sim.Tests.Checks;

public class SchedulerCheckTests
{
    static string Why(ICheck c) => string.Join("; ", c.Findings.Select(f => f.Message));

    [Fact] public void CarWarmStartAndIdle_PassTheScheduler()
    {
        var check = DriveRunWithChecks(DriveBuilder.Named("warm-start")).Check("scheduler");
        Assert.True(check.Status == CheckStatus.Pass, Why(check));
    }

    [Fact] public void APowerCycle_RestartsTheWindow()                      // a key-off then key-on must not read a gap across the off time
    {
        var r = DriveRunWithChecks(DriveBuilder.Named("key-cycle"));
        Assert.Equal(2, r.PowerCycles.Count);
        Assert.True(r.Check("scheduler").Status == CheckStatus.Pass, Why(r.Check("scheduler")));
        Assert.Empty(r.Check("scheduler").Findings);
    }

    [Fact] public void TheAppsConnect_PassesTheScheduler()
    {
        // The serial-line task T10ms:08h (09:FAAE) holds the connect's reply by arming itself for 40 ms (F910 = 4), and every
        // 10 ms again once the session runs: R2 judges each gap by the period the task armed, not by 10 ms.
        var r = DriveRunWithChecks(DriveParser.Parse("drive connect\nstart blank\nset coolant=90 oil=90 intake=33 ambient=20 clock=60\n"
            + "3 on\n1.5 crank rpm=200\n5 idle\nkline connect\nkline poll\n3 idle\n"));
        Assert.Contains(r.KLine, e => e.Outcome == KLineOutcome.Replied && e.Request[2] == 0x91);
        Assert.True(r.Check("scheduler").Status == CheckStatus.Pass, Why(r.Check("scheduler")));
    }

    [Fact] public void StockFile_NotEvaluated_ForTheScheduler()             // the stock program's hook sites differ
    {
        var r = DriveRunWithChecks(DriveBuilder.Named("warm-start"), TestImages.AsFlashed(TestBins.StockBytes));
        Assert.Equal(CheckStatus.NotEvaluated, r.Check("scheduler").Status);
    }

    const ulong Second = 24_000_000;

    static Drive WarmIdleDrive(string name, int idleSeconds) => DriveParser.Parse(
        $"drive {name}\nstart blank\nset coolant=90 oil=90 intake=33 ambient=20 clock=60\n3 on\n1.5 crank rpm=200\n{idleSeconds} idle\n");

    static DriveResult RunWithObserver(Drive drive, Action<Machine> onMachine)
    {
        CheckSet? set = null;
        var r = DriveRun.Run(TestImages.Car, drive, new DriveRunOptions(
            Observers: [context => set = CheckSet.Attach(context), context => context.PowerCycleStarted += (m, _) => onMachine(m)]));
        return r with { Checks = set!.Checks };
    }

    static void PokeTask27Gate(Machine m, ushort value)
    {
        m.Bus.Poke16(0x40C94, value);
        m.Bus.Poke16(0x40E02, value);
    }

    [Fact] public void Task27_SkippedByFirmwareGate_PassesTheScheduler()
    {
        var runs = 0;
        var r = RunWithObserver(WarmIdleDrive("task27-skipped", 4), m =>
        {
            m.OnInstruction(0x0E0806, x => PokeTask27Gate(x, 0x1608));
            m.OnInstruction(0x0E09A8, x => { if ((x.Cpu.R(10) >> 2) == 0x27) runs++; });
        });
        var scheduler = r.Check("scheduler");
        Assert.Equal(0, runs);
        Assert.True(scheduler.Status == CheckStatus.Pass, Why(scheduler));
        Assert.Empty(scheduler.Findings);
    }

    [Fact] public void Task27_GoesFromRunningToSkipped_DoesNotReportOverdue()
    {
        var before4s = 0;
        var after45s = 0;
        var r = RunWithObserver(WarmIdleDrive("task27-running-to-skipped", 6), m =>
        {
            m.OnInstruction(0x0E0806, x => { if (x.Cycles >= 4 * Second) PokeTask27Gate(x, 0x1608); });
            m.OnInstruction(0x0E09A8, x =>
            {
                if ((x.Cpu.R(10) >> 2) != 0x27) return;
                if (x.Cycles < 4 * Second) before4s++;
                else if (x.Cycles >= 45 * (Second / 10)) after45s++;
            });
        });
        var scheduler = r.Check("scheduler");
        Assert.True(before4s >= 1, $"expected Q3:27h to run before 4 s, got {before4s}");
        Assert.Equal(0, after45s);
        Assert.True(scheduler.Status == CheckStatus.Pass, Why(scheduler));
        Assert.Empty(scheduler.Findings);
    }

    [Fact] public void Task27_GoesFromSkippedToEligible_PassesWhenItRuns()
    {
        var before5s = 0;
        var after5s = 0;
        var r = RunWithObserver(WarmIdleDrive("task27-skipped-to-eligible", 6), m =>
        {
            m.OnInstruction(0x0E0806, x => PokeTask27Gate(x, x.Cycles < 5 * Second ? (ushort)0x1608 : (ushort)0x1101));
            m.OnInstruction(0x0E09A8, x =>
            {
                if ((x.Cpu.R(10) >> 2) != 0x27) return;
                if (x.Cycles < 5 * Second) before5s++;
                else after5s++;
            });
        });
        var scheduler = r.Check("scheduler");
        Assert.Equal(0, before5s);
        Assert.True(after5s >= 2, $"expected Q3:27h to run at least twice after 5 s, got {after5s}");
        Assert.True(scheduler.Status == CheckStatus.Pass, Why(scheduler));
        Assert.Empty(scheduler.Findings);
    }

    [Fact] public void Task27_EligibleAfterSkipButNeverDispatched_StillFailsR2()
    {
        var runs = 0;
        var r = RunWithObserver(WarmIdleDrive("task27-eligible-missed", 6), m =>
        {
            m.OnInstruction(0x0E0806, x => PokeTask27Gate(x, x.Cycles < 4 * Second ? (ushort)0x1608 : (ushort)0x1101));
            m.OnInstruction(0x0E0814, x => x.Cpu.Jump(0x0E, 0x0844));
            m.OnInstruction(0x0E09A8, x => { if ((x.Cpu.R(10) >> 2) == 0x27) runs++; });
        });
        var scheduler = r.Check("scheduler");
        Assert.Equal(0, runs);
        Assert.Equal(CheckStatus.Fail, scheduler.Status);
        Assert.Contains(scheduler.Findings, f => f.Message.Contains("Q3:27h") && f.Message.Contains("becoming eligible"));
    }
}
