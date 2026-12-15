using System.Buffers.Binary;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;

namespace Ms43Sim.Tests.LiveTuning;

public sealed class Fw04FactAttribute : FactAttribute
{
    public Fw04FactAttribute() => Skip = OverlayFw04Tests.SkipReason;
}

public sealed class Fw04TheoryAttribute : TheoryAttribute
{
    public Fw04TheoryAttribute() => Skip = OverlayFw04Tests.SkipReason;
}

/// <summary>
/// Firmware 0.4 (LTOV 11.1): reclaims 368 B of unused 16 KiB second-CAN RAM on 8 KiB ECUs into one contiguous
/// Pool A block (041B90..041F9B, 1,036 B) plus Pool B (00E6E0..00E7C3, 228 B; 1,264 B total), expands W_BITMAP to
/// 24 B at 00E7AC..00E7C3, moves CRC-32 tables to 0A:DD70, and adds 4-tier sparse VE zones (IDs 151..182).
/// </summary>
public sealed class OverlayFw04Tests
{
    const int PoolA = 0x1B90;

    private static string? Donor => Environment.GetEnvironmentVariable("MS43_X001_BIN");
    private static string? Overlay => Environment.GetEnvironmentVariable("MS43_FW04_BIN");
    internal static string? SkipReason => string.IsNullOrEmpty(Donor) || string.IsNullOrEmpty(Overlay)
        ? "Set MS43_X001_BIN and MS43_FW04_BIN to run the firmware 0.4 tests." : null;

    private static byte[] Original() => File.ReadAllBytes(Donor
        ?? throw new InvalidOperationException("Set MS43_X001_BIN to the original donor."));
    private static byte[] Image() => File.ReadAllBytes(Overlay
        ?? throw new InvalidOperationException("Set MS43_FW04_BIN to the firmware 0.4 build."));

    private static int HkAddress(byte[] image) =>
        0xC0000 | BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x6E3E2));

    private static Machine StartFw04(params (int At, byte[] Code)[] scratch)
    {
        var image = Image();
        foreach (var (at, code) in scratch) code.CopyTo(image, at);
        var machine = V10Fixture.Boot(image, HkAddress(image));
        Accept(Command(machine, Open()));
        return machine;
    }

    private static ushort ReadVe(Machine m, int selector, int row = 2, int column = 3, ushort fraction = 0)
    {
        m.Bus.Poke16(0xE31C, (ushort)selector);
        m.Bus.Poke16(0xFB6A, (ushort)(row << 8));
        m.Bus.Poke16(0xFB6C, (ushort)(16 << 8 | column));
        m.Bus.Poke16(0xE390, fraction);
        m.Bus.Poke16(0xE392, fraction);
        m.Cpu.SetR(0, 0xF780);
        m.Cpu.Jump(0x0B, 0xB9DA);
        m.Run(100_000, x => x.Cpu.Address == 0xBBA4C);
        Assert.Equal(0xBBA4Cu, m.Cpu.Address);
        Assert.Equal(0xF780, m.Cpu.R(0));
        return m.Cpu.R(4);
    }

    private static void Accept(byte[] result) =>
        Assert.True(result[0] == 0xA0, Convert.ToHexString(result));

    private static void Write(Machine m, byte id, byte[] map)
    {
        for (int i = 0; i < map.Length; i += 64)
            Accept(Mutate(m, [0x6D, 2, id, (byte)(i >> 8), (byte)i, .. map.AsSpan(i, Math.Min(64, map.Length - i))]));
    }

    [Fw04Fact]
    public void HeaderIsMinorOneWithMagicC0DCAndTheFullBudget()
    {
        var original = Original();
        var image = Image();
        Assert.Equal("MS43X001 live overlay V11.1", ProgramIdentity.Name(TestImages.AsFlashed(image).Image));
        Assert.Equal(0x010B, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B548)));
        Assert.Equal(183, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B550)));
        Assert.Equal(0xC0DC, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B552)));
        Assert.Equal(original[0x7EE20..0x7FE20], image[0x7EE20..0x7FE20]);
        Assert.All(original[0x2DD70..0x2E5F0], b => Assert.Equal(0xFF, b));
        Assert.NotEqual(original[0x2DD70..0x2E5F0], image[0x2DD70..0x2E5F0]);
        Assert.Equal(1264, Free(StartFw04()));
    }

    [Fw04Fact]
    public void Ve7AndVe8AreLiveTogetherSideBySide()
    {
        var ve7 = new byte[512]; new Random(7).NextBytes(ve7);
        var ve8 = new byte[512]; new Random(8).NextBytes(ve8);
        var reference = Original();
        ve7.CopyTo(reference, 0x7EE20 + 6 * 512);
        ve8.CopyTo(reference, 0x7EE20 + 7 * 512);
        var stock = V10Fixture.Boot(reference, 0);
        var m = StartFw04();
        Accept(Mutate(m, Load(149, 0)));
        Accept(Mutate(m, Load(150, 512)));
        Write(m, 149, ve7);
        Write(m, 150, ve8);
        Accept(Mutate(m, LiveOverlay.On(149, LiveOverlay.Crc32(ve7))));
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(ve8))));
        Assert.Equal(ve7, m.Bus.ExternalRam[PoolA..(PoolA + 512)]);
        Assert.Equal(ve8, m.Bus.ExternalRam[(PoolA + 512)..(PoolA + 1024)]);
        Assert.Equal(1264 - 1024, Free(m));
        foreach (var selector in new[] { 0x600, 0x680, 0x6FF, 0x700, 0x740, 0x780, 0x7FF, 0x800, 0x9FF })
        {
            Assert.Equal(ReadVe(stock, selector, 0, 0), ReadVe(m, selector, 0, 0));
            Assert.Equal(ReadVe(stock, selector, 7, 11, 0x807F), ReadVe(m, selector, 7, 11, 0x807F));
            Assert.Equal(ReadVe(stock, selector, 15, 15), ReadVe(m, selector, 15, 15));
        }
        Accept(Mutate(m, LiveOverlay.Revert()));
        var flashed = V10Fixture.Boot(Original(), 0);
        Assert.Equal(ReadVe(flashed, 0x780, 7, 11), ReadVe(m, 0x780, 7, 11));
    }

    [Fw04Theory]
    [InlineData(0, true)]
    [InlineData(520, true)]     // ends at 1032, inside the block's 1036
    [InlineData(524, false)]    // not eight-byte aligned
    [InlineData(528, false)]    // ends at 1040, past the block
    [InlineData(1040, false)]   // pool B holds 228 bytes
    public void A512ByteMapMustLieWhollyInOnePool(int offset, bool accepted)
    {
        var m = StartFw04();
        var reply = Mutate(m, Load(150, offset));
        Assert.Equal(accepted, reply[0] == 0xA0);
    }

    [Fw04Fact]
    public void PoolBStillTakesItsMapsAndTheOverflowRecords()
    {
        var m = StartFw04();
        var offset = 1040;
        foreach (var id in new[] { 138, 140, 141, 142, 124 })
        {
            Accept(Mutate(m, Load(id, offset)));
            offset += 8;
        }
        Accept(Mutate(m, Load(149, 0, 40)));      // extra record: the index takes Pool B's last 24 bytes
        Accept(Mutate(m, Load(150, 512, 42)));    // Pool A never collides with the Pool B index
        var map = Original().AsSpan(0x7FC20, 512).ToArray();
        map[2] ^= 0x5A;
        Write(m, 150, map);
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(map))));
        var stock = Original(); map.CopyTo(stock, 0x7FC20);
        Assert.Equal(ReadVe(V10Fixture.Boot(stock, 0), 0x800, 0, 1), ReadVe(m, 0x800, 0, 1));
    }

    private static ushort ByteMapStub1(byte[] image) =>
        BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x2C3A6)); // CALLS 0Ch, e_map1 at 0x2C3A4

    private static ushort FeatureAddress(byte[] image)
    {
        var stub = 0x40000 + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x3FCF4)); // CALLS 0Ch, feature_lc_config
        for (var i = 0; i < 28; i++)
            if (image[stub + i] == 0xCA && image[stub + i + 1] == 0x00)
                return BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(stub + i + 2));
        throw new InvalidOperationException("Could not locate feature_address call inside feature_lc_config.");
    }

    private static uint ZoneInterpolateCall(byte[] image)
    {
        var codeStart = 0x40000 + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B54A));
        var codeEnd = 0x40000 + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B54C));
        uint? found = null;
        for (var i = codeStart; i <= codeEnd - 4; i++)
        {
            if (image[i] == 0xDA && image[i + 1] == 0x0D && image[i + 2] == 0x80 && image[i + 3] == 0x01)
            {
                if (found is not null) throw new InvalidOperationException("Multiple CALLS 0Dh, 0180h sites in overlay.");
                found = 0x80000u + (uint)i;
            }
        }
        return found ?? throw new InvalidOperationException("Could not locate vz_interpolate call site.");
    }

    private static Machine WithIdleIgnitionOn(int offset, params (int At, byte[] Code)[] scratch)
    {
        var m = StartFw04(scratch);
        Accept(Mutate(m, Load(1, offset)));                                   // ip_iga_ron98_is__n__maf, 36 u8 bytes
        Accept(Mutate(m, LiveOverlay.On(1, LiveOverlay.Crc32(Original().AsSpan(0x775D4, 36).ToArray()))));
        return m;
    }

    [Fw04Theory]
    [InlineData(40, 0x1BB8)]
    [InlineData(1000, 0x1F78)]
    public void AByteMapStubPointsTheReaderAtItsCopy(int offset, int expected)
    {
        var stub = ByteMapStub1(Image());
        var m = WithIdleIgnitionOn(offset, (0x41040, [0xDA, 0x0C, (byte)stub, (byte)(stub >> 8)]));
        var seen = new List<(ushort R12, ushort R13)>();
        m.OnInstruction(0xD029A, x => seen.Add((x.Cpu.R(12), x.Cpu.R(13))));
        m.Cpu.SetR(0, 0xF780); m.Cpu.SetR(12, 0x35D4); m.Cpu.SetR(13, 0x1D);
        m.Cpu.Jump(0x0C, 0x1040); m.Run(200_000, x => x.Cpu.Address == 0xC1044);
        Assert.Equal(0xC1044u, m.Cpu.Address);
        Assert.Contains(((ushort)expected, (ushort)0x10), seen);
    }

    [Fw04Fact]
    public void ASettingsGroupAtTheBlocksEndIsReadFromItsCopy()
    {
        var image = Image();
        var group = image.AsSpan(0x71350, 8).ToArray();                                  // 138, pops defaults
        var at = FeatureAddress(image);
        var m = StartFw04((0x41050, [0xCA, 0x00, (byte)at, (byte)(at >> 8)]));
        Accept(Mutate(m, Load(138, 1024)));
        Accept(Mutate(m, [0x6D, 2, 138, 0, 0, .. group]));
        Accept(Mutate(m, LiveOverlay.On(138, LiveOverlay.Crc32(group))));
        m.Cpu.SetR(0, 0xF780); m.Cpu.SetR(2, 138); m.Cpu.SetR(3, 0);
        m.Cpu.Jump(0x0C, 0x1050); m.Run(200_000, x => x.Cpu.Address == 0xC1054);
        Assert.Equal(0xC1054u, m.Cpu.Address);
        Assert.Equal(0x10, m.Cpu.R(4));
        Assert.Equal(PoolA + 1024, m.Cpu.R(3));
    }

    [Fw04Theory]
    [InlineData(40, 0x1BB8)]
    [InlineData(1000, 0x1F78)]
    public void TheWatchFollowsACopyInEitherEndOfPoolA(int offset, int expected)
    {
        var m = StartFw04();
        m.Bus.Poke16(0xE2A6, 100);
        Watch(m, 0x775D4);
        Accept(Mutate(m, Load(1, offset)));
        Housekeeping(m, 101);
        Assert.Equal(0x10, m.Bus.Peek16(APage));
        Assert.Equal(expected, m.Bus.Peek16(AOff));
    }

    [Fw04Fact]
    public void ThreeIgnitionMapsFitTheOneBlock()
    {
        var m = StartFw04();
        var offset = 0;
        foreach (var id in new[] { 0, 42, 44 })
        {
            Accept(Mutate(m, Load(id, offset)));
            offset += 320;
        }
        Assert.Equal(1264 - 960, Free(m));
        Assert.NotEqual(0xA0, Mutate(m, Load(149, 960))[0]);
    }

    // ---- 4-tier multi-size VE zones: 2, 4, 6, 8 edited 4x4 squares = 80, 144, 208, 272 bytes (IDs 151..182).

    static byte ZoneId(int veNumber, int slots = 8) => (byte)(151 + 4 * (veNumber - 1) + (slots / 2 - 1));

    static byte[] Zone(byte[] ve, IReadOnlyList<int> squares, int slots = 8)
    {
        var indexAt = slots * 32;
        var raw = new byte[indexAt + 16];
        raw.AsSpan(indexAt).Fill(0xFF);
        for (var slot = 0; slot < squares.Count; slot++)
        {
            var square = squares[slot];
            raw[indexAt + square] = (byte)slot;
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var cell = ((square >> 2) * 4 + r) * 16 + (square & 3) * 4 + c;
                raw[slot * 32 + (r * 4 + c) * 2] = ve[2 * cell];
                raw[slot * 32 + (r * 4 + c) * 2 + 1] = ve[2 * cell + 1];
            }
        }
        return raw;
    }

    static byte[] Edited(int number, IReadOnlyList<int> squares, int seed)
    {
        var ve = Original().AsSpan(0x7EE20 + 512 * (number - 1), 512).ToArray();
        var random = new Random(seed);
        foreach (var square in squares)
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var cell = ((square >> 2) * 4 + r) * 16 + (square & 3) * 4 + c;
                BinaryPrimitives.WriteUInt16LittleEndian(ve.AsSpan(2 * cell), (ushort)random.Next(0, 0x1200));
            }
        return ve;
    }

    static void LoadZone(Machine m, int number, byte[] raw, int slots = 8, int offset = 0, byte extraSlot = 255)
    {
        var id = ZoneId(number, slots);
        Accept(Mutate(m, Load(id, offset, extraSlot)));
        Write(m, id, raw);
        Accept(Mutate(m, LiveOverlay.On(id, LiveOverlay.Crc32(raw))));
    }

    static IEnumerable<(int Selector, int Row, int Column, ushort Fraction)> Reads()
    {
        foreach (var selector in new[] { 0x600, 0x680, 0x700, 0x740, 0x780, 0x7FF, 0x800, 0x9FF, 0 })
        foreach (var (row, column) in new[] { (0, 0), (3, 3), (3, 4), (4, 3), (7, 11), (11, 7), (12, 12), (14, 15), (15, 14), (15, 15) })
        foreach (var fraction in new ushort[] { 0, 0x807F, 0xFFFF })
            if (fraction == 0 || (row < 15 && column < 15))
                yield return (selector, row, column, fraction);
    }

    [Fw04Theory]
    [InlineData(8, 2, 0, new[] { 0 }, 1)]
    [InlineData(8, 4, 144, new[] { 5, 6, 9, 10 }, 3)]
    [InlineData(7, 6, 1040, new[] { 3, 7, 11, 15, 12, 13 }, 6)]
    [InlineData(8, 2, 1040, new[] { 15 }, 2)]
    [InlineData(1, 4, 1040, new[] { 1, 4 }, 5)]
    [InlineData(7, 8, 504, new[] { 3, 7, 11, 15, 12, 13, 14, 0 }, 4)]
    public void AZoneReadsExactlyAsTheSameEditFlashed(int number, int slots, int offset, int[] squares, int seed)
    {
        var ve = Edited(number, squares, seed);
        var reference = Original();
        ve.CopyTo(reference, 0x7EE20 + 512 * (number - 1));
        var stock = V10Fixture.Boot(reference, 0);
        var m = StartFw04();
        var zoneBytes = slots * 32 + 16;
        LoadZone(m, number, Zone(ve, squares, slots), slots, offset);
        Assert.Equal(1264 - zoneBytes, Free(m));
        foreach (var (selector, row, column, fraction) in Reads())
            Assert.True(ReadVe(stock, selector, row, column, fraction) == ReadVe(m, selector, row, column, fraction),
                $"selector {selector:X}, cell {row},{column}, fraction {fraction:X}");
    }

    [Fw04Fact]
    public void LargerZoneTierWinsOverSmallerAndFullWinsOverAll()
    {
        var ve2 = Edited(8, new[] { 5 }, 11);
        var ve4 = Edited(8, new[] { 5 }, 12);
        var ve6 = Edited(8, new[] { 5 }, 13);
        var ve8 = Edited(8, new[] { 5 }, 14);
        var veFull = Edited(8, new[] { 5 }, 15);
        ushort Cell(byte[] ve) => BinaryPrimitives.ReadUInt16LittleEndian(ve.AsSpan(2 * (5 * 16 + 5)));
        var m = StartFw04();
        var flash = ReadVe(m, 0x800, 5, 5);
        Accept(Mutate(m, Load(150, 0))); Write(m, 150, veFull);
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(veFull))));
        LoadZone(m, 8, Zone(ve8, new[] { 5 }, 8), 8, 512);
        LoadZone(m, 8, Zone(ve6, new[] { 5 }, 6), 6, 784);
        LoadZone(m, 8, Zone(ve2, new[] { 5 }, 2), 2, 1040);
        LoadZone(m, 8, Zone(ve4, new[] { 5 }, 4), 4, 1120);
        Assert.Equal(48, Free(m));
        Assert.Equal(Cell(veFull), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, 150]));
        Assert.Equal(Cell(ve8), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, ZoneId(8, 8)]));
        Assert.Equal(Cell(ve6), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, ZoneId(8, 6)]));
        Assert.Equal(Cell(ve4), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, ZoneId(8, 4)]));
        Assert.Equal(Cell(ve2), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, ZoneId(8, 2)]));
        Assert.Equal(flash, ReadVe(m, 0x800, 5, 5));
    }

    [Fw04Fact]
    public void AnOutOfRangeZoneSlotFallsBackToFlash()
    {
        var ve = Edited(8, new[] { 5 }, 29);
        var m = StartFw04();
        var flash = ReadVe(m, 0x800, 1, 1);
        var raw = Zone(ve, new[] { 5 }, 2);
        raw[64] = 2;
        LoadZone(m, 8, raw, 2, 0);
        Assert.Equal(flash, ReadVe(m, 0x800, 1, 1));
        Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(ve.AsSpan(2 * (5 * 16 + 5))), ReadVe(m, 0x800, 5, 5));
    }

    [Fw04Fact]
    public void FiveZonedVesAndTwoFullPlusOneZoneFitWithoutOverflow()
    {
        var m = StartFw04();
        var reference = Original();
        var zones = new[]
        {
            (Ve: 1, Slots: 8, Offset: 0, Squares: new[] { 0, 1, 2, 3, 4, 5, 6, 7 }),
            (Ve: 2, Slots: 8, Offset: 272, Squares: new[] { 8, 9, 10, 11, 12, 13, 14, 15 }),
            (Ve: 3, Slots: 8, Offset: 544, Squares: new[] { 0, 5, 10, 15, 3, 6, 9, 12 }),
            (Ve: 4, Slots: 6, Offset: 816, Squares: new[] { 1, 2, 4, 8, 11, 14 }),
            (Ve: 5, Slots: 6, Offset: 1040, Squares: new[] { 0, 4, 8, 12, 13, 15 }),
        };
        foreach (var z in zones)
        {
            var ve = Edited(z.Ve, z.Squares, 100 + z.Ve);
            ve.CopyTo(reference, 0x7EE20 + 512 * (z.Ve - 1));
            LoadZone(m, z.Ve, Zone(ve, z.Squares, z.Slots), z.Slots, z.Offset);
        }
        Assert.Equal(32, Free(m));
        var stock = V10Fixture.Boot(reference, 0);
        foreach (var selector in new[] { 0x100, 0x200, 0x300, 0x400, 0x500 })
            foreach (var (row, col) in new[] { (1, 1), (5, 5), (10, 10), (14, 14) })
                Assert.Equal(ReadVe(stock, selector, row, col), ReadVe(m, selector, row, col));

        var m2 = StartFw04();
        var ref2 = Original();
        var ve7 = Edited(7, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, 207);
        var ve8 = Edited(8, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, 208);
        var ve1 = Edited(1, new[] { 2, 5, 7, 9, 11, 13 }, 201);
        ve7.CopyTo(ref2, 0x7EE20 + 6 * 512);
        ve8.CopyTo(ref2, 0x7EE20 + 7 * 512);
        ve1.CopyTo(ref2, 0x7EE20);
        Accept(Mutate(m2, Load(149, 0))); Write(m2, 149, ve7);
        Accept(Mutate(m2, LiveOverlay.On(149, LiveOverlay.Crc32(ve7))));
        Accept(Mutate(m2, Load(150, 512))); Write(m2, 150, ve8);
        Accept(Mutate(m2, LiveOverlay.On(150, LiveOverlay.Crc32(ve8))));
        LoadZone(m2, 1, Zone(ve1, new[] { 2, 5, 7, 9, 11, 13 }, 6), 6, 1040);
        Assert.Equal(32, Free(m2));
        var stock2 = V10Fixture.Boot(ref2, 0);
        foreach (var selector in new[] { 0x100, 0x700, 0x800 })
            foreach (var (row, col) in new[] { (2, 10), (5, 5), (9, 6), (13, 6) })
                Assert.Equal(ReadVe(stock2, selector, row, col), ReadVe(m2, selector, row, col));
    }

    [Fw04Fact]
    public void AllEightVesFitSimultaneouslyInFourSquareZonesWithOverflowBitmap()
    {
        var m = StartFw04();
        var reference = Original();
        var slots = new[]
        {
            (Ve: 1, Offset: 0, Extra: (byte)255),
            (Ve: 2, Offset: 144, Extra: (byte)255),
            (Ve: 3, Offset: 288, Extra: (byte)255),
            (Ve: 4, Offset: 432, Extra: (byte)255),
            (Ve: 5, Offset: 576, Extra: (byte)255),
            (Ve: 6, Offset: 720, Extra: (byte)36),
            (Ve: 7, Offset: 864, Extra: (byte)38),
            (Ve: 8, Offset: 1040, Extra: (byte)40),
        };
        foreach (var entry in slots)
        {
            var squares = new[] { entry.Ve - 1, (entry.Ve + 3) % 16, (entry.Ve + 7) % 16, 15 };
            var ve = Edited(entry.Ve, squares, 300 + entry.Ve);
            ve.CopyTo(reference, 0x7EE20 + 512 * (entry.Ve - 1));
            LoadZone(m, entry.Ve, Zone(ve, squares, 4), 4, entry.Offset, entry.Extra);
        }
        Assert.Equal(1264 - 8 * 144 - 3 * 8 - 24, Free(m));
        var stock = V10Fixture.Boot(reference, 0);
        foreach (var selector in new[] { 0x100, 0x200, 0x300, 0x400, 0x500, 0x600, 0x700, 0x800 })
            foreach (var (row, col) in new[] { (0, 0), (5, 5), (10, 10), (15, 15) })
                Assert.Equal(ReadVe(stock, selector, row, col), ReadVe(m, selector, row, col));
    }

    [Fw04Fact]
    public void TheFullCopyWinsOverAZoneAndOffFallsBackInOrder()
    {
        var zoneVe = Edited(8, new[] { 5 }, 11);
        var fullVe = Edited(8, new[] { 5 }, 12);
        var m = StartFw04();
        var flash = ReadVe(m, 0x800, 5, 5);
        LoadZone(m, 8, Zone(zoneVe, new[] { 5 }), offset: 512);
        var zoneValue = BinaryPrimitives.ReadUInt16LittleEndian(zoneVe.AsSpan(2 * (5 * 16 + 5)));
        Assert.Equal(zoneValue, ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, Load(150, 0)));
        Write(m, 150, fullVe);
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(fullVe))));
        Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(fullVe.AsSpan(2 * (5 * 16 + 5))), ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, 150]));
        Assert.Equal(zoneValue, ReadVe(m, 0x800, 5, 5));
        Accept(Mutate(m, [0x6D, 4, ZoneId(8, 8)]));
        Assert.Equal(flash, ReadVe(m, 0x800, 5, 5));
    }

    [Fw04Fact]
    public void TheWatchCountsZoneReads()
    {
        var ve = Edited(8, new[] { 0 }, 21);
        var m = StartFw04();
        Accept(Watch(m, 0x7FC20));
        LoadZone(m, 8, Zone(ve, new[] { 0 }));
        var before = Byte(m, Count);
        ReadVe(m, 0x800, 2, 3);
        Assert.Equal((byte)(before + 1), Byte(m, Count));
        Assert.Equal(2, m.Bus.Peek16(Row));
    }

    [Fw04Fact]
    public void ANewSquareIsInvisibleUntilItsIndexByteIsPatched()
    {
        var first = Edited(8, new[] { 0 }, 31);
        var m = StartFw04();
        var raw = Zone(first, new[] { 0 });
        LoadZone(m, 8, raw);
        var flash = ReadVe(m, 0x800, 9, 9);
        var second = Edited(8, new[] { 10 }, 32);
        var next = Zone(MergeSquares(first, second, 10), new[] { 0, 10 });
        var zoneId = ZoneId(8, 8);
        for (var at = 32; at < 64; at += 8)
        {
            Accept(Command(m, Patch(zoneId, at, next.AsSpan(at, 8).ToArray(), Revision(m))));
            Assert.Equal(flash, ReadVe(m, 0x800, 9, 9));
        }
        Accept(Command(m, Patch(zoneId, 264, next.AsSpan(264, 8).ToArray(), Revision(m))));
        Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(second.AsSpan(2 * (9 * 16 + 9))), ReadVe(m, 0x800, 9, 9));
    }

    static byte[] MergeSquares(byte[] into, byte[] from, int square)
    {
        var result = into.ToArray();
        for (var r = 0; r < 4; r++)
        {
            var cell = ((square >> 2) * 4 + r) * 16 + (square & 3) * 4;
            from.AsSpan(2 * cell, 8).CopyTo(result.AsSpan(2 * cell));
        }
        return result;
    }

    [Fw04Fact]
    public void AZoneReadCostsLittleMoreThanAFullCopy()
    {
        ulong Cost(Machine m) { var start = m.Cycles; ReadVe(m, 0x780, 7, 11, 0x807F); return m.Cycles - start; }
        var full = StartFw04();
        var ve = Edited(8, new[] { 5, 6, 9, 10 }, 41);
        Accept(Mutate(full, Load(150, 0))); Write(full, 150, ve);
        Accept(Mutate(full, LiveOverlay.On(150, LiveOverlay.Crc32(ve))));
        var zone = StartFw04();
        LoadZone(zone, 8, Zone(ve, new[] { 5, 6, 9, 10 }));
        var (f, c, z) = (Cost(StartFw04()), Cost(full), Cost(zone));
        Assert.True(f < 13_000, $"flash read took {f} cycles");
        Assert.True(z < c + 6500, $"zone {z} cycles against full copy {c}");
    }

    [Fw04Fact]
    public void AFullLoadPullWithTwoFullZonesKeepsEveryCheck()
    {
        var original = Original();
        var image = Image();
        var at = ZoneInterpolateCall(image);
        string Drive(bool zones)
        {
            var text = Head;
            uint revision = 0;
            if (zones)
                foreach (var (number, offset) in new[] { (7, 0), (8, 272) })
                {
                    var ve = original.AsSpan(0x7EE20 + 512 * (number - 1), 512).ToArray();
                    var raw = Zone(ve, Enumerable.Range(8, 8).ToArray());
                    var id = ZoneId(number, 8);
                    text += Send(Mutate(Load(id, offset), revision++));
                    for (var i = 0; i < raw.Length; i += 64)
                        text += Send(Mutate([0x6D, 2, id, (byte)(i >> 8), (byte)i, .. raw.AsSpan(i, Math.Min(64, raw.Length - i))], revision++));
                    text += Send(Mutate(LiveOverlay.On(id, LiveOverlay.Crc32(raw)), revision++));
                }
            return text + "2 idle\n8 drive gear=3 speed=50..140 pedal=95\n2 drive gear=3 rpm=6400\n"
                + "3 drive gear=4 speed=140..90 pedal=95\n6 drive gear=4 speed=90..20 pedal=0\n3 idle\n";
        }
        (DriveResult Result, int ZoneReads, int Queues) Run(bool zones)
        {
            var reads = 0; var queues = 0;
            void Attach(DriveContext context) => context.PowerCycleStarted += (machine, _) =>
            {
                machine.OnInstruction(at, _ => reads++);
                machine.OnInstruction(0xD80DE, m => queues |= m.Bus.Peek16(0xFD84) & 0x01C0);
            };
            var r = DriveRun.RunWithChecks(TestImages.AsFlashed(image), DriveParser.Parse(Drive(zones)),
                new DriveRunOptions(Observers: [Attach]));
            return (r, reads, queues);
        }
        var plain = Run(false);
        var zoned = Run(true);
        string Why(DriveResult r) => string.Join("; ", r.Checks.SelectMany(c => c.Findings.Select(f => c.Name + ": " + f.Message)));
        Assert.True(plain.Result.Verdict == RunVerdict.Pass, Why(plain.Result));
        Assert.True(zoned.Result.Verdict == RunVerdict.Pass, Why(zoned.Result));
        Assert.Equal(0, plain.ZoneReads);
        Assert.True(zoned.ZoneReads > 200, $"only {zoned.ZoneReads} zone reads");
        Assert.Equal(plain.Queues, zoned.Queues);
    }

    [Fw04Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheDevelopmentStartUpFlagOnlyWakesTheDriverBeforeFw04(bool fw04, bool wakes)
    {
        var bytes = fw04 ? Image() : Original();
        new byte[] { 0xDA, 0x0C, 0x80, 0x5C }.CopyTo(bytes, 0x41030);
        var m = V10Fixture.Boot(bytes, 0);
        m.Bus.Poke16(0x40492, 0x0001);
        var before = m.Bus.ExternalRam[0x1B74..0x1CE4];
        var queue = m.Bus.Peek16(0xFC4E) >> 8;
        m.Cpu.Jump(0x0C, 0x1030);
        m.Run(2_400_000, x => x.Cpu.Address == 0xC1034);
        Assert.Equal(0xC1034u, m.Cpu.Address);
        Assert.Equal(wakes, !before.SequenceEqual(m.Bus.ExternalRam[0x1B74..0x1CE4]));
        Assert.Equal(wakes, (m.Bus.Peek16(0xFC4E) >> 8) != queue);
    }

    [Fw04Fact]
    public void TheFencedEntriesReturnAtOnce()
    {
        var image = Image();
        var fence = 0x40000 + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x6E49A));
        Assert.Equal(0xDB00, BinaryPrimitives.ReadUInt16BigEndian(image.AsSpan(fence)));
        foreach (var entry in new[] { 0x6E49A, 0x6E49E, 0x6E4A2, 0x6E4CA })
        {
            Assert.Equal((fence - 0x40000) & 0xFFFF, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(entry)));
            Assert.Equal(0x0C, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(entry + 2)));
        }
        Assert.Equal(new byte[] { 0xCC, 0x00, 0xCC, 0x00 }, image[0x638D4..0x638D8]);
    }
}
