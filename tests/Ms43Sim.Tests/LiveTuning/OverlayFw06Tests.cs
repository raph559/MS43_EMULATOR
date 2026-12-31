using System.Buffers.Binary;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using Xunit.Abstractions;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;

namespace Ms43Sim.Tests.LiveTuning;

public sealed class Launch065TheoryAttribute : TheoryAttribute
{
    public Launch065TheoryAttribute()
    {
        if (!OverlayFw06Tests.LaunchBuilds.Any()) Skip = "Set MS43_FW065_BIN, MS43_FW065_BENCH_BIN or MS43_FW065_BRAKE_BIN.";
    }
}

public sealed class Fw06TheoryAttribute : TheoryAttribute
{
    public Fw06TheoryAttribute() => Skip = OverlayFw06Tests.SkipReason;
}

/// <summary>
/// Firmware 0.6 (LTOV 11.2, magic 0xC0DD): adds 15 live-tunable tables (IDs 183..197) across 0D:022A, 0D:0B4A,
/// 0D:0888, 0D:05B2 and 0D:06D6, expands W_BITMAP to 28 bytes (00E7A8..00E7C3, overflow slots 0..48), and
/// integrates IDs 183 and 185 into the three-slot map switch (H4SW) when map switching is enabled.
/// Firmware 0.6.1 (LTOV 11.3, magic 0xC0DE) keeps all of it and adds the four full-load VANOS setpoint curves
/// (IDs 198..201) through 0D:0262. Firmware 0.6.5 (LTOV 11.4, magic 0xC0DF) adds fixed boost duty (ID 202) through
/// 0D:022A, and firmware 0.7 (LTOV 11.5, magic 0xC0E0) keeps the same 203 tables.
/// </summary>
public sealed class OverlayFw06Tests(ITestOutputHelper output)
{
    const int PoolA = 0x1B90;

    private sealed record ExtraMap(int Id, int Address, int Bytes, int Bits, int Rows, int Cols, int Site, int? DescFile);

    private static readonly ExtraMap[] ExtraMaps =
    [
        new(183, 0x79F74, 12,  16, 6,  1,  0x4373E, null),     // ip_dri_n_sp_is__tco
        new(184, 0x7A540, 12,  16, 6,  1,  0x436CE, null),     // ip_isapwm_dri__tco
        new(185, 0x79F10, 12,  16, 6,  1,  0x4375E, null),     // ip_dri_acin_n_sp_is__tco
        new(186, 0x7A35C, 12,  16, 6,  1,  0x436DE, null),     // ip_isapwm_acin__tco
        new(187, 0x7A54C, 12,  16, 6,  1,  0x436FE, null),     // ip_isapwm_dri_acin__tco
        new(188, 0x7BA30, 24,  16, 12, 1,  0x3108C, null),     // ip_pvs_isa_isapwm__isapwm
        new(189, 0x7E8D4, 288, 16, 12, 12, 0x10224, 0x6C122),  // ip_tqi_pvs__n__pvs
        new(190, 0x7BA6E, 288, 16, 12, 12, 0x106B4, 0x6C01E),  // ip_pvs_tqi__n__tqi
        new(191, 0x776C6, 72,  8,  9,  8,  0x10B6C, 0x6C09E),  // ip_iga_tqr__n__maf
        new(192, 0x7770E, 72,  8,  9,  8,  0x10B58, 0x6C14E),  // ip_iga_tqr_amt__n__maf
        new(193, 0x78CC6, 96,  8,  12, 8,  0x45758, 0x6CF08),  // ip_ti_pvs__pvs__n
        new(194, 0x78D26, 8,   8,  8,  1,  0x457AE, 0x6CF00),  // ip_ti_pvs_cr_ae__n
        new(195, 0x78D2E, 8,   8,  8,  1,  0x457DC, 0x6CEEC),  // ip_ti_pvs_cr_pur__n
        new(196, 0x78B2B, 8,   8,  8,  1,  0x45638, 0x6CF1C),  // ip_ti_cr_pos_fast_wf__n
        new(197, 0x78B23, 8,   8,  8,  1,  0x45628, 0x6CF14),  // ip_ti_cr_neg_fast_wf__n
    ];

    private static readonly ExtraMap[] FullLoadVanos =
    [
        new(198, 0x7635C, 16,  8,  16, 1,  0x33AD8, null),     // ip_cam_sp_ron98_in_fl__n
        new(199, 0x76268, 16,  8,  16, 1,  0x33B04, null),     // ip_cam_sp_ron98_ex_fl__n
        new(200, 0x76174, 16,  8,  16, 1,  0x33AE8, null),     // ip_cam_sp_e85_in_fl__n
        new(201, 0x76080, 16,  8,  16, 1,  0x33B14, null),     // ip_cam_sp_e85_ex_fl__n
    ];

    private static readonly ExtraMap FixedBoost = new(202, 0x7D994, 24, 16, 12, 1, 0x4435E, null);

    private sealed record Release(string Name, string Variable, int Header, ushort Magic, int Tables, ExtraMap[] Maps);

    private static readonly Release[] Releases =
    [
        new("0.6", "MS43_FW06_BIN", 0x020B, 0xC0DD, 198, ExtraMaps),
        new("0.6.1", "MS43_FW061_BIN", 0x030B, 0xC0DE, 202, [.. ExtraMaps, .. FullLoadVanos]),
        new("0.6.5", "MS43_FW065_BIN", 0x040B, 0xC0DF, 203, [.. ExtraMaps, .. FullLoadVanos, FixedBoost]),
        new("0.7", "MS43_FW07_BIN", 0x050B, 0xC0E0, 203, [.. ExtraMaps, .. FullLoadVanos, FixedBoost]),
    ];

    private static string? Donor => Environment.GetEnvironmentVariable("MS43_X001_BIN");
    private static string? PathOf(Release release) => Environment.GetEnvironmentVariable(release.Variable);
    private static Release[] Given => Releases.Where(r => !string.IsNullOrEmpty(PathOf(r))).ToArray();
    private static Release Of(string name) => Releases.Single(r => r.Name == name);
    internal static string? SkipReason => string.IsNullOrEmpty(Donor) || Given.Length == 0
        ? "Set MS43_X001_BIN, and at least one of MS43_FW06_BIN, MS43_FW061_BIN, MS43_FW065_BIN or MS43_FW07_BIN." : null;

    public static IEnumerable<object[]> Builds => Given.Select(r => new object[] { r.Name });

    /// <summary>One map per reader adapter, and every full-load VANOS curve.</summary>
    public static IEnumerable<object[]> ProtocolCases => Given.SelectMany(r => r.Maps
        .Where(m => m.Id is 183 or 185 or 188 or 189 or 190 or 191 or 193 or 196 or >= 198)
        .Select(m => new object[] { r.Name, m.Id }));

    private static byte[] Original() => File.ReadAllBytes(Donor
        ?? throw new InvalidOperationException("Set MS43_X001_BIN to the original donor."));
    private static byte[] Image(Release release) => File.ReadAllBytes(PathOf(release)
        ?? throw new InvalidOperationException($"Set {release.Variable} to the firmware {release.Name} build."));

    private static bool HasMapSwitch(byte[] image) =>
        image[0x4B554] == (byte)'H' && image[0x4B555] == (byte)'4' &&
        image[0x4B556] == (byte)'S' && image[0x4B557] == (byte)'W';

    private static int HkAddress(byte[] image) =>
        0xC0000 | BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x6E3E2));

    private static Machine StartFw06(Release release, params (int At, byte[] Code)[] scratch)
    {
        var image = Image(release);
        foreach (var (at, code) in scratch) code.CopyTo(image, at);
        var machine = V10Fixture.Boot(image, HkAddress(image));
        Accept(Command(machine, Open()));
        return machine;
    }

    private static void Accept(byte[] result) =>
        Assert.True(result[0] == 0xA0, Convert.ToHexString(result));

    private static void Write(Machine m, byte id, byte[] map)
    {
        for (var i = 0; i < map.Length; i += 64)
            Accept(Mutate(m, [0x6D, 2, id, (byte)(i >> 8), (byte)i, .. map.AsSpan(i, Math.Min(64, map.Length - i))]));
    }

    private static int PhysicalV112(int logical) => logical < 1040 ? 0x41B90 + logical : 0xE6E0 + logical - 1040;

    private static byte[] Pattern(int bytes, int bits, int seed)
    {
        var data = new byte[bytes];
        if (bits == 16)
        {
            ushort[] values = [0, 65535, 1, 32768, 65534, 16384, 42, 49152];
            for (var at = 0; at < bytes; at += 2)
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)(values[(at / 2 + seed) % values.Length] ^ (seed * 37)));
        }
        else
        {
            byte[] values = [0, 255, 1, 128, 254, 64, 42, 192];
            for (var at = 0; at < bytes; at++)
                data[at] = (byte)(values[(at + seed) % values.Length] ^ (seed * 13));
        }
        return data;
    }

    public static IEnumerable<object[]> LaunchBuilds
    {
        get
        {
            foreach (var name in new[] { "MS43_FW065_BIN", "MS43_FW065_BENCH_BIN", "MS43_FW065_BRAKE_BIN" })
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))) yield return [name];
        }
    }

    [Launch065Theory, MemberData(nameof(LaunchBuilds))]
    public void BrakeEntryIsIsolatedToTheBenchBuildAndKeepsTheOriginalExitConditions(string variable)
    {
        var image = File.ReadAllBytes(Environment.GetEnvironmentVariable(variable)!);
        bool brake = variable == "MS43_FW065_BRAKE_BIN";
        if (brake) Assert.Contains("LC brake", ProgramIdentity.Name(TestImages.AsFlashed(image).Image)!);
        foreach (byte mode in new byte[] { 0, 1, 2 })
        {
            var config = OverlayFeatureTests.FeatureData(124);
            config[0] = mode;
            config.CopyTo(image, FeatureFixture.Address(124));
            var m = V10Fixture.Boot(image, HkAddress(image));
            // Run the original feature function, including the overlay's config and threshold readers.
            void Check(byte switches, bool expected, byte speed = 0, byte pedal = 100, bool sport = true)
            {
                OverlayFeatureTests.Inputs(m, speed, pedal, sport: sport);
                m.Bus.Poke16(0xFD2E, switches);
                m.Cpu.Jump(0x0B, 0xFCF2);
                m.Run(20_000, x => x.Cpu.Address == 0xBFD42);
                Assert.Equal(0xBFD42u, m.Cpu.Address);
                Assert.Equal((ushort)switches, m.Bus.Peek16(0xFD2E));
                OverlayFeatureTests.Active(m, 124, expected);
            }

            var trigger = (byte)(brake ? 0x18 : 0x40);
            Check(0, false);
            Check(0x08, false);
            Check(0x10, false);
            Check((byte)(brake ? 0x40 : 0x18), false);
            Check(trigger, false, speed: 1);
            Check(trigger, false, pedal: 99);
            if (mode == 2) Check(trigger, false, sport: false);
            Check(trigger, mode != 0);
            Check(0, mode != 0, speed: 29);
            Check(0, false, speed: 30);
            Check(trigger, mode != 0);
            Check(0, false, pedal: 99);
        }
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void AirCounterUsesItsOwnHistoryAndBothPathsCallAmbientPressure(string build)
    {
        if (Of(build).Tables <= 202) return;                                                 // corrected in 0.6.5
        var image = Image(Of(build));
        var m = V10Fixture.Boot(image, HkAddress(image));
        // A non-saturating sample used to skip the barometer. A cut used an unrelated R12 value.
        m.Bus.Poke16(0x40FEA, 10);
        m.Bus.Poke16(0x40FEC, 20);
        m.Bus.Poke16(0xE324, 8);
        foreach (var cut in new[] { false, true })
        {
            m.Bus.Poke16(0xFD2C, (ushort)(cut ? 0x1000 : 0));
            m.Cpu.SetR(12, 0xCAFE);
            m.Cpu.Jump(0x0D, 0x88EE);
            m.Run(500, x => x.Cpu.Address == 0xD3D00 || x.Cpu.Address == 0xD8938);
            Assert.Equal(0xD3D00u, m.Cpu.Address);
            Assert.Equal(cut ? 12 : 10, m.Bus.Peek16(0x40FEA));
            Assert.Equal(22, m.Bus.Peek16(0x40FEC));
            m.Run(5_000, x => x.Cpu.Address == 0xD8938);
            Assert.Equal(0xD8938u, m.Cpu.Address);
        }
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void SwitchedFixedBoostReadsTheRightBankBeforeAndAfterALiveEdit(string build)
    {
        var release = Of(build);
        if (release.Tables <= 202 || !HasMapSwitch(Image(release))) return;
        var image = Image(release);
        var addresses = new[] { 0x7D994, 0x720F8, 0x72110 };
        for (int i = 0; i < addresses.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(addresses[i]), (ushort)(1000 + i));
        var m = V10Fixture.Boot(image, HkAddress(image));
        Accept(Command(m, Open()));

        ushort Read(ushort slot)
        {
            m.Bus.Poke16(0x41AB8, slot);
            m.Bus.Poke16(0xFB6A, 0);
            m.Bus.Poke16(0xFB6C, 0x0100);
            m.Bus.Poke16(0xE390, 0);
            m.Cpu.Jump(0x0C, 0x4356);
            m.Run(20_000, x => x.Cpu.Address == 0xC4362);
            Assert.Equal(0xC4362u, m.Cpu.Address);
            return m.Cpu.R(4);
        }

        Assert.Equal(1000, Read(0xA500));
        Assert.Equal(1001, Read(0xA501));
        Assert.Equal(1002, Read(0xA502));
        Assert.Equal(1000, Read(0xFFFF));
        Assert.Equal(1001, Read(0xA501));
        var edit = image.AsSpan(addresses[1], 24).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(edit, 1234);
        Accept(Mutate(m, Load(202, 0)));
        Write(m, 202, edit);
        Accept(Mutate(m, LiveOverlay.On(202, LiveOverlay.Crc32(edit))));
        Assert.Equal(1234, Read(0xA501));
        Accept(Mutate(m, LiveOverlay.Revert()));
        Assert.Equal(1001, Read(0xA501));
        Assert.Equal(1002, Read(0xA502));
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void TheHeaderNamesTheRelease(string build)
    {
        var release = Of(build);
        var image = Image(release);
        var name = ProgramIdentity.Name(TestImages.AsFlashed(image).Image);
        Assert.NotNull(name);
        Assert.Contains($" {release.Name} (", name);
        Assert.Equal(release.Header, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B548)));
        Assert.Equal(HasMapSwitch(image) ? 0xB55C : 0xB554, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B54A)));
        Assert.Equal(release.Tables, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B550)));
        Assert.Equal(release.Magic, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B552)));
        Assert.Equal(1264, Free(StartFw06(release)));
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void EveryNewReaderMatchesStockInterpolationAndRegistersAcrossBothPoolsAndFallbacks(string build)
    {
        var release = Of(build);
        var original = Original();
        var image = Image(release);
        var magic = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B552));
        Assert.Equal(release.Magic, magic);
        var cases = 0;
        var overhead = new Dictionary<string, ulong>();

        foreach (var map in release.Maps)
        {
            var descDpp1 = map.DescFile is { } df ? 0x4000 + (df & 0x3FFF) : (int?)null;
            var changed = Pattern(map.Bytes, map.Bits, map.Id);

            var locations = new List<(string Name, int Logical)> { ("poolA-0", 0), ("poolA-hi", (1036 - map.Bytes) & ~7) };
            if (map.Bytes <= 192) locations.Add(("poolB", 1040));

            foreach (var (locName, logical) in locations)
            foreach (var extra in new[] { false, true })
            foreach (var state in new[] { "uninitialised", "absent", "absent-indexed", "disabled", "expired", "stopped", "live" })
            {
                var physical = PhysicalV112(logical);
                var live = state == "live";
                var reference = original.ToArray();
                if (live && map.DescFile is { } d)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(reference.AsSpan(d), (ushort)(physical % 0x4000));
                    BinaryPrimitives.WriteUInt16LittleEndian(reference.AsSpan(d + 2), (ushort)(physical / 0x4000));
                }

                var actual = Direct(image.ToArray(), image.AsSpan(map.Site, 4).ToArray());
                var expected = Direct(reference, original.AsSpan(map.Site, 4).ToArray());

                foreach (var m in new[] { actual, expected })
                {
                    m.Bus.Poke16(0x41AB8, 0xA500);                                          // Slot 1 when H4SW is present
                    m.Bus.Poke16(0xE6B0, state == "uninitialised" ? (ushort)0 : magic);
                    m.Bus.Xram[0x6DB] = 255;                                                // W_DIR+35: no overflow
                    m.Bus.Poke16(0xF900, state == "stopped" ? (ushort)0 : (ushort)2);
                    m.Bus.Poke16(0xFD2C, 0x0400);
                    m.Bus.Poke16(0xE2A6, state == "expired" ? (ushort)300 : (ushort)0);

                    if (state != "absent")
                    {
                        var record = extra ? 0xE7A0u : 0xE6D8u;                             // slot 48 right before 28 B bitmap at 0xE7A8
                        m.Bus.Poke16(record, (ushort)(map.Id << 8 | (state == "disabled" ? 2 : 3)));
                        m.Bus.Poke16(record + 2, (ushort)(0xFF00 | (logical / 8)));
                        if (extra)
                        {
                            m.Bus.Xram[0x6DB] = 48;
                            m.Bus.Xram.AsSpan(0x7A8, 28).Clear();
                            m.Bus.Xram[0x7A8 + map.Id / 8] = (byte)(1 << (map.Id % 8));
                        }
                    }

                    if (state == "absent-indexed")
                    {
                        m.Bus.Poke16(0xE6D8, 0);
                        m.Bus.Xram[0x6DB] = 48;
                        m.Bus.Poke16(0xE7A0, 3);                                            // table 0 On, not this id
                        m.Bus.Xram.AsSpan(0x7A8, 28).Clear();
                        m.Bus.Xram[0x7A8] = 1;
                    }

                    if (logical >= 1040) changed.CopyTo(m.Bus.Xram, 0x6E0 + logical - 1040);
                    else changed.CopyTo(m.Bus.ExternalRam, PoolA + logical);
                }

                for (var sample = 0; sample < 8; sample++)
                {
                    foreach (var m in new[] { actual, expected })
                    {
                        for (var r = 1; r < 16; r++) m.Cpu.SetR(r, (ushort)(0x9100 + r * 19));
                        m.Cpu.SetR(0, 0xF780);
                        m.Cpu.Psw = (ushort)(0x0040 | sample);

                        if (descDpp1 is { } descriptorPointer)
                        {
                            m.Cpu.SetR(12, (ushort)descriptorPointer);
                            m.Cpu.SetR(13, new ushort[] { 0, 12, 64, 140, 255, 1000, 32768, 65535 }[sample]);
                            m.Cpu.SetR(14, new ushort[] { 0, 20, 96, 180, 255, 2500, 32768, 65535 }[sample]);
                        }
                        else
                        {
                            var pointer = ReferenceEquals(m, expected) && live ? physical : map.Address;
                            m.Cpu.SetR(12, (ushort)(pointer % 0x4000));
                            m.Cpu.SetR(13, (ushort)(pointer / 0x4000));
                            var last = sample == 7;
                            m.Bus.Poke16(0xFB6A, (ushort)((last ? map.Rows - 1 : sample % (map.Rows - 1)) << 8));
                            m.Bus.Poke16(0xFB6C, (ushort)(map.Cols << 8));
                            m.Bus.Poke16(0xE390, (ushort)(last || sample % 3 == 0 ? 0 : sample % 2 == 0 ? 0x7FFF : 0x4000));
                            m.Bus.Poke16(0xE392, 0);
                        }
                    }

                    var expectedStart = expected.Cycles;
                    var actualStart = actual.Cycles;
                    Execute(expected);
                    Execute(actual);
                    var extraCycles = (actual.Cycles - actualStart) - (expected.Cycles - expectedStart);
                    overhead[state] = Math.Max(overhead.GetValueOrDefault(state), extraCycles);

                    var ctx = $"id={map.Id} loc={locName} state={state} extra={extra} sample={sample}";
                    for (var r = 0; r < 16; r++)
                        Assert.True(expected.Cpu.R(r) == actual.Cpu.R(r), $"{ctx} R{r}: {expected.Cpu.R(r):X4} != {actual.Cpu.R(r):X4}");
                    Assert.True(expected.Cpu.Psw == actual.Cpu.Psw, $"{ctx} PSW: {expected.Cpu.Psw:X4} != {actual.Cpu.Psw:X4}");
                    Assert.Equal(expected.Cpu.Sp, actual.Cpu.Sp);
                    for (var dpp = 0; dpp < 4; dpp++) Assert.Equal(expected.Cpu.Dpp(dpp), actual.Cpu.Dpp(dpp));
                    Assert.Equal(expected.Sfrs.Read16(0xFE0C), actual.Sfrs.Read16(0xFE0C));
                    Assert.Equal(expected.Sfrs.Read16(0xFE0E), actual.Sfrs.Read16(0xFE0E));
                    cases++;
                }
            }
        }

        output.WriteLine($"{cases} full-register comparisons across the {release.Maps.Length} new tables of firmware {release.Name}.");
        foreach (var (state, cycles) in overhead) output.WriteLine($"Max hook overhead, {state}: {cycles / 24.0:F3} us");
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void UnexpectedIncomingPointerFallsBackToStockReaderUntouched(string build)
    {
        var release = Of(build);
        var original = Original();
        var image = Image(release);
        var magic = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B552));

        // 1. Direct curve adapter (ID 183, ip_dri_n_sp_is__tco) called with ID 184's address: must read ID 184 from flash.
        {
            var actual = Direct(image.ToArray(), image.AsSpan(0x4373E, 4).ToArray());
            var expected = Direct(original.ToArray(), original.AsSpan(0x4373E, 4).ToArray());
            foreach (var m in new[] { actual, expected })
            {
                m.Bus.Poke16(0xE6B0, magic);
                m.Bus.Xram[0x6DB] = 255;
                m.Bus.Poke16(0xF900, 2);
                m.Bus.Poke16(0xFD2C, 0x0400);
                m.Bus.Poke16(0xE6D8, (ushort)(183 << 8 | 3));
                m.Bus.Poke16(0xE6DA, 0xFF00);
                Array.Fill(m.Bus.ExternalRam, (byte)0x55, PoolA, 12);
                m.Cpu.SetR(12, 0x2540); m.Cpu.SetR(13, 0x001E);                             // ID 184's flash address, not 183's
                m.Bus.Poke16(0xFB6A, 0x0200); m.Bus.Poke16(0xFB6C, 0x0100); m.Bus.Poke16(0xE390, 0x4000);
            }
            Execute(expected); Execute(actual);
            Assert.Equal(expected.Cpu.R(4), actual.Cpu.R(4));
        }

        // 2. Descriptor adapter (ID 191, ip_iga_tqr__n__maf) called with ID 192's descriptor: must read ID 192 from flash.
        {
            var actual = Direct(image.ToArray(), image.AsSpan(0x10B6C, 4).ToArray());
            var expected = Direct(original.ToArray(), original.AsSpan(0x10B6C, 4).ToArray());
            foreach (var m in new[] { actual, expected })
            {
                m.Bus.Poke16(0xE6B0, magic);
                m.Bus.Xram[0x6DB] = 255;
                m.Bus.Poke16(0xF900, 2);
                m.Bus.Poke16(0xFD2C, 0x0400);
                m.Bus.Poke16(0xE6D8, (ushort)(191 << 8 | 3));
                m.Bus.Poke16(0xE6DA, 0xFF00);
                Array.Fill(m.Bus.ExternalRam, (byte)0xAA, PoolA, 72);
                m.Cpu.SetR(12, 0x414E); m.Cpu.SetR(13, 80); m.Cpu.SetR(14, 60);             // ID 192's descriptor, not 191's
            }
            Execute(expected); Execute(actual);
            Assert.Equal(expected.Cpu.R(4), actual.Cpu.R(4));
        }

        // 3. Full-load VANOS adapters: each called with the next one's curve, which must come from the flash.
        var curves = release.Maps.Where(m => m.Id is >= 198 and <= 201).ToArray();
        for (var i = 0; i < curves.Length; i++)
        {
            var (own, other) = (curves[i], curves[(i + 1) % curves.Length]);
            var actual = Direct(image.ToArray(), image.AsSpan(own.Site, 4).ToArray());
            var expected = Direct(original.ToArray(), original.AsSpan(own.Site, 4).ToArray());
            foreach (var m in new[] { actual, expected })
            {
                m.Bus.Poke16(0xE6B0, magic);
                m.Bus.Xram[0x6DB] = 255;
                m.Bus.Poke16(0xF900, 2);
                m.Bus.Poke16(0xFD2C, 0x0400);
                m.Bus.Poke16(0xE6D8, (ushort)(own.Id << 8 | 3));
                m.Bus.Poke16(0xE6DA, 0xFF00);
                Array.Fill(m.Bus.ExternalRam, (byte)0x33, PoolA, 16);
                m.Cpu.SetR(12, (ushort)(other.Address & 0x3FFF)); m.Cpu.SetR(13, (ushort)(other.Address >> 14));
                m.Bus.Poke16(0xFB6A, 0x0900); m.Bus.Poke16(0xFB6C, 0x0100); m.Bus.Poke16(0xE390, 0x4000);
            }
            Execute(expected); Execute(actual);
            Assert.Equal(expected.Cpu.R(4), actual.Cpu.R(4));
        }
    }

    [Fw06Theory, MemberData(nameof(ProtocolCases))]
    public void LiveLoadWritePatchWatchAndRevertWorkThroughTheProtocol(string build, int id)
    {
        var release = Of(build);
        var (_, address, bytes, bits, _, _, site, descFile) = release.Maps.Single(m => m.Id == id);
        var original = Original();
        var image = Image(release);
        var call = image.AsSpan(site, 4).ToArray();
        var m = StartFw06(release, (0x41040, call));

        ushort CallRead()
        {
            m.Cpu.SetR(0, 0xF780);
            if (descFile is { } df)
            {
                m.Cpu.SetR(12, (ushort)(0x4000 + (df & 0x3FFF)));
                m.Cpu.SetR(13, 0);
                m.Cpu.SetR(14, 0);
            }
            else
            {
                m.Cpu.SetR(12, (ushort)(address & 0x3FFF));
                m.Cpu.SetR(13, (ushort)(address >> 14));
                m.Bus.Poke16(0xFB6A, 0);
                m.Bus.Poke16(0xFB6C, 0x0100);
                m.Bus.Poke16(0xE390, 0);
            }
            m.Cpu.Jump(0x0C, 0x1040);
            m.Run(100_000, x => x.Cpu.Address == 0xC1044);
            Assert.Equal(0xC1044u, m.Cpu.Address);
            return bits == 8 ? (ushort)(m.Cpu.R(4) & 0xFF) : m.Cpu.R(4);
        }

        Accept(Watch(m, (uint)address));
        var flashVal = CallRead();
        Assert.Equal((byte)1, Byte(m, Count));

        var edited = original.AsSpan(address, bytes).ToArray();
        if (bits == 16)
            BinaryPrimitives.WriteUInt16LittleEndian(edited.AsSpan(0), (ushort)(flashVal ^ 0x1234));
        else
            edited[0] = (byte)(flashVal ^ 0x5A);

        Accept(Mutate(m, Load((byte)id, 0)));
        Write(m, (byte)id, edited);
        Accept(Mutate(m, LiveOverlay.On((byte)id, LiveOverlay.Crc32(edited))));
        Housekeeping(m, 0);

        var expectedLive = bits == 16 ? (ushort)(flashVal ^ 0x1234) : (ushort)(flashVal ^ 0x5A);
        Assert.Equal(expectedLive, CallRead());
        Assert.Equal((byte)2, Byte(m, Count));

        var patched = edited.AsSpan(0, 8).ToArray();
        if (bits == 16)
            BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(0), (ushort)(flashVal ^ 0x2468));
        else
            patched[0] = (byte)(flashVal ^ 0x3C);
        Accept(Command(m, Patch((byte)id, 0, patched, Revision(m))));
        var expectedPatched = bits == 16 ? (ushort)(flashVal ^ 0x2468) : (ushort)(flashVal ^ 0x3C);
        Assert.Equal(expectedPatched, CallRead());
        Assert.Equal((byte)3, Byte(m, Count));

        Accept(Mutate(m, LiveOverlay.Revert()));
        Assert.Equal(flashVal, CallRead());
        Assert.Equal(1264, Free(m));
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void OverflowSlot48WorksSlot49IsRefusedAndAllNewMapsFitTogether(string build)
    {
        var release = Of(build);
        var original = Original();
        var m = StartFw06(release);
        var baseIds = new byte[] { 183, 184, 185, 186, 187 };
        for (var i = 0; i < 5; i++) Accept(Mutate(m, Load(baseIds[i], i * 16)));

        // Slot 49 would overlap the 28-byte bitmap at 0xE7A8..0xE7C3 -> refused (B0 04 Range).
        var refused49 = Mutate(m, Load(188, 80, 49));
        Assert.Equal(0xB0, refused49[0]);
        Assert.Equal(0x04, refused49[1]);

        // Slot 48 (0xE7A0..0xE7A7) is the highest valid overflow slot -> accepted.
        Accept(Mutate(m, Load(188, 80, 48)));
        Assert.Equal(1264 - 5 * 12 - 24 - 8 - 28, Free(m));
        Accept(Mutate(m, LiveOverlay.Revert()));

        // Load and switch On ALL new tables at once: 932 data + 10*8 overflow + 28 bitmap = 1,040 B on 0.6, and
        // 996 + 14*8 + 28 = 1,136 B on 0.6.1. Firmware 0.6.5 adds 24 data bytes and one 8-byte record.
        var offset = 0;
        var extraSlot = 0;
        for (var i = 0; i < release.Maps.Length; i++)
        {
            var map = release.Maps[i];
            var raw = original.AsSpan(map.Address, map.Bytes).ToArray();
            // Allocate directory records from the top of pool B, leaving its start for curve data.
            var slot = i < 5 ? (byte)255 : (byte)(48 - extraSlot * 2);
            if (i >= 5) extraSlot++;
            // The final curve would straddle the four-byte gap between the two RAM pools.
            if (offset < 1040 && offset + map.Bytes > 1036) offset = 1040;
            Accept(Mutate(m, Load((byte)map.Id, offset, slot)));
            Accept(Mutate(m, LiveOverlay.On((byte)map.Id, LiveOverlay.Crc32(raw))));
            offset = (offset + map.Bytes + 7) & ~7;
        }
        Assert.Equal(1264 - (release.Maps.Sum(m => m.Bytes) + (release.Maps.Length - 5) * 8 + 28), Free(m));
        foreach (var id in release.Maps.Select(map => map.Id))
            Assert.True((m.Bus.Xram[0x7A8 + id / 8] & (1 << (id % 8))) != 0, $"bitmap bit missing for id {id}");
    }

    [Fw06Theory, MemberData(nameof(Builds))]
    public void EightFourSquareVeZonesStillFitWith28ByteBitmap(string build)
    {
        var m = StartFw06(Of(build));
        // 7 x 144 B in Pool A (1008 B <= 1036 B), 1 x 144 B in Pool B (1040..1183), 3 overflow records (slots 36, 38, 40), 28 B bitmap.
        for (var i = 0; i < 8; i++)
        {
            var zoneId = (byte)(151 + i * 4 + 1);
            var offset = i < 7 ? i * 144 : 1040;
            var slot = i < 5 ? (byte)255 : (byte)(36 + (i - 5) * 2);
            Accept(Mutate(m, Load(zoneId, offset, slot)));
        }
        Assert.Equal(1264 - 8 * 144 - 3 * 8 - 28, Free(m));
    }
}
