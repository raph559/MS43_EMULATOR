using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using Xunit.Abstractions;

namespace Ms43Sim.Tests.Boot;

/// <summary>
/// Whether an ECU left in its boot block by a cut calibration write still answers the DS2 requests a flasher starts
/// with, at 9,600 baud 8E1 to address 12h: identify (0D), a memory read (06) and the seed request (90). The same requests go to a complete image for comparison.
/// </summary>
public class BootLoopDs2Tests(ITestOutputHelper output)
{
    const string Head = "drive bootds2\nstart blank\nset coolant=20 oil=20 intake=20 ambient=20 clock=60\n";

    // Key on, no crank: a boot-loop ECU never starts the engine anyway.
    // MS4x's opening, in its order: identify, then the 8-byte hardware ID at the address identify gives (bytes 57-59
    // of the reply: 00 3F E8, in the boot block), then the seed request, again after a wait.
    const string Body = "3 on\nkline send 0D\n1 on\nkline send 06 00 00 3F E8 08\n1 on\nkline send 90 42 4D 57 01\n5 on\n"
        + "kline send 90 42 4D 57 01\n1 on\nkline send 00\n1 on\n";

    static FlashedImage CalibrationCutAtHalf()
    {
        var b = FlashImageBuilder.AsFlashedFull(FirmwareImage.FromBytes(TestBins.CarBytes)).Image.ToArray();
        Array.Fill(b, (byte)0xFF, 0x78000, 0x80000 - 0x78000);
        return FlashImageBuilder.Raw(FirmwareImage.FromBytes(b));
    }

    IReadOnlyList<KLineExchange> Run(string name, FlashedImage image)
    {
        var r = DriveRun.Run(image, DriveParser.Parse(Head + Body));
        foreach (var e in r.KLine)
            output.WriteLine($"{name}: {Hex(e.Request)} @ {e.Baud} → {e.Outcome}: {(e.Reply is null ? "-" : Hex(e.Reply))}"
                + (e.Partial.Count > 0 ? $" (partial {Hex(e.Partial)})" : ""));
        return r.KLine.ToList();
    }

    static string Hex(IEnumerable<byte> bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

    [Fact]
    public void TheBootLoop_AnswersIdentify_AsTheProgramDoes()
    {
        var intact = Run("as flashed", TestImages.Car);
        var cut = Run("calibration cut at 50 %", CalibrationCutAtHalf());
        Assert.All(intact.Concat(cut), e => Assert.Equal(KLineOutcome.Replied, e.Outcome));
        // Identify: same length, and bytes 57-59 name the hardware ID at 00 3F E8, in the boot block, in both.
        Assert.Equal(intact[0].Reply!.Count, cut[0].Reply!.Count);
        Assert.Equal(new byte[] { 0x00, 0x3F, 0xE8 }, cut[0].Reply!.Skip(57).Take(3));
        // The hardware ID read there is the same 8 characters.
        Assert.Equal(intact[1].Reply, cut[1].Reply);
        Assert.Equal((byte)0xA0, cut[1].Reply![2]);
        // The seed request: busy at first, then the same seed as the program gives.
        Assert.Equal(new byte[] { 0x12, 0x04, 0xA1, 0xB7 }, cut[2].Reply);
        Assert.True(cut[3].Reply!.Count > 5);
        Assert.Equal(intact[3].Reply, cut[3].Reply);
    }
}
