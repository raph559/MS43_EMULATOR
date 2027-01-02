namespace Ms43Sim.Core;

/// <summary>
/// The flash writes a car run makes that a real flash ignores (R4; plan 4 Task 13): lone byte writes,
/// with no AM29F400 unlock cycle around them, each from one place in the program — 0x4286C from
/// 0C:6CEE (R4, 95.8 a second) and, once per after-run, 0x4289A from 0E:257C and 0x42000 from 0E:28DC.
/// They are writes beyond the 8 KiB RAM window that land in the flash's address space (plan 2). And the
/// ambient pressure sensor's mark: the type the ECU found, which 0D:4146 programs three times into its own
/// boot block (03EEC to 03EF1) at the first key-off of its life. BMW's 430069 program does it, MS43X001 lost
/// the call, and firmware 0.6.5 on has it back. A bin that never ran in an ECU has the place erased. Any
/// other flash write stays "not modelled".
/// </summary>
public static class BenignAccesses
{
    static readonly (uint Address, uint Pc)[] FlashByteWrites = { (0x4286C, 0x0C6CEE), (0x4289A, 0x0E257C), (0x42000, 0x0E28DC) };

    public static bool IsBenignFlashWrite(FlashWriteEvent write) =>
        write.IsByte && FlashByteWrites.Contains((write.Address, write.Pc));

    /// <summary>The boot block's routine that programs flash words (00:1C04 to 00:1D55) runs from RAM: 00:17E0 copies it there.</summary>
    const uint Routine = 0xF980;
    const int RoutineInFlash = 0x1C04, RoutineBytes = 0x152;

    /// <summary>The unlock and program commands, and the mark's three words, through the CS1 window.</summary>
    static readonly uint[] SensorMark = { 0x105554, 0x10AAAA, 0x103EEC, 0x103EEE, 0x103EF0 };

    /// <summary>A write of the ambient pressure sensor's mark: at its own addresses, from the boot block's routine.</summary>
    public static bool IsSensorMarkWrite(AccessRecord access) =>
        access is { Area: AccessArea.ChipSelect1, Kind: AccessKind.Write } && SensorMark.Contains(access.Address)
        && access.FirstPc is >= Routine and < Routine + RoutineBytes;

    /// <summary>Whether the code entered at <paramref name="pc"/> in RAM is, byte for byte, the boot block's own routine.</summary>
    public static bool IsBootBlockRoutine(Machine machine, uint pc)
    {
        if (pc != Routine)
            return false;
        for (var i = 0; i < RoutineBytes; i += 2)
            if (machine.Bus.Peek16(Routine + (uint)i) != machine.Image.Image.Read16(RoutineInFlash + i))
                return false;
        return true;
    }
}
