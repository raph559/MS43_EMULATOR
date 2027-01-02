using Ms43Sim.Core;

namespace Ms43Sim.Tests.Checks;

/// <summary>What the coverage declares benign, and only that (R4, R14; plan 4 Task 13).</summary>
public class CoverageRulesTests
{
    [Theory]
    [InlineData(0x4286Cu, 0x0C6CEEu, true, true)]                               // R4: 95.8 a second
    [InlineData(0x4289Au, 0x0E257Cu, true, true)]                               // once per after-run
    [InlineData(0x42000u, 0x0E28DCu, true, true)]                               // once per after-run
    [InlineData(0x4286Cu, 0x0E257Cu, true, false)]                              // the address from other code
    [InlineData(0x4286Cu, 0x0C6CEEu, false, false)]                             // a word write
    [InlineData(0x40000u, 0x0C6CEEu, true, false)]                              // another address
    public void OnlyTheCarsOwnLoneFlashByteWrites_AreBenign(uint address, uint pc, bool isByte, bool benign) =>
        Assert.Equal(benign, BenignAccesses.IsBenignFlashWrite(new FlashWriteEvent(0, pc, address, 0x5F, isByte)));

    [Theory]
    [InlineData(AccessArea.ChipSelect1, 0x103EECu, AccessKind.Write, 0x00FA38u, true)]
    [InlineData(AccessArea.ChipSelect1, 0x103EF0u, AccessKind.Write, 0x00FA38u, true)]
    [InlineData(AccessArea.ChipSelect1, 0x105554u, AccessKind.Write, 0x00F9EEu, true)]
    [InlineData(AccessArea.ChipSelect1, 0x10AAAAu, AccessKind.Write, 0x00F9E6u, true)]
    [InlineData(AccessArea.ChipSelect1, 0x103EF2u, AccessKind.Write, 0x00FA38u, false)]     // the next word
    [InlineData(AccessArea.ChipSelect1, 0x103EECu, AccessKind.Read, 0x00FA38u, false)]
    [InlineData(AccessArea.ChipSelect1, 0x103EECu, AccessKind.Write, 0x0D4204u, false)]     // from other code
    [InlineData(AccessArea.ChipSelect3, 0x103EECu, AccessKind.Write, 0x00FA38u, false)]
    public void OnlyTheBootBlocksOwnRoutine_MayMarkThePressureSensor(AccessArea area, uint address, AccessKind kind, uint pc, bool benign) =>
        Assert.Equal(benign, BenignAccesses.IsSensorMarkWrite(new AccessRecord(area, address, "", kind, 1, 0, pc)));

    /// <summary>The routine in RAM is judged by its bytes: one that differs is a finding again.</summary>
    [Fact] public void TheBootBlocksRoutineInRam_IsKnownByItsBytes()
    {
        var bytes = new byte[FirmwareImage.Size];
        for (var i = 0; i < 0x152; i++) bytes[0x1C04 + i] = (byte)(i * 7 + 3);
        var m = Machine.Create(FlashImageBuilder.Raw(FirmwareImage.FromBytes(bytes)));
        m.PowerOn();
        Assert.False(BenignAccesses.IsBootBlockRoutine(m, 0xF980));
        for (var i = 0; i < 0x152; i += 2) m.Bus.Poke16(0xF980 + (uint)i, (ushort)(bytes[0x1C04 + i] | bytes[0x1C05 + i] << 8));
        Assert.True(BenignAccesses.IsBootBlockRoutine(m, 0xF980));
        Assert.False(BenignAccesses.IsBootBlockRoutine(m, 0xF982));
        m.Bus.Poke16(0xFAD0, (ushort)(m.Bus.Peek16(0xFAD0) ^ 1));
        Assert.False(BenignAccesses.IsBootBlockRoutine(m, 0xF980));
    }

    static FaultEntry Entry(int path, int type, bool stored) =>
        new(path, 0x12, "cam_ex", 0, type, "P0365", stored, false, false, false, false, false, 1, 0, Array.Empty<byte>());

    [Fact] public void TheExhaustCamsNoSignal_IsExplainedOnlyDetectedAndAbove6000Rpm()
    {
        Assert.NotNull(FaultMemory.ExplanationAtSpeed(Entry(3, 2, stored: false), maxRpm: 6900));
        Assert.Null(FaultMemory.ExplanationAtSpeed(Entry(3, 2, stored: true), maxRpm: 6900));     // stored: never explained
        Assert.Null(FaultMemory.ExplanationAtSpeed(Entry(3, 2, stored: false), maxRpm: 5900));    // the cycle never reached 6,000
        Assert.Null(FaultMemory.ExplanationAtSpeed(Entry(3, 3, stored: false), maxRpm: 6900));    // another type
        Assert.Null(FaultMemory.ExplanationAtSpeed(Entry(2, 2, stored: false), maxRpm: 6900));    // another path
    }
}
