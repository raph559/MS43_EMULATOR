namespace Ms43Sim.Core;

/// <summary>
/// The MS43's AM29F400BB (512 KiB, bottom boot block, 16-bit mode), with its command set, so a run can erase and program
/// it as the boot block's flash routines do. Facts: the sector table, the command sequences, the status bits and the
/// typical times are the chip's datasheet's [ext]; that the board takes commands only through the CS1 window
/// (0x100000, ADDRSEL1 = 1008h) and not through CS0 is inferred from the boot code, which writes every command and
/// every word there and reads back through CS0 [inf].
/// <list type="bullet">
/// <item>Commands: AAh to word 555h, 55h to word 2AAh, then A0h (program one word), 80h AAh 55h + 30h at a sector
/// (sector erase; more sectors within 50 µs) or + 10h (chip erase), 90h (autoselect), F0h (reset). Only the low 11 bits
/// of a word address are decoded for a command cycle. A cycle that fits no sequence returns the chip to reading.</item>
/// <item>Programming only clears bits. A word that would need a 0 turned into a 1 never finishes: DQ5 rises, and the chip
/// stays in that state until a reset command (datasheet "Exceeded Timing Limits").</item>
/// <item>While a program or an erase runs, every read of the chip, instruction fetches included, returns the status
/// byte, not the array: DQ7 (the complement of the data's bit 7 while programming, 0 while erasing), DQ6 toggling at
/// each read, DQ5 (exceeded time), DQ3 (sector erase timer ended), DQ2 toggling on reads of a sector being erased.
/// The upper byte of a status read repeats the lower one [assumption].</item>
/// <item>A program or erase takes effect when it completes, at the typical time; a power loss before that leaves the
/// array as it was (a test that wants a half-erased sector fills it itself).</item>
/// </list>
/// </summary>
public sealed class FlashChip
{
    public const int Size = 0x80000;

    /// <summary>[ext] AM29F400B typical times at 24 MHz: a word program 12 µs, a sector erase 1.0 s, the sector erase window 50 µs.</summary>
    public const ulong ProgramCycles = 288, SectorEraseCycles = 24_000_000, EraseWindowCycles = 1_200;

    /// <summary>[ext] The bottom boot block sector table, as byte offsets: 16, 8, 8 and 32 KiB, then seven of 64 KiB.</summary>
    public static readonly int[] SectorStarts = { 0x00000, 0x04000, 0x06000, 0x08000, 0x10000, 0x20000, 0x30000, 0x40000, 0x50000, 0x60000, 0x70000 };

    enum State { Read, Unlocked1, Unlocked2, Setup80, Setup80Unlocked1, Setup80Unlocked2, ProgramSetup, Autoselect, Programming, EraseWindow, Erasing, Exceeded }

    readonly byte[] array;
    readonly Func<ulong> now;
    State state;
    bool erasePrefix;                 // the 80h prefix was given: the next AA/55 lead to an erase
    ulong doneAt;
    int programOffset;
    ushort programValue;
    readonly SortedSet<int> erasing = new();
    bool toggle, toggle2;

    public FlashChip(byte[] contents, Func<ulong> now)
    {
        if (contents.Length != Size)
            throw new ArgumentException($"The chip holds {Size} bytes.", nameof(contents));
        array = (byte[])contents.Clone();
        this.now = now;
    }

    /// <summary>Program and erase operations completed so far, and refused commands, for reports and tests.</summary>
    public int WordsProgrammed { get; private set; }
    public int SectorsErased { get; private set; }
    public int Exceeded { get; private set; }

    /// <summary>True while a program or erase runs (or failed and awaits a reset): the array cannot be read.</summary>
    public bool Busy
    {
        get
        {
            Settle();
            return state is State.Programming or State.EraseWindow or State.Erasing or State.Exceeded;
        }
    }

    /// <summary>The array as it is now: what a power loss at this moment would leave in the chip.</summary>
    public byte[] Contents()
    {
        Settle();
        return (byte[])array.Clone();
    }

    /// <summary>The array without completing anything or toggling a status bit (reports, hashes).</summary>
    public ushort PeekArray16(int offset) => (ushort)(array[offset] | (array[offset + 1] << 8));

    public static int SectorOf(int offset)
    {
        for (var i = SectorStarts.Length - 1; i >= 0; i--)
            if (offset >= SectorStarts[i])
                return i;
        return 0;
    }

    static int SectorEnd(int sector) => sector + 1 < SectorStarts.Length ? SectorStarts[sector + 1] : Size;

    public ushort Read16(int offset)
    {
        offset &= Size - 2;
        Settle();
        switch (state)
        {
            case State.Programming:
            case State.EraseWindow:
            case State.Erasing:
            case State.Exceeded:
                var s = Status(offset);
                return (ushort)(s | (s << 8));
            case State.Autoselect:
                return (offset >> 1 & 0xFF) switch { 0 => 0x0001, 1 => 0x22AB, _ => 0x0000 };   // [ext] AMD, AM29F400BB word mode
            default:
                return PeekArray16(offset);
        }
    }

    public byte Read8(int offset)
    {
        var word = Read16(offset & ~1);
        return (byte)((offset & 1) == 0 ? word : word >> 8);
    }

    byte Status(int offset)
    {
        toggle = !toggle;
        byte s = toggle ? (byte)0x40 : (byte)0;
        switch (state)
        {
            case State.Programming:
            case State.Exceeded:
                s |= (byte)(~programValue & 0x80);
                if (state == State.Exceeded)
                    s |= 0x20;
                break;
            case State.EraseWindow:
            case State.Erasing:
                if (state == State.Erasing)
                    s |= 0x08;
                if (erasing.Contains(SectorOf(offset)))
                {
                    toggle2 = !toggle2;
                    if (toggle2)
                        s |= 0x04;
                }
                break;
        }
        return s;
    }

    /// <summary>One bus write cycle to the chip (through the window that reaches its /WE).</summary>
    public void Write16(int offset, ushort value)
    {
        offset &= Size - 2;
        Settle();
        var data = (byte)value;
        var cmd = offset >> 1 & 0x7FF;
        switch (state)
        {
            case State.Programming:
            case State.Erasing:
                return;                                     // [ext] ignored while the embedded algorithm runs
            case State.EraseWindow:
                if (data == 0x30)
                {
                    erasing.Add(SectorOf(offset));
                    doneAt = now() + EraseWindowCycles;     // the window restarts
                }
                else
                {
                    erasing.Clear();                        // [ext] any other command in the window resets the chip
                    state = State.Read;
                }
                return;
            case State.Exceeded:
            case State.Autoselect:
                if (data == 0xF0)
                    state = State.Read;
                return;
        }
        if (data == 0xF0 && state != State.ProgramSetup)
        {
            state = State.Read;
            erasePrefix = false;
            return;
        }
        switch (state)
        {
            case State.Read when cmd == 0x555 && data == 0xAA:
                state = State.Unlocked1;
                break;
            case State.Unlocked1 when cmd == 0x2AA && data == 0x55:
                state = erasePrefix ? State.Setup80Unlocked2 : State.Unlocked2;
                break;
            case State.Unlocked2 when cmd == 0x555 && data == 0xA0:
                state = State.ProgramSetup;
                break;
            case State.Unlocked2 when cmd == 0x555 && data == 0x80:
                state = State.Setup80;
                erasePrefix = true;
                break;
            case State.Unlocked2 when cmd == 0x555 && data == 0x90:
                state = State.Autoselect;
                break;
            case State.Setup80 when cmd == 0x555 && data == 0xAA:
                state = State.Unlocked1;
                break;
            case State.Setup80Unlocked2 when data == 0x30:
                erasePrefix = false;
                erasing.Clear();
                erasing.Add(SectorOf(offset));
                state = State.EraseWindow;
                doneAt = now() + EraseWindowCycles;
                break;
            case State.Setup80Unlocked2 when cmd == 0x555 && data == 0x10:
                erasePrefix = false;
                erasing.Clear();
                for (var i = 0; i < SectorStarts.Length; i++)
                    erasing.Add(i);
                state = State.Erasing;
                doneAt = now() + SectorEraseCycles * (ulong)SectorStarts.Length;
                break;
            case State.ProgramSetup:
                programOffset = offset;
                programValue = value;
                var old = PeekArray16(offset);
                if ((ushort)(old & value) != value)
                {
                    state = State.Exceeded;                  // a 0 cannot become a 1: the chip times out
                    Exceeded++;
                }
                else
                {
                    state = State.Programming;
                    doneAt = now() + ProgramCycles;
                }
                break;
            default:
                state = State.Read;                          // [ext] a wrong cycle returns the chip to reading
                erasePrefix = false;
                break;
        }
    }

    /// <summary>Completes what is due by now.</summary>
    void Settle()
    {
        var t = now();
        if (state == State.Programming && t >= doneAt)
        {
            array[programOffset] = (byte)programValue;
            array[programOffset + 1] = (byte)(programValue >> 8);
            WordsProgrammed++;
            state = State.Read;
        }
        if (state == State.EraseWindow && t >= doneAt)
        {
            state = State.Erasing;
            doneAt += SectorEraseCycles * (ulong)erasing.Count;
        }
        if (state == State.Erasing && t >= doneAt)
        {
            foreach (var sector in erasing)
                Array.Fill(array, (byte)0xFF, SectorStarts[sector], SectorEnd(sector) - SectorStarts[sector]);
            SectorsErased += erasing.Count;
            erasing.Clear();
            state = State.Read;
        }
    }
}

/// <summary>The chip on the CS1 window: the window's offset into the chip is the address within the 512 KiB mirror.</summary>
sealed class FlashChipWindow(FlashChip chip, EventLog log) : IExternalDevice
{
    public string Name => "AM29F400BB (CS1)";

    public ushort Read16(uint address) => chip.Read16((int)(address & 0x7FFFF));

    public byte Read8(uint address) => chip.Read8((int)(address & 0x7FFFF));

    public void Write16(uint address, ushort value)
    {
        log.Add((c, pc) => new FlashWriteEvent(c, pc, address, value, false));
        chip.Write16((int)(address & 0x7FFFF), value);
    }

    public void Write8(uint address, byte value)
    {
        log.Add((c, pc) => new FlashWriteEvent(c, pc, address, value, true));
        chip.Write16((int)(address & 0x7FFFE), value);   // [assumption] a byte cycle in word mode is taken as its word
    }
}
