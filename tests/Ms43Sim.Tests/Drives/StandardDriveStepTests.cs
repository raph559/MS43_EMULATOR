using Ms43Sim.Core;
using Ms43Sim.Tests.Support;

namespace Ms43Sim.Tests.Drives;

/// <summary>
/// The standard drives never step a running engine's speed up sharply. A step that lands just before the crank wheel's
/// missing teeth hides the gap, and the firmware reports the crank sensor (P0335) on any image, the unpatched MS43X001
/// included. Measured on the emulator: no fault up to 1.5 times the speed, the first ones at 1.6 times.
/// </summary>
public class StandardDriveStepTests
{
    const double WarmIdleRpm = 700;   // the release's warm idle target; the car file idles at 900
    const double MostStep = 1.4;

    public static IEnumerable<object[]> Names => StandardDrives.All.Select(name => new object[] { name });

    [Theory, MemberData(nameof(Names))]
    public void ARunningEngine_IsNeverSteppedUpSharply(string name)
    {
        var drive = StandardDrives.Load(name);
        var start = 0.0;
        for (var i = 1; i < drive.Segments.Count; i++)
        {
            start += drive.Segments[i - 1].Seconds;
            if (drive.Segments[i].Mode != DriveMode.Drive)
                continue;
            var before = Rpm(drive, start - 1e-6);
            var after = Rpm(drive, start + 1e-6);
            Assert.True(after <= before * MostStep,
                $"{name}.drive line {drive.Segments[i].Line} steps from {before:F0} to {after:F0} rpm: ramp it");
        }
    }

    /// <summary>The speed the drive sets, or the warm idle where the engine runs on its own.</summary>
    static double Rpm(Drive drive, double seconds) =>
        DriveTimeline.At(drive, seconds).Values.TryGetValue("rpm", out var rpm) ? rpm : WarmIdleRpm;
}
