using System.Buffers.Binary;
using System.Security.Cryptography;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;

namespace Ms43Sim.Tests.LiveTuning;

public sealed class VeFactAttribute : FactAttribute
{
    public VeFactAttribute() => Skip = OverlayV11Tests.SkipReason;
}

public sealed class VeTheoryAttribute : TheoryAttribute
{
    public VeTheoryAttribute() => Skip = OverlayV11Tests.SkipReason;
}

public sealed class OverlayV11Tests
{
    private static string? Donor => Environment.GetEnvironmentVariable("MS43_X001_BIN");
    private static string? Overlay => Environment.GetEnvironmentVariable("MS43_V11_BIN");
    internal static string? SkipReason => string.IsNullOrEmpty(Donor) && string.IsNullOrEmpty(Overlay)
        ? "Set MS43_X001_BIN and MS43_V11_BIN to run the firmware tests." : null;

    private static byte[] Original() => File.ReadAllBytes(Donor
        ?? throw new InvalidOperationException("Set MS43_X001_BIN to the original donor."));
    private static byte[] Image() => File.ReadAllBytes(Overlay
        ?? throw new InvalidOperationException("Set MS43_V11_BIN to the V11 build."));

    private static Machine StartV11()
    {
        var machine = V10Fixture.Boot(Image(), 0xCC1A8);
        Accept(Command(machine, Open()));
        return machine;
    }

    // Run the real selector, both 16-bit lookups and the firmware's fractional blend.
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
        for (int i = 0; i < map.Length; i += 112)
            Accept(Mutate(m, [0x6D, 2, id, (byte)(i >> 8), (byte)i, .. map.AsSpan(i, Math.Min(112, map.Length - i))]));
    }

    [VeFact]
    public void DirectoryMatchesAll151RecordsAndTheVeRegionIsUntouched()
    {
        var image = Image();
        Assert.Equal("MS43X001 live overlay V11", ProgramIdentity.Name(TestImages.AsFlashed(image).Image));
        Assert.Equal(Original()[0x7EE20..0x7FE20], image[0x7EE20..0x7FE20]);
        var at = 0x40000 + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B54C));
        var directory = image.AsSpan(at, 151 * 8);
        Assert.Equal("9DD744A0D2FADC1D5EEF96DC764289EDDC068AFB5AB4A065C0AAC3FCF6C53BC3", Convert.ToHexString(SHA256.HashData(directory)));
        for (int id = 143; id < 151; id++)
        {
            var entry = directory.Slice(8 * id, 8);
            Assert.Equal(0x7EE20 + (id - 143) * 512,
                0x4000 * BinaryPrimitives.ReadUInt16LittleEndian(entry) + BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
            Assert.Equal(512, BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]));
        }
    }

    [VeFact]
    public void WatchTracksVe8AcrossBothPathsAndFollowsTheLiveCopy()
    {
        var m = StartV11();
        Accept(Watch(m, 0x7FC20));
        Assert.Equal(150, V10Fixture.Byte(m, V10Fixture.RowIx));
        ReadVe(m, 0x680);
        Assert.Equal(0, V10Fixture.Byte(m, V10Fixture.Count));
        ReadVe(m, 0x780);
        Assert.Equal(1, V10Fixture.Byte(m, V10Fixture.Count));
        var crc = LiveOverlay.Crc32(Original().AsSpan(0x7FC20, 512).ToArray());
        Accept(Mutate(m, V10Fixture.Load(150, 0)));
        Accept(Mutate(m, LiveOverlay.On(150, crc)));
        Housekeeping(m, 1);
        Assert.True(HasCopy(m));
        ReadVe(m, 0x800);
        Assert.Equal(2, V10Fixture.Byte(m, V10Fixture.Count));
        Accept(Mutate(m, LiveOverlay.Revert()));
        Assert.False(HasCopy(m));
    }

    [VeTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void RamMatchesStockWithOnlyTheSelectedVeReplaced(int number)
    {
        var id = (byte)(142 + number);
        var address = 0x7EE20 + 512 * (number - 1);
        var image = Original();
        var map = new byte[512];
        new Random(100 + number).NextBytes(map);
        map.CopyTo(image, address);
        var reference = V10Fixture.Boot(image, 0);
        var m = StartV11();
        Accept(Mutate(m, V10Fixture.Load(id, 156))); // last possible placement in pool A
        Write(m, id, map);
        Accept(Mutate(m, LiveOverlay.On(id, LiveOverlay.Crc32(map))));
        foreach (var k in Enumerable.Range(0, 10))
        foreach (var f in new[] { 0, 1, 128, 255 })
        {
            var selector = k << 8 | f;
            Assert.Equal(ReadVe(reference, selector, 7, 11, 0x807F), ReadVe(m, selector, 7, 11, 0x807F));
            Assert.Equal(ReadVe(reference, selector, 13, 14), ReadVe(m, selector, 13, 14));
        }
    }

    [VeFact]
    public void Ve8InOverflowDirectorySupportsBothEndsAndRevertsOnTimeout()
    {
        var m = StartV11();
        var original = ReadVe(m, 0x800, 0, 0);
        var last = ReadVe(m, 0x800, 15, 15);
        var offset = 704;
        foreach (var id in new[] { 138, 140, 141, 142, 124 })
        {
            Accept(Mutate(m, V10Fixture.Load(id, offset)));
            offset += 8;
        }
        Accept(Mutate(m, V10Fixture.Load(150, 0, 40)));
        var map = Original().AsSpan(0x7FC20, 512).ToArray();
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(map))));
        var block = new byte[] { 0xCD, 0x12, 0, 0, 0, 0, 0x34, 0x56 };
        Accept(Command(m, V10Fixture.Patch(150, 0, block, Revision(m))));
        Accept(Command(m, V10Fixture.Patch(150, 504, block, Revision(m))));
        Assert.NotEqual(0xA0, Command(m, V10Fixture.Patch(150, 506, block, Revision(m)))[0]);
        Assert.Equal(0x12CD, ReadVe(m, 0x800, 0, 0));
        Assert.Equal(0x5634, ReadVe(m, 0x800, 15, 15));
        // VE7 is absent from the overflow bitmap. Its fast path must preserve the VE8 pointer.
        var reference = Original();
        block.CopyTo(reference, 0x7FC20);
        Assert.Equal(ReadVe(V10Fixture.Boot(reference, 0), 0x780, 0, 0), ReadVe(m, 0x780, 0, 0));
        Housekeeping(m, 301);
        Assert.Equal(original, ReadVe(m, 0x800, 0, 0));
        Assert.Equal(last, ReadVe(m, 0x800, 15, 15));
    }

    [VeTheory]
    [InlineData(0xE6B0, 0)]      // window not initialised
    [InlineData(0xE6B0, 0xC0DA)] // old V10 window
    [InlineData(0xF900, 0)]      // stopped
    [InlineData(0xFD2C, 0)]      // no running mode
    [InlineData(0xE2A6, 300)]    // heartbeat expired
    public void InvalidWindowOrStoppedEngineReadsFlashBeforeHousekeeping(uint register, ushort value)
    {
        var m = StartV11();
        var original = ReadVe(m, 0x800);
        var map = Original().AsSpan(0x7FC20, 512).ToArray();
        map[70] ^= 0x55;
        Accept(Mutate(m, V10Fixture.Load(150, 0)));
        Write(m, 150, map);
        Accept(Mutate(m, LiveOverlay.On(150, LiveOverlay.Crc32(map))));
        Assert.Equal(original ^ 0x55, ReadVe(m, 0x800));
        m.Bus.Poke16(register, value);
        Assert.Equal(original, ReadVe(m, 0x800));
    }

    [VeFact]
    public void Ve8IsReadAloneAndAsTheSecondTermOfABlend()
    {
        var m = StartV11();
        var original = ReadVe(m, 0x800);
        var originalBlend = ReadVe(m, 0x780);
        var map = new byte[512];
        for (var i = 0; i < 256; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(map.AsSpan(2 * i), (ushort)(0x4200 + i));
        Accept(Mutate(m, V10Fixture.Load(150, 0)));
        Write(m, 150, map);
        Assert.Equal(original, ReadVe(m, 0x800));
        var crc = LiveOverlay.Crc32(map);
        Assert.NotEqual(0xA0, Mutate(m, LiveOverlay.On(150, crc ^ 1))[0]);
        Assert.Equal(original, ReadVe(m, 0x800));
        Accept(Mutate(m, LiveOverlay.On(150, crc)));
        Assert.Equal(0x4223, ReadVe(m, 0x800));
        Assert.Equal(originalBlend - original / 2 + 0x4223 / 2, ReadVe(m, 0x780));
        Assert.Equal(0x4223, ReadVe(m, 0));
        Assert.Equal(0x4223, ReadVe(m, 0x9FF));
        Assert.NotEqual(0xA0, Mutate(m, V10Fixture.Load(149, 512))[0]);
        Accept(Mutate(m, [0x6D, 4, 150]));
        Assert.Equal(original, ReadVe(m, 0x800));
        Assert.Equal(originalBlend, ReadVe(m, 0x780));
    }
}
