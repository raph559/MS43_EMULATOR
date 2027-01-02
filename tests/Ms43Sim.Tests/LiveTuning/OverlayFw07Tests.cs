using System.Buffers.Binary;
using Ms43Sim.Core;
using Ms43Sim.Tests.Support;
using static Ms43Sim.Tests.LiveTuning.V10Fixture;

namespace Ms43Sim.Tests.LiveTuning;

/// <summary>Runs on each firmware 0.7 build that is given: steering wheel, pedal and single slot.</summary>
public sealed class Fw07TheoryAttribute : TheoryAttribute
{
    public Fw07TheoryAttribute()
    {
        if (!Fw07.Builds.Any()) Skip = "Set MS43_FW07_BIN, MS43_FW07_PEDAL_BIN or MS43_FW07_SINGLE_BIN to firmware 0.7 builds.";
    }
}

/// <summary>Runs on the firmware 0.7 builds with the map switch.</summary>
public sealed class Fw07SwitchTheoryAttribute : TheoryAttribute
{
    public Fw07SwitchTheoryAttribute()
    {
        if (!Fw07.SwitchBuilds.Any()) Skip = "Set MS43_FW07_BIN or MS43_FW07_PEDAL_BIN to firmware 0.7 builds.";
    }
}

/// <summary>Runs on the steering-wheel build only.</summary>
public sealed class Fw07WheelFactAttribute : FactAttribute
{
    public Fw07WheelFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MS43_FW07_BIN"))) Skip = "Set MS43_FW07_BIN to a firmware 0.7 build.";
    }
}

/// <summary>
/// Firmware 0.7 (LTOV 11.5, magic C0E0, H4SW layout 2): its builds, the places of its slot banks, and machines that run
/// the stock code around each hook.
/// </summary>
internal static class Fw07
{
    public const ushort Slot1 = 0xA500, Slot2 = 0xA501, Slot3 = 0xA502;
    public const uint SlotWord = 0x41AB8, Busy = 0x41ABA, Menu = 0x41ABC, PedalSlot = 0x41AC6, Show = 0x41AC8, LaunchOffset = 0x41ACA,
        Kept = 0x40492, WheelKey = 0x400B6, Gear = 0x401AC, Rpm = 0xE0E4, Rpm32 = 0x4007F, Torque = 0x40023;

    /// <summary>The slot word and its complement where a reset leaves them.</summary>
    public const uint Copy = 0xE7F8, CopyCheck = 0xE7FA;

    /// <summary>The layout 2 tables (slot 1, slot 2, slot 3, bytes) the tests name.</summary>
    public static readonly (int One, int Two, int Three, int Bytes)
        SoftAutomatic = (0x75D2C, 0x728A0, 0x728A6, 6), HardAutomatic = (0x75D3B, 0x728AC, 0x728B2, 6),
        HardManual = (0x75D41, 0x728B8, 0x728BE, 6), SoftManual = (0x75D47, 0x728C4, 0x728CA, 6),
        CutType = (0x7131E, 0x728FC, 0x7292C, 1), Fuel = (0x70A10, 0x728F8, 0x72928, 4);

    /// <summary>Where byte <paramref name="at"/> of a settings group is in a slot's flash.</summary>
    public static int GroupByte(int id, int at, int slot)
    {
        var (one, two, three) = id < 138 ? (0x7132C + (id - 124) * 8, 0x71410 + (id - 124) * 8, 0x71430 + (id - 124) * 8)
            : (0x71350 + (id - 138) * 8, 0x728D0 + (id - 138) * 8, 0x72900 + (id - 138) * 8);
        // The last byte of rolling anti-lag's group is the overboost settings', which the group only carries along.
        return slot == 1 || (id == 126 && at == 7) ? one + at : (slot == 2 ? two : three) + at;
    }

    /// <summary>
    /// What the pedal does: the throttle map and its low-rpm addition, the torque request and its inverse. Each with its
    /// live ID, the stock call the overlay hooks, and the data pointer of its descriptor (none for the throttle map).
    /// </summary>
    public static readonly (int Id, (int One, int Two, int Three, int Bytes) Places, int Site, int? Descriptor)[] PedalTables =
    [
        (136, (0x7E4DC, 0x721A0, 0x722C0, 288), 0x1B12A, null),
        (137, (0x7E5FC, 0x723E0, 0x72400, 32), 0x1B018, 0x6C450),
        (189, (0x7E8D4, 0x72420, 0x72540, 288), 0x10224, 0x6C122),
        (190, (0x7BA6E, 0x72660, 0x72780, 288), 0x106B4, 0x6C01E),
    ];

    static readonly string[] Switched = ["MS43_FW07_BIN", "MS43_FW07_PEDAL_BIN"];

    static IEnumerable<object[]> Given(IEnumerable<string> names) => names
        .Where(n => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(n))).Select(n => new object[] { n });

    public static IEnumerable<object[]> Builds => Given([.. Switched, "MS43_FW07_SINGLE_BIN"]);
    public static IEnumerable<object[]> SwitchBuilds => Given(Switched);

    public static byte[] Image(string build) => File.ReadAllBytes(Environment.GetEnvironmentVariable(build)!);
    public static bool IsSwitched(string build) => Switched.Contains(build);

    public static Machine Boot(byte[] image)
    {
        var m = V10Fixture.Boot(image, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x6E3E2)));
        m.Bus.Poke16(0xFD18, 0);
        return m;
    }

    public static void Accept(byte[] reply) => Assert.True(reply[0] == 0xA0, Convert.ToHexString(reply));

    /// <summary>Runs the program from one address to another and checks that the user stack came back.</summary>
    public static void Run(Machine m, uint from, uint to, ulong cycles = 400_000)
    {
        m.Cpu.SetR(0, 0xF780);
        m.Cpu.Jump((byte)(from >> 16), (ushort)from);
        m.Run(cycles, x => x.Cpu.Address == to);
        Assert.Equal(to, m.Cpu.Address);
        Assert.Equal(0xF780, m.Cpu.R(0));
    }

    /// <summary>The 10 ms CAN task's hook, which runs the switch.</summary>
    public static void SwitchTick(Machine m, int count = 1)
    {
        for (var i = 0; i < count; i++) Run(m, 0xD5474, 0xD5478);
    }

    public static int Tachometer(Machine m)
    {
        Run(m, 0xD5498, 0xD549C);
        return m.Cpu.R(12);
    }

    /// <summary>The start-up load of the slot's EEPROM record, with the read itself failing: what the RAM alone says.</summary>
    public static void StartUp(Machine m)
    {
        m.Bus.Poke16(0xFD46, 0x20);
        Run(m, 0xB04A0, 0xB04A4);
    }

    public static byte[] SelectSlot(Machine m, int slot) => Mutate(m, [0x6D, 13, (byte)slot]);

    public static void OpenSlot(Machine m, int slot)
    {
        var open = new byte[7];
        Open().CopyTo(open, 0);
        open[6] = (byte)slot;
        Accept(Command(m, open));
    }
}

public sealed class OverlayFw07Tests
{
    public static IEnumerable<object[]> Builds => Fw07.Builds;
    public static IEnumerable<object[]> SwitchBuilds => Fw07.SwitchBuilds;

    static readonly ushort[] Slots = [Fw07.Slot1, Fw07.Slot2, Fw07.Slot3];

    static void Fill(byte[] image, (int One, int Two, int Three, int Bytes) table, int slot, Func<int, byte> value)
    {
        var at = slot switch { 0 => table.One, 1 => table.Two, _ => table.Three };
        for (var i = 0; i < table.Bytes; i++) image[at + i] = value(i);
    }

    /// <summary>The stock limiter from its gear lookup to the stored soft and hard limits, for a gear 0..5.</summary>
    static (byte Soft, byte Hard) Limits(Machine m, bool automatic, int gear)
    {
        m.Bus.Poke16(0xFD9C, (ushort)(automatic ? 1 : 0));
        PutByte(m, 0x401AC, (byte)gear);
        PutByte(m, 0x400FA, 0);
        Fw07.Run(m, 0xD8C14, 0xD8CB4);
        return (Byte(m, 0x403ED), Byte(m, 0x403EE));
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void TheHeaderAndTheLayoutNameFirmware07(string build)
    {
        var image = Fw07.Image(build);
        Assert.Equal("LTOV\x0B\x05"u8.ToArray(), image[0x4B544..0x4B54A]);
        Assert.Equal(203, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B550)));
        Assert.Equal(0xC0E0, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(0x4B552)));
        if (Fw07.IsSwitched(build))
        {
            Assert.Equal("H4SW\x02"u8.ToArray(), image[0x4B554..0x4B559]);
            Assert.Equal(image[0x4B554..0x4B55C], image[0x71470..0x71478]);
        }
        var m = Fw07.Boot(image);
        Fw07.Accept(Command(m, Open()));
        Assert.Equal(1264, Free(m));
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void EveryGearLimitFollowsTheSlotForBothGearboxes(string build)
    {
        var image = Fw07.Image(build);
        for (var slot = 0; slot < 3; slot++)
        {
            var at = (byte)(100 + slot * 30);
            Fill(image, Fw07.SoftManual, slot, i => (byte)(at + i));
            Fill(image, Fw07.HardManual, slot, i => (byte)(at + 6 + i));
            Fill(image, Fw07.SoftAutomatic, slot, i => (byte)(at + 12 + i));
            Fill(image, Fw07.HardAutomatic, slot, i => (byte)(at + 18 + i));
        }
        var m = Fw07.Boot(image);
        // The lookup's axis turns the gear byte into the cell; slot 1 gives the cells to compare with.
        foreach (var automatic in new[] { false, true })
        for (var gear = 0; gear < 6; gear++)
        {
            m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot1);
            var one = Limits(m, automatic, gear);
            Assert.InRange(one.Soft, automatic ? 112 : 100, automatic ? 117 : 105);
            Assert.Equal(one.Soft + 6, one.Hard);
            for (var slot = 1; slot < 3; slot++)
            {
                m.Bus.Poke16(Fw07.SlotWord, Slots[slot]);
                Assert.Equal((one.Soft + 30 * slot, one.Hard + 30 * slot), Limits(m, automatic, gear));
            }
            m.Bus.Poke16(Fw07.SlotWord, 0);
            Assert.Equal(one, Limits(m, automatic, gear));
        }
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void TheLiveLimiterStartsFromTheCodedGearboxAndActsOnIt(string build)
    {
        var image = Fw07.Image(build);
        foreach (var slot in Fw07.IsSwitched(build) ? new[] { 1, 3 } : [1])
        foreach (var automatic in new[] { false, true })
        {
            var (manualAt, automaticAt) = slot == 1 ? (Fw07.SoftManual.One, Fw07.SoftAutomatic.One) : (Fw07.SoftManual.Three, Fw07.SoftAutomatic.Three);
            var tagged = image.ToArray();
            for (var i = 0; i < 6; i++) (tagged[manualAt + i], tagged[automaticAt + i]) = ((byte)(200 + i), (byte)(180 + i));
            var m = Fw07.Boot(tagged);
            if (slot != 1) m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
            m.Bus.Poke16(0xFD9C, (ushort)(automatic ? 1 : 0));
            if (slot == 1) Fw07.Accept(Command(m, Open())); else Fw07.OpenSlot(m, slot);
            Assert.Equal(Enumerable.Range(automatic ? 180 : 200, 6).Select(i => (byte)i), Read(m, 0x41FD8, 6));
            var flashed = Limits(m, automatic, 2);

            // One patch changes the six limits and switches the live limiter on.
            byte[] live = [150, 151, 152, 153, 154, 155, 10, 0x80];
            Fw07.Accept(Command(m, Patch(255, 0, live, Revision(m))));
            var changed = Limits(m, automatic, 2);
            Assert.InRange(changed.Soft, 150, 155);
            Assert.Equal(flashed.Hard, changed.Hard);
            Fw07.Accept(Mutate(m, LiveOverlay.Revert()));
            Assert.Equal(flashed, Limits(m, automatic, 2));
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void TheCutTypeFollowsTheSlotWithAndWithoutTheApp(string build)
    {
        foreach (var cuts in new byte[][] { [0, 1, 0], [1, 0, 1] })
        foreach (var app in new[] { false, true })
        {
            var image = Fw07.Image(build);
            for (var slot = 0; slot < 3; slot++) Fill(image, Fw07.CutType, slot, _ => cuts[slot]);
            for (var slot = 0; slot < 3; slot++)
            {
                var m = Fw07.Boot(image.ToArray());
                m.Bus.Poke16(Fw07.SlotWord, Slots[slot]);
                if (app) Fw07.OpenSlot(m, slot + 1);
                PutByte(m, 0x4007F, 0);
                m.Bus.Poke16(0xFD0A, 0);
                m.Bus.Poke16(0xFD9A, 0);
                // 0A:A3AC reads the type: 0 goes on to the fuel cut at 0B:A296, 1 to the ignition cut at 0A:A3B6.
                m.Cpu.SetR(0, 0xF780);
                m.Cpu.Jump(0x0A, 0xA3A8);
                m.Run(20_000, x => x.Cpu.Address is 0xBA296 or 0xAA3B6);
                Assert.Equal(cuts[slot] == 0 ? 0xBA296u : 0xAA3B6u, m.Cpu.Address);
                Assert.Equal(0xF780, m.Cpu.R(0));
                if (app) Assert.Equal(cuts[slot] * 0x41, Byte(m, 0x41FDF) & 0x41);
            }
        }
    }

    static byte[] Words(int bytes, int seed)
    {
        var data = new byte[bytes];
        for (var i = 0; i < bytes; i += 2) BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i), (ushort)(seed * 7919 + i * 211));
        return data;
    }

    /// <summary>
    /// The four pedal tables through the stock calls, against the original program reading the same bytes: the slot the
    /// pedal follows from flash in every state of the overlay, and the live copy before any slot.
    /// </summary>
    [Fw07Theory, MemberData(nameof(Builds))]
    public void ThePedalTablesFollowThePedalSlotWithStockRegisters(string build)
    {
        var donor = Environment.GetEnvironmentVariable("MS43_X001_BIN");
        if (string.IsNullOrEmpty(donor)) return;
        var (original, image) = (File.ReadAllBytes(donor), Fw07.Image(build));
        var switched = Fw07.IsSwitched(build);
        foreach (var (id, places, site, descriptor) in Fw07.PedalTables)
        foreach (var slot in switched ? new[] { 0, 1, 2 } : [0])
        foreach (var state in new[] { "cold", "absent", "indexed", "off", "live" })
        {
            var at = slot switch { 0 => places.One, 1 => places.Two, _ => places.Three };
            var (flash, copy) = (Words(places.Bytes, id + slot), Words(places.Bytes, 1000 + id));
            var (overlay, reference) = (image.ToArray(), original.ToArray());
            flash.CopyTo(overlay, at);
            flash.CopyTo(reference, at);
            var pointer = state == "live" ? 0x41B90 : at;
            if (descriptor is { } d)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(reference.AsSpan(d), (ushort)(pointer & 0x3FFF));
                BinaryPrimitives.WriteUInt16LittleEndian(reference.AsSpan(d + 2), (ushort)(pointer >> 14));
            }
            var actual = Direct(overlay, image.AsSpan(site, 4).ToArray());
            var expected = Direct(reference, original.AsSpan(site, 4).ToArray());
            foreach (var m in new[] { actual, expected })
            {
                // The slot itself is another one: only the pedal's counts here.
                m.Bus.Poke16(Fw07.SlotWord, Slots[(slot + 1) % 3]);
                m.Bus.Poke16(Fw07.PedalSlot, Slots[slot]);
                m.Bus.Poke16(0xE6B0, state == "cold" ? (ushort)0 : (ushort)0xC0E0);
                m.Bus.Xram[0x6DB] = 255;
                m.Bus.Poke16(0xF900, 2);
                m.Bus.Poke16(0xFD2C, 0x0400);
                copy.CopyTo(m.Bus.ExternalRam, 0x1B90);
                if (state is "off" or "live") { m.Bus.Poke16(0xE6D8, (ushort)(id << 8 | (state == "live" ? 3 : 2))); m.Bus.Poke16(0xE6DA, 0xFF00); }
                if (state == "indexed")
                {
                    m.Bus.Xram[0x6DB] = 48;
                    m.Bus.Poke16(0xE7A0, 3);
                    m.Bus.Xram.AsSpan(0x7A8, 28).Clear();
                    m.Bus.Xram[0x7A8] = 1;
                }
            }
            for (var sample = 0; sample < 8; sample++)
            {
                foreach (var m in new[] { actual, expected })
                {
                    for (var r = 1; r < 16; r++) m.Cpu.SetR(r, (ushort)(0x9100 + r * 19));
                    m.Cpu.SetR(0, 0xF780);
                    m.Cpu.Psw = (ushort)(0x0040 | sample);
                    if (descriptor is { } file)
                    {
                        m.Cpu.SetR(12, (ushort)(0x4000 + (file & 0x3FFF)));
                        m.Cpu.SetR(13, new ushort[] { 0, 12, 64, 140, 255, 1000, 32768, 65535 }[sample]);
                        m.Cpu.SetR(14, new ushort[] { 0, 20, 96, 180, 255, 2500, 32768, 65535 }[sample]);
                    }
                    else
                    {
                        var given = ReferenceEquals(m, expected) ? pointer : places.One;
                        m.Cpu.SetR(12, (ushort)(given & 0x3FFF));
                        m.Cpu.SetR(13, (ushort)(given >> 14));
                        var last = sample == 7;
                        m.Bus.Poke16(0xFB6A, (ushort)((last ? 11 : sample) << 8));
                        m.Bus.Poke16(0xFB6C, (ushort)(12 << 8 | (last ? 11 : sample)));
                        m.Bus.Poke16(0xE390, (ushort)(last || sample % 3 == 0 ? 0 : 0x4000));
                        m.Bus.Poke16(0xE392, (ushort)(last || sample % 2 == 0 ? 0 : 0x2000));
                    }
                }
                Execute(expected);
                Execute(actual);
                var where = $"id {id} slot {slot + 1} {state} sample {sample}";
                for (var r = 0; r < 16; r++) Assert.True(expected.Cpu.R(r) == actual.Cpu.R(r), $"{where} R{r}: {expected.Cpu.R(r):X4}, {actual.Cpu.R(r):X4}");
                Assert.True(expected.Cpu.Psw == actual.Cpu.Psw, $"{where} PSW: {expected.Cpu.Psw:X4}, {actual.Cpu.Psw:X4}");
                Assert.Equal(expected.Cpu.Sp, actual.Cpu.Sp);
                for (var dpp = 0; dpp < 4; dpp++) Assert.Equal(expected.Cpu.Dpp(dpp), actual.Cpu.Dpp(dpp));
                Assert.Equal(expected.Sfrs.Read16(0xFE0C), actual.Sfrs.Read16(0xFE0C));
                Assert.Equal(expected.Sfrs.Read16(0xFE0E), actual.Sfrs.Read16(0xFE0E));
            }
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void ThePedalTakesTheNewSlotOnlyOnceNothingAsksForTorque(string build)
    {
        var m = Fw07.Boot(Fw07.Image(build));
        m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot1);
        m.Bus.Poke16(Fw07.PedalSlot, Fw07.Slot1);
        void Expect(ushort pedal) { Fw07.SwitchTick(m, 3); Assert.Equal(pedal, m.Bus.Peek16(Fw07.PedalSlot)); }
        m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot3);
        m.Bus.Poke16(0xFD44, 0);                // the pedal or cruise control asks for torque
        Expect(Fw07.Slot1);
        m.Bus.Poke16(0xFD44, 8);                // released, but traction control or the gearbox intervenes
        PutByte(m, 0xFB58, 1);
        Expect(Fw07.Slot1);
        PutByte(m, 0xFB58, 0);
        foreach (var asked in new byte[] { 2, 5 })   // the torque arbitration: raised by traction control, set by the gearbox
        {
            PutByte(m, Fw07.Torque, asked);
            Expect(Fw07.Slot1);
        }
        PutByte(m, Fw07.Torque, 3);             // a limit asks for nothing
        Expect(Fw07.Slot3);
        PutByte(m, Fw07.Torque, 0);
        m.Bus.Poke16(0xFD44, 0);
        Expect(Fw07.Slot3);
        m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot2);
        m.Bus.Poke16(0xF900, 0);                // engine stopped: at once
        Expect(Fw07.Slot2);
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void ThePedalTablesLoadAndWatchTheActiveSlotOnceThePedalFollowsIt(string build)
    {
        var image = Fw07.Image(build);
        foreach (var (id, places, _, _) in Fw07.PedalTables)
        {
            Words(places.Bytes, id).CopyTo(image, places.Two);
            Words(places.Bytes, id + 1).CopyTo(image, places.Three);
        }
        var m = Fw07.Boot(image);
        m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot3);
        m.Bus.Poke16(Fw07.PedalSlot, Fw07.Slot1);
        Fw07.OpenSlot(m, 3);
        foreach (var (id, _, _, _) in Fw07.PedalTables) Assert.Equal([0xB1, 15], Mutate(m, Load(id, 0)));
        Fw07.Accept(Mutate(m, Load(0, 0)));     // every other table loads meanwhile
        Fw07.Accept(Mutate(m, LiveOverlay.Revert()));
        m.Bus.Poke16(Fw07.PedalSlot, Fw07.Slot3);
        foreach (var (id, places, _, _) in Fw07.PedalTables)
        {
            Fw07.Accept(Mutate(m, Load(id, 0)));
            Assert.Equal(Words(places.Bytes, id + 1), m.Bus.ExternalRam.AsSpan(0x1B90, places.Bytes).ToArray());
            Fw07.Accept(Mutate(m, LiveOverlay.Revert()));
            Fw07.Accept(Watch(m, (uint)places.One));
            Assert.Equal(places.Three, (m.Bus.Peek16(WPage) << 14) + m.Bus.Peek16(WOff));
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void EverySettingsGroupLoadsTheActiveSlotsBytes(string build)
    {
        var image = Fw07.Image(build);
        int[] groups = [124, 125, 126, 138, 139, 140, 141, 142];
        // Different settings in every slot, all within the limits the firmware checks when a group goes live.
        for (var slot = 1; slot <= 3; slot++)
        {
            void Set(int id, params (int At, int Value)[] bytes)
            {
                foreach (var (at, value) in bytes) image[Fw07.GroupByte(id, at, slot)] = (byte)value;
            }
            for (var id = 124; id <= 126; id++) Set(id, [.. Enumerable.Range(1, 6).Select(at => (at, 40 * slot + 7 * at + id))]);
            Set(124, (0, slot - 1), (7, 90 + slot));
            Set(125, (0, slot - 1), (7, 60 + slot));
            Set(138, (0, 3 - slot), (1, 10 * slot), (3, 100 + slot), (6, 20 * slot));
            Set(140, (0, slot == 2 ? 1 : 0), (2, 20 + slot), (4, 5 + slot), (5, 100 + slot), (6, 10 + slot));
            Set(141, (3, slot & 1), (4, 11 + slot), (5, 10 + slot), (6, slot));
            Set(142, (0, 200 + slot), (1, 110 + slot), (2, 80 + slot), (3, 60 + slot));
        }
        for (var slot = 1; slot <= 3; slot++)
        {
            var m = Fw07.Boot(image.ToArray());
            m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
            Fw07.OpenSlot(m, slot);
            foreach (var id in groups)
            {
                Fw07.Accept(Mutate(m, Load(id, 1040)));
                var expected = Enumerable.Range(0, 8).Select(at => image[Fw07.GroupByte(id, at, slot)]).ToArray();
                Assert.Equal(expected, m.Bus.Xram.AsSpan(0x6E0, 8).ToArray());
                // The bytes the group was loaded with pass its own limits, so it can go live as it is.
                Fw07.Accept(Mutate(m, LiveOverlay.On(id, LiveOverlay.Crc32(expected))));
                Fw07.Accept(Mutate(m, LiveOverlay.Revert()));
            }
        }
    }

    /// <summary>A flashed switch per slot starts the pops window and the blip in that slot only.</summary>
    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void PopsAndTheBlipRunInTheSlotsThatHaveThemOn(string build)
    {
        var image = Fw07.Image(build);
        image[Fw07.GroupByte(138, 0, 2)] = 1;
        image[Fw07.GroupByte(140, 0, 3)] = 1;
        for (var slot = 1; slot <= 3; slot++)
        {
            var m = Fw07.Boot(image.ToArray());
            m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
            PutByte(m, 0x4007F, 140);           // 4,480 rpm, 90 km/h, warm
            PutByte(m, 0x4047F, 90);
            PutByte(m, 0x40433, 180);
            m.Bus.Poke16(0xFD2C, 0x0800);       // overrun
            m.Bus.Poke16(0xFD2E, 0x2000);       // the stock request to cut the fuel
            m.Cpu.SetR(0, 0xF780);
            m.Cpu.Jump(0x0A, 0xA7BC);
            m.Run(100_000, x => x.Cpu.Address is 0xAA7C8 or 0xAB0F2);
            Assert.Equal(slot == 2, Flag(m, 3));
            Assert.Equal(slot == 2 ? 0xAB0F2u : 0xAA7C8u, m.Cpu.Address);

            m = Fw07.Boot(image.ToArray());
            m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
            PutByte(m, 0x401AE, 4);
            PutByte(m, 0x4047F, 90);
            PutByte(m, 0x4007F, 60);
            PutByte(m, 0x40433, 180);
            m.Bus.Poke16(0xFD2E, 0);
            PopsWindowTests.Tick(m);
            m.Bus.Poke16(0xFD2E, 0x58);         // clutch and both brake switches
            PopsWindowTests.Tick(m);
            Assert.Equal(slot == 3, Flag(m, BlipOn));
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void TheFuelSubstitutesFollowTheSlotAndASensorStillWins(string build)
    {
        var image = Fw07.Image(build);
        for (var slot = 0; slot < 3; slot++) Fill(image, Fw07.Fuel, slot, i => (byte)(0x80 + 0x10 * slot + i));
        foreach (var slot in new[] { 0, 1, 2 })
        {
            var m = Fw07.Boot(image.ToArray());
            m.Bus.Poke16(Fw07.SlotWord, Slots[slot]);
            // 0C:41EC to 0C:4306: c_conf_ff is 0, so the four factors come from the substitutes, less 80h.
            Fw07.Run(m, 0xC41EC, 0xC4306);
            Assert.Equal(Enumerable.Range(0, 4).Select(i => (byte)(0x10 * slot + i)), Read(m, 0x40483, 4));
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void TheAppChangesTheSlotAndEveryReasonToWaitIsNamed(string build)
    {
        var m = Fw07.Boot(Fw07.Image(build));
        Fw07.SwitchTick(m);
        Fw07.OpenSlot(m, 1);
        m.Bus.Poke16(0xE0E4, 900);
        void Refused(byte reason, Action<Machine> hold, Action<Machine> release)
        {
            hold(m);
            Assert.Equal([0xB1, reason], Fw07.SelectSlot(m, 2));
            Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
            release(m);
        }
        void Bit(byte reason, uint word, int bit) => Refused(reason, x => x.Bus.Poke16(word, (ushort)(1 << bit)), x => x.Bus.Poke16(word, 0));

        foreach (var slot in new[] { 0, 1, 4, 255 }) Assert.Equal([0xB1, 4], Fw07.SelectSlot(m, slot));
        Refused(14, x => PutByte(x, 0xE0FF, 50), x => PutByte(x, 0xE0FF, 49));
        foreach (var bit in new[] { 0, 1, 2, 3, 8 }) Bit(15, 0xFDF8, bit);          // launch, no-lift, anti-lag, pops, blip
        Bit(15, 0xFD18, 2);                                                        // cruise control holds a speed
        Bit(15, 0xFD40, 8); Bit(15, 0xFD9A, 15); Bit(15, 0xFD50, 0);                // the rev cuts
        foreach (var bit in new[] { 7, 8, 9 }) Bit(15, 0xFDAC, bit);
        Refused(15, x => x.Bus.Poke16(Fw07.Menu, 2), x => x.Bus.Poke16(Fw07.Menu, 0));
        Fw07.Accept(Mutate(m, Load(0, 0)));
        Assert.Equal([0xB1, 7], Fw07.SelectSlot(m, 2));
        Fw07.Accept(Mutate(m, LiveOverlay.Revert()));
        Assert.NotEqual(0xA0, Command(m, [0x6D, 13, 2])[0]);                        // no session, no revision

        Assert.Equal([0xA0, 2], Fw07.SelectSlot(m, 2));
        Assert.Equal(Fw07.Slot2, m.Bus.Peek16(Fw07.SlotWord));
        Assert.Equal(0xA2, Byte(m, Fw07.Kept + 1));
        Assert.Equal(0, Byte(m, Fw07.Kept));
        Assert.Equal(0, m.Bus.Peek16(0xE6B0));                                      // the old session is over
        Assert.NotEqual(0xA0, Fw07.SelectSlot(m, 3)[0]);
        Fw07.OpenSlot(m, 2);
        Assert.Equal([0xA0, 3], Fw07.SelectSlot(m, 3));
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void ASlotForAnotherFuelWaitsForTheEngineToStop(string build)
    {
        foreach (var at in new[] { 0, 1, 2, 3 })
        foreach (var target in new[] { 2, 3 })
        {
            var image = Fw07.Image(build);
            image[(target == 2 ? Fw07.Fuel.Two : Fw07.Fuel.Three) + at] ^= 0x20;
            var m = Fw07.Boot(image.ToArray());
            Fw07.SwitchTick(m);
            Fw07.OpenSlot(m, 1);
            m.Bus.Poke16(0xE0E4, 1);
            Assert.Equal([0xB1, 16], Fw07.SelectSlot(m, target));
            Assert.Equal([0xA0, (byte)(5 - target)], Fw07.SelectSlot(m, 5 - target));
            Fw07.OpenSlot(m, 5 - target);
            Assert.Equal([0xB1, 16], Fw07.SelectSlot(m, target));
            m.Bus.Poke16(0xE0E4, 0);
            Assert.Equal([0xA0, (byte)target], Fw07.SelectSlot(m, target));
            Fw07.OpenSlot(m, target);
            m.Bus.Poke16(0xE0E4, 900);
            Assert.Equal([0xB1, 16], Fw07.SelectSlot(m, 1));

            image[0x70DF8] = 1;                 // a flex-fuel sensor: the substitutes are for its failure only
            m = Fw07.Boot(image);
            Fw07.SwitchTick(m);
            Fw07.OpenSlot(m, 1);
            m.Bus.Poke16(0xE0E4, 900);
            m.Bus.Poke16(0xFDFA, 4);            // it has failed, so they are in use
            Assert.Equal([0xB1, 16], Fw07.SelectSlot(m, target));
            m.Bus.Poke16(0xFDFA, 0);
            Assert.Equal([0xA0, (byte)target], Fw07.SelectSlot(m, target));
        }
    }

    /// <summary>
    /// Against the limits the stock limiter itself finds in the target slot, for each gear and gearbox. The tables of the
    /// other gearbox would refuse every rpm, so reading one of them shows.
    /// </summary>
    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void ASlotThatWouldCutTheEngineWaitsForTheRpmToDrop(string build)
    {
        foreach (var automatic in new[] { false, true })
        foreach (var target in new[] { 1, 2, 3 })
        foreach (var lowerHard in new[] { false, true })
        {
            var (soft, hard) = automatic ? (Fw07.SoftAutomatic, Fw07.HardAutomatic) : (Fw07.SoftManual, Fw07.HardManual);
            var (otherSoft, otherHard) = automatic ? (Fw07.SoftManual, Fw07.HardManual) : (Fw07.SoftAutomatic, Fw07.HardAutomatic);
            var image = Fw07.Image(build);
            for (var slot = 0; slot < 3; slot++)
            {
                foreach (var table in new[] { soft, hard }) Fill(image, table, slot, _ => 250);
                foreach (var table in new[] { otherSoft, otherHard }) Fill(image, table, slot, _ => 1);
            }
            Fill(image, lowerHard ? hard : soft, target - 1, i => (byte)(100 + 10 * i));
            var (m, from) = (Fw07.Boot(image), target == 1 ? 2 : 1);
            void Back()
            {
                m.Bus.Poke16(Fw07.SlotWord, Slots[from - 1]);
                Fw07.OpenSlot(m, from);
            }
            m.Bus.Poke16(Fw07.Rpm, 3000);
            foreach (var gear in new[] { 0, 1, 2, 3, 4, 5, 9 })
            {
                m.Bus.Poke16(Fw07.SlotWord, Slots[target - 1]);
                var at = Limits(m, automatic, gear);
                var limit = Math.Min(at.Soft, at.Hard);
                Assert.Equal(100 + 10 * Math.Min(gear, 5), limit);
                Back();
                foreach (var rpm in new[] { limit, limit + 1, 255 })
                {
                    PutByte(m, Fw07.Rpm32, (byte)rpm);
                    Assert.Equal([0xB1, 17], Fw07.SelectSlot(m, target));
                    Assert.Equal(Slots[from - 1], m.Bus.Peek16(Fw07.SlotWord));
                }
                PutByte(m, Fw07.Rpm32, (byte)(limit - 1));
                Assert.Equal([0xA0, (byte)target], Fw07.SelectSlot(m, target));
            }
            Back();
            m.Bus.Poke16(0xF900, 0);                // engine stopped: nothing to cut
            PutByte(m, Fw07.Rpm32, 255);
            Assert.Equal([0xA0, (byte)target], Fw07.SelectSlot(m, target));
        }
    }

    /// <summary>
    /// The program of 0.7 with a calibration written on its own: erased where an original MS43X001 has nothing, an earlier
    /// version's layout 1, and each byte of the stamp damaged.
    /// </summary>
    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void ACalibrationWithoutSlotBanksKeepsTheEcuOnSlot1(string build)
    {
        var damages = new List<Action<byte[]>> { i => i.AsSpan(0x71400, 0x1530).Fill(0xFF), i => i[0x71474] = 1 };
        for (var at = 0x71470; at < 0x71475; at++) { var place = at; damages.Add(i => i[place] ^= 0x40); }
        foreach (var damage in damages)
        {
            var image = Fw07.Image(build);
            damage(image);
            var m = Fw07.Boot(image);
            m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot3);
            m.Bus.Poke16(Fw07.Copy, Fw07.Slot3);
            m.Bus.Poke16(Fw07.CopyCheck, unchecked((ushort)~Fw07.Slot3));
            Fw07.StartUp(m);
            Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
            Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.PedalSlot));
            Assert.Equal(0, m.Bus.Peek16(Fw07.Show));
            Assert.Equal(0xA1, Byte(m, Fw07.Kept + 1));
            Fw07.OpenSlot(m, 1);
            foreach (var slot in new[] { 2, 3 }) Assert.Equal([0xB1, 18], Fw07.SelectSlot(m, slot));

            // Neither menu opens: + held on the wheel, then both brake switches with the engine stopped.
            PutByte(m, Fw07.WheelKey, 2);
            Fw07.SwitchTick(m, 250);
            Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));
            m.Bus.Poke16(0xF900, 0);
            m.Bus.Poke16(0xFD2E, 0x18);
            Fw07.SwitchTick(m, 550);
            Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));
            Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
        }
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void AtStartUpTheRamWinsThenTheCheckedCopy(string build)
    {
        ushort Start(ushort ram, ushort copy, ushort check)
        {
            var m = Fw07.Boot(Fw07.Image(build));
            m.Bus.Poke16(Fw07.SlotWord, ram);
            m.Bus.Poke16(Fw07.Copy, copy);
            m.Bus.Poke16(Fw07.CopyCheck, check);
            Fw07.StartUp(m);
            var slot = m.Bus.Peek16(Fw07.SlotWord);
            Assert.Equal(slot, m.Bus.Peek16(Fw07.PedalSlot));
            Assert.Equal(slot, m.Bus.Peek16(Fw07.Copy));
            Assert.Equal((ushort)~slot, m.Bus.Peek16(Fw07.CopyCheck));
            Assert.Equal(slot - 0xA500 + 0xA1, Byte(m, Fw07.Kept + 1));
            return slot;
        }
        foreach (var slot in Slots)
        {
            Assert.Equal(slot, Start(0, slot, (ushort)~slot));                  // a reset: the start-up memory test cleared the slot
            Assert.Equal(slot, Start(slot, Fw07.Slot2, unchecked((ushort)~Fw07.Slot2)));
            Assert.Equal(Fw07.Slot1, Start(0, slot, (ushort)(~slot ^ 0x100)));  // power was lost
        }
        Assert.Equal(Fw07.Slot1, Start(0, 0xA503, unchecked((ushort)~0xA503)));
        Assert.Equal(Fw07.Slot1, Start(0, 0, 0));
        Assert.Equal(Fw07.Slot1, Start(0, 0, 0xFFFF));
    }

    /// <summary>The steering-wheel menu of firmware 0.5 on, with what 0.7 makes it wait for.</summary>
    [Fw07WheelFact]
    public void TheWheelWaitsForACutTheRpmAndTheFuel()
    {
        void Ticks(Machine m, int count, byte key = 7) { PutByte(m, Fw07.WheelKey, key); Fw07.SwitchTick(m, count); }
        void Choose(Machine m)
        {
            Ticks(m, 200, 2); Ticks(m, 1);      // open, one step forward, hold to confirm
            Ticks(m, 3, 2); Ticks(m, 1);
            Ticks(m, 99, 2);
        }
        var m = Fw07.Boot(Fw07.Image("MS43_FW07_BIN"));
        Ticks(m, 1);
        m.Bus.Poke16(0xFD9A, 0x8000);
        Choose(m);
        Ticks(m, 20, 2);
        Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
        Assert.Equal(3, m.Bus.Peek16(Fw07.Menu));
        m.Bus.Poke16(0xFD9A, 0);
        Ticks(m, 1);
        Assert.Equal(Fw07.Slot2, m.Bus.Peek16(Fw07.SlotWord));
        Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));

        var image = Fw07.Image("MS43_FW07_BIN");
        Fill(image, Fw07.SoftManual, 1, _ => 100);
        m = Fw07.Boot(image);
        Ticks(m, 1);
        PutByte(m, Fw07.Rpm32, 100);            // at slot 2's limit
        Choose(m);
        Ticks(m, 20, 2);
        Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
        Assert.Equal(3, m.Bus.Peek16(Fw07.Menu));
        PutByte(m, Fw07.Rpm32, 99);
        Ticks(m, 1);
        Assert.Equal(Fw07.Slot2, m.Bus.Peek16(Fw07.SlotWord));

        image = Fw07.Image("MS43_FW07_BIN");
        image[Fw07.Fuel.Two] ^= 0x20;
        m = Fw07.Boot(image);
        Ticks(m, 1);
        m.Bus.Poke16(0xE0E4, 900);
        Choose(m);
        Ticks(m, 2, 2);
        Assert.Equal(Fw07.Slot1, m.Bus.Peek16(Fw07.SlotWord));
        Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));
        m.Bus.Poke16(0xE0E4, 0);
        Ticks(m, 1);
        Choose(m);
        Ticks(m, 2, 2);
        Assert.Equal(Fw07.Slot2, m.Bus.Peek16(Fw07.SlotWord));
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void TheTachometerShowsTheKeptSlotOnlyUntilItsTimeIsUpOrTheEngineTurns(string build)
    {
        var m = Fw07.Boot(Fw07.Image(build));
        m.Bus.Poke16(0xF900, 0);
        for (var slot = 1; slot <= 3; slot++)
        {
            m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
            m.Bus.Poke16(Fw07.Show, 150);
            Fw07.SwitchTick(m, 149);
            Assert.Equal(slot * 1000, Fw07.Tachometer(m));
            Fw07.SwitchTick(m);
            Assert.Equal(0, Fw07.Tachometer(m));
        }
        m.Bus.Poke16(Fw07.Show, 150);
        m.Bus.Poke16(0xE0E4, 180);
        Fw07.SwitchTick(m);
        Assert.Equal(180, Fw07.Tachometer(m));
        m.Bus.Poke16(0xE0E4, 0);
        Assert.Equal(0, Fw07.Tachometer(m));
    }

    // ---- launch control ----

    /// <summary>One slot for a single-slot build, the first and the last for the others.</summary>
    static int[] Some(string build) => Fw07.IsSwitched(build) ? [1, 3] : [1];

    static Machine InSlot(byte[] image, int slot)
    {
        var m = Fw07.Boot(image.ToArray());
        m.Bus.Poke16(Fw07.SlotWord, Slots[slot - 1]);
        return m;
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void LaunchControlIsArmedByTheContactOfItsSlotAndEndsAsBefore(string build)
    {
        foreach (var slot in Some(build))
        foreach (var brake in new[] { false, true })
        foreach (var mode in new byte[] { 0, 1, 2 })
        {
            var image = Fw07.Image(build);
            for (var s = 1; s <= (Fw07.IsSwitched(build) ? 3 : 1); s++)
            {
                // The other slots say the opposite, so reading the wrong one shows.
                image[Fw07.GroupByte(124, 0, s)] = s == slot ? mode : (byte)(mode == 0 ? 1 : 0);
                image[Fw07.GroupByte(124, 1, s)] = 30;      // ends at 30 km/h
                image[Fw07.GroupByte(124, 2, s)] = 100;     // pedal threshold
                image[Fw07.GroupByte(139, 0, s)] = (byte)(s == slot == brake ? 1 : 0);
            }
            var m = InSlot(image, slot);
            void Check(ushort switches, bool expected, byte speed = 0, byte pedal = 100, bool cruise = true)
            {
                OverlayFeatureTests.Inputs(m, speed, pedal, sport: cruise);
                m.Bus.Poke16(0xFD2E, switches);
                Fw07.Run(m, 0xBFCF2, 0xBFD42, 20_000);
                Assert.Equal(switches, m.Bus.Peek16(0xFD2E));
                Assert.Equal(expected, Flag(m, 0));
            }
            const ushort clutch = 0x40, one = 0x08, other = 0x10, both = 0x18;
            var (arms, never) = brake ? (both, clutch) : (clutch, both);
            Check(0, false);
            Check(one, false);
            Check(other, false);
            Check(never, false);
            Check(arms, false, speed: 1);
            Check(arms, false, pedal: 99);
            if (mode == 2) Check(arms, false, cruise: false);
            Check(arms, mode != 0);
            Check(0, mode != 0, speed: 29);                 // the brake released: it holds until the car is at speed
            Check(0, false, speed: 30);
            Check(arms, mode != 0);
            Check(0, false, pedal: 99);
        }
    }

    /// <summary>The dispatcher of the three launch features, from its stock call at 0D:8754.</summary>
    static int Features(Machine m, bool automatic, ushort switches, byte speed = 0, byte pedal = 100, byte cruise = 0)
    {
        OverlayFeatureTests.Inputs(m, speed, pedal, cruise: cruise);
        m.Bus.Poke16(0xFD2E, switches);
        m.Bus.Poke16(0xFD9C, (ushort)(automatic ? 1 : 0));
        Fw07.Run(m, 0xD8754, 0xD8758, 40_000);
        return m.Bus.Peek16(Flags) & 7;
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void AnAutomaticLaunchesOnTheBrakeAndNeverRunsNoLiftShift(string build)
    {
        const ushort clutch = 0x40, both = 0x18, all = 0x58;
        foreach (var slot in Some(build))
        {
            var image = Fw07.Image(build);
            for (var s = 1; s <= (Fw07.IsSwitched(build) ? 3 : 1); s++)
            {
                (image[Fw07.GroupByte(124, 0, s)], image[Fw07.GroupByte(124, 1, s)], image[Fw07.GroupByte(124, 2, s)]) = (1, 30, 100);
                (image[Fw07.GroupByte(125, 0, s)], image[Fw07.GroupByte(125, 1, s)], image[Fw07.GroupByte(125, 2, s)]) = (1, 10, 50);
                image[Fw07.GroupByte(139, 0, s)] = (byte)(s == slot ? 1 : 0);
            }
            var m = InSlot(image, slot);
            Assert.Equal(0, Features(m, true, clutch));
            Assert.Equal(1, Features(m, true, both));
            Assert.Equal(1, Features(m, true, 0));
            // It ends at 30 km/h with the pedal down and the bit no-lift shift reads set: the P/N switch here, the clutch on a manual.
            Assert.Equal(0, Features(m, true, clutch, speed: 30));
            Assert.Equal(0, Features(m, true, clutch, speed: 30));
            Assert.Equal(1, Features(m, false, both));
            Assert.Equal(2, Features(m, false, clutch, speed: 30));
            Assert.Equal(0, Features(m, false, 0, speed: 30));
            if (slot == 1 && !Fw07.IsSwitched(build)) continue;

            m.Bus.Poke16(Fw07.SlotWord, Fw07.Slot2);            // armed by the clutch: as stock, never on an automatic
            Assert.Equal(0, Features(m, true, all));
            Assert.Equal(1, Features(m, false, all));
        }
    }

    /// <summary>With the clutch as contact the dispatcher and the features do what the original program does.</summary>
    [Fw07Theory, MemberData(nameof(Builds))]
    public void WithTheClutchTheLaunchFeaturesMatchTheOriginalProgram(string build)
    {
        var donor = Environment.GetEnvironmentVariable("MS43_X001_BIN");
        if (string.IsNullOrEmpty(donor)) return;
        var random = new Random(7);
        var seen = new HashSet<(bool, int)>();
        for (var tune = 0; tune < 24; tune++)
        {
            var settings = new byte[23];                        // 1343h belongs to the overboost settings
            random.NextBytes(settings);
            // Modes, then speeds and pedal thresholds the inputs below cross.
            foreach (var at in new[] { 0, 8 }) (settings[at], settings[at + 1], settings[at + 2]) = ((byte)random.Next(3), (byte)random.Next(4), (byte)random.Next(4));
            (settings[16], settings[17]) = ((byte)random.Next(2), (byte)random.Next(4));
            var machines = new[] { File.ReadAllBytes(donor), Fw07.Image(build) }.Select(image =>
            {
                settings.CopyTo(image, 0x7132C);
                return Fw07.Boot(image);
            }).ToArray();
            machines[1].Bus.Poke16(Fw07.SlotWord, Fw07.Slot1);
            for (var step = 0; step < 120; step++)
            {
                var (automatic, switches, speed, pedal, key, sport, rpm) = (tune % 2 == 1, (ushort)(random.Next(8) << 3 | random.Next(2) << 6),
                    (byte)random.Next(4), (byte)random.Next(4), (byte)random.Next(8), (ushort)(random.Next(2) << 1), (byte)random.Next(256));
                var results = machines.Select(m =>
                {
                    OverlayFeatureTests.Inputs(m, speed, pedal, cruise: key, rpm: rpm);
                    m.Bus.Poke16(0xFD18, sport);
                    m.Bus.Poke16(0xFD2E, switches);
                    m.Bus.Poke16(0xFD9C, (ushort)(automatic ? 1 : 0));
                    m.Bus.Poke16(0xFD2A, 0);
                    m.Bus.Poke16(0xE3B0, 0);
                    Fw07.Run(m, 0xD8754, 0xD8758, 40_000);
                    return (Active: m.Bus.Peek16(Flags) & 7, Limit: Byte(m, 0x400BE), Bit: m.Bus.Peek16(0xFD2A), Time: m.Bus.Peek16(0xE3B0));
                }).ToArray();
                Assert.Equal(results[0], results[1]);
                seen.Add((automatic, results[0].Active));
            }
        }
        foreach (var (automatic, active) in new[] { (false, 0), (false, 1), (false, 2), (false, 4), (true, 0), (true, 4) })
            Assert.Contains((automatic, active), seen);
        Assert.DoesNotContain((true, 1), seen);
        Assert.DoesNotContain((true, 2), seen);
    }

    /// <summary>Flash that was never written reads as the stock behaviour: the clutch, and no launch rpm from the wheel.</summary>
    [Fw07Theory, MemberData(nameof(Builds))]
    public void ErasedLaunchSettingsLeaveTheClutchAndTheWheelAlone(string build)
    {
        foreach (var slot in Some(build))
        {
            var image = Fw07.Image(build);
            (image[Fw07.GroupByte(124, 0, slot)], image[Fw07.GroupByte(124, 1, slot)], image[Fw07.GroupByte(124, 2, slot)]) = (1, 30, 100);
            for (var at = 0; at < 8; at++) image[Fw07.GroupByte(139, at, slot)] = 0xFF;
            var m = InSlot(image, slot);
            Assert.Equal(0, Features(m, true, 0x18));
            Assert.Equal(0, Features(m, false, 0x18));
            Assert.Equal(1, Features(m, false, 0x40));
            m.Bus.Poke16(Fw07.Rpm, 3000);
            foreach (var key in new byte[] { 7, 2, 7, 2, 7 }) { PutByte(m, Fw07.WheelKey, key); PopsWindowTests.Tick(m); }
            Assert.Equal(0, Byte(m, Fw07.LaunchOffset));
        }
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void TheLaunchLimitHoldsOnBothGearboxes(string build)
    {
        foreach (var slot in Some(build))
        {
            var image = Fw07.Image(build);
            image[Fw07.GroupByte(124, 3, slot)] = 125;
            var m = InSlot(image, slot);
            foreach (var automatic in new[] { false, true })
            {
                m.Bus.Poke16(Flags, 0);
                var normal = Limits(m, automatic, 1);
                Assert.NotEqual(125, normal.Soft);
                m.Bus.Poke16(Flags, 1);
                Assert.Equal((125, 125), Limits(m, automatic, 1));
                PutByte(m, 0x400BE, 77);
                m.Bus.Poke16(Flags, 4);                     // rolling anti-lag, as in the stock code
                Assert.Equal((77, 77), Limits(m, automatic, 1));
                m.Bus.Poke16(Flags, 0);
                Assert.Equal(normal, Limits(m, automatic, 1));
            }
        }
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void EachPressOfTheWheelMovesTheLaunchRpmWithinItsLimits(string build)
    {
        foreach (var slot in Some(build))
        {
            var image = Fw07.Image(build);
            image[Fw07.GroupByte(124, 3, slot)] = 125;                                  // 4,000 rpm
            image[Fw07.GroupByte(139, 1, slot)] = 3;                                    // 96 rpm a press
            image[slot == 1 ? Fw07.SoftManual.One : Fw07.SoftManual.Three] = 150;       // 4,800 rpm in the lowest gear
            image[slot == 1 ? Fw07.SoftAutomatic.One : Fw07.SoftAutomatic.Three] = 140;
            var m = InSlot(image, slot);
            m.Bus.Poke16(Fw07.LaunchOffset, 0);
            m.Bus.Poke16(Fw07.Rpm, 3000);
            void Keys(params byte[] keys) { foreach (var key in keys) { PutByte(m, Fw07.WheelKey, key); PopsWindowTests.Tick(m); } }
            int Launch(bool automatic = false) { m.Bus.Poke16(Flags, (ushort)(m.Bus.Peek16(Flags) | 1)); return Limits(m, automatic, 0).Soft; }

            Keys(2, 4, 4, 7);                               // not launching: the keys belong to the slot menu
            Assert.Equal(125, Launch());
            m.Bus.Poke16(Flags, 0);
            Keys(7, 2, 4);
            m.Bus.Poke16(Flags, 1);
            Keys(4, 4, 7);                                  // already held when it engaged
            Assert.Equal(125, Launch());
            Keys(2, 2, 4, 4, 4, 7);
            Assert.Equal(128, Launch());                    // one press, however long
            Keys(2, 7, 2, 0, 2, 7);
            Assert.Equal(137, Launch());
            Keys(3, 6, 6, 7);
            Assert.Equal(134, Launch());
            for (var i = 0; i < 40; i++) Keys(2, 7);
            Assert.Equal(150, Launch());                    // never above the lowest gear's limit
            Assert.Equal(140, Launch(automatic: true));
            for (var i = 0; i < 80; i++) Keys(3, 7);
            Assert.Equal(125 - 62, Launch());               // 1,984 rpm each way
            Assert.Equal(-62, (sbyte)Byte(m, Fw07.LaunchOffset));
            m.Bus.Poke16(Flags, 0);
            Keys(7);
            Assert.Equal(-62, (sbyte)Byte(m, Fw07.LaunchOffset));
            m.Bus.Poke16(Fw07.Rpm, 0);                      // the engine stopped: the next start has the tune's own rpm
            Keys(7);
            Assert.Equal(0, Byte(m, Fw07.LaunchOffset));
        }
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void TheWheelNeverCrossesTheFloorOrALaunchRpmAlreadyPastTheLimits(string build)
    {
        int Result(byte setting, sbyte offset, byte step = 3)
        {
            var image = Fw07.Image(build);
            image[Fw07.GroupByte(124, 3, 1)] = setting;
            image[Fw07.GroupByte(139, 1, 1)] = step;
            image[Fw07.SoftManual.One] = 150;
            var m = InSlot(image, 1);
            PutByte(m, Fw07.LaunchOffset, (byte)offset);
            m.Bus.Poke16(Flags, 1);
            return Limits(m, false, 0).Soft;
        }
        Assert.Equal(50, Result(60, -10));
        Assert.Equal(40, Result(60, -40));
        Assert.Equal(40, Result(60, -62));
        Assert.Equal(35, Result(35, -3));
        Assert.Equal(160, Result(160, 5));
        Assert.Equal(155, Result(160, -5));
        Assert.Equal(150, Result(149, 5));
        Assert.Equal(125, Result(125, 0));

        // No step set: the wheel does nothing.
        var off = InSlot(Fw07.Image(build), 1);
        off.Bus.Poke16(Fw07.LaunchOffset, 0);
        off.Bus.Poke16(Fw07.Rpm, 3000);
        off.Bus.Poke16(Flags, 1);
        foreach (var key in new byte[] { 2, 7, 2, 7, 3, 7 }) { PutByte(off, Fw07.WheelKey, key); PopsWindowTests.Tick(off); }
        Assert.Equal(0, Byte(off, Fw07.LaunchOffset));
    }

    [Fw07WheelFact]
    public void TheSlotMenuStaysClosedWhileLaunchControlHasTheButtons()
    {
        var image = Fw07.Image("MS43_FW07_BIN");
        var m = Fw07.Boot(image);
        Fw07.SwitchTick(m);
        m.Bus.Poke16(Flags, 1);
        PutByte(m, Fw07.WheelKey, 4);
        Fw07.SwitchTick(m, 250);
        Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));
        m.Bus.Poke16(Flags, 0);
        Fw07.SwitchTick(m, 199);
        Assert.Equal(0, m.Bus.Peek16(Fw07.Menu));
        Fw07.SwitchTick(m);
        Assert.Equal(1, m.Bus.Peek16(Fw07.Menu));

        // A change of slot starts again from that slot's own launch rpm.
        PutByte(m, Fw07.WheelKey, 7);
        m.Bus.Poke16(Fw07.Menu, 0);
        PutByte(m, Fw07.LaunchOffset, 9);
        Fw07.OpenSlot(m, 1);
        Assert.Equal([0xA0, 2], Fw07.SelectSlot(m, 2));
        Assert.Equal(0, Byte(m, Fw07.LaunchOffset));
    }

    [Fw07Theory, MemberData(nameof(Builds))]
    public void TheEmulatorNamesTheBuild(string build)
    {
        var kind = build switch { "MS43_FW07_BIN" => "live switch", "MS43_FW07_PEDAL_BIN" => "pedal switch", _ => "single slot" };
        Assert.Equal($"MS43X001 live overlay 0.7 ({kind})", ProgramIdentity.Name(TestImages.AsFlashed(Fw07.Image(build)).Image));
    }

    /// <summary>
    /// An ECU that never ran writes which pressure sensor it has into its boot block at its first key-off, as BMW's own
    /// program does. That is no fault of the firmware, and an ECU that has run does not do it.
    /// </summary>
    [Fw07Theory, MemberData(nameof(Builds))]
    public void AnEcusFirstKeyOffPassesWithAndWithoutItsSensorMark(string build)
    {
        const string drive = """
            drive first-key-off
            start blank
            set coolant=90 oil=90 intake=33 ambient=20 clock=60
            3 on
            1.5 crank rpm=200
            10 idle
            15 off
            """;
        foreach (var hasRun in new[] { false, true })
        {
            var image = Fw07.Image(build);
            Assert.All(image[0x3EEC..0x3EF2], b => Assert.Equal(0xFF, b));
            if (hasRun) image.AsSpan(0x3EEC, 6).Fill(0xA5);
            var result = DriveRun.RunWithChecks(TestImages.AsFlashed(image), DriveParser.Parse(drive));
            Assert.True(result.Verdict == RunVerdict.Pass, string.Join("; ", Verdict.Reasons(result.Checks, result.Coverage!)));
            Assert.Equal(!hasRun, result.Coverage!.BenignNotes.Any(note => note.Contains("pressure sensor")));
        }
    }

    /// <summary>The app's session and slot change as drive lines, with the key on or the engine idling.</summary>
    static string Choose(int from, int to) => $"""
        {LiveOverlay.KLineSend([0x6D, 10, 0x11, 0x22, 0x33, 0x44, (byte)from])}
        0.5 {(from == 1 ? "on" : "idle")}
        {LiveOverlay.KLineSend([0x6D, 13, 0x11, 0x22, 0x33, 0x44, 0, 0, 0, 0, (byte)to])}
        """;

    /// <summary>
    /// A slot change, then the stock trap handler's own restart (00:3064) before any key-off could write the EEPROM. The
    /// start-up memory test runs in full, and every frame after it has the slot.
    /// </summary>
    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void AResetBeforeTheKeyOffKeepsTheSlot(string build)
    {
        var drive = $"""
            drive reset
            start blank
            set coolant=90 oil=90 intake=33 ambient=20
            2 on
            {Choose(1, 3)}
            4 on
            1.5 crank rpm=200
            2 idle
            """;
        var samples = new List<(int Resets, double Seconds, ushort Slot, ushort Pedal)>();
        void Attach(DriveContext context) => context.PowerCycleStarted += (machine, _) => machine.OnInstruction(0xD549C, m =>
        {
            var (seconds, resets) = (m.Cycles / 24e6, m.SoftwareResets + m.WatchdogResets);
            samples.Add((resets, seconds, m.Bus.Peek16(Fw07.SlotWord), m.Bus.Peek16(Fw07.PedalSlot)));
            if (resets == 0 && seconds > 3.5) m.Cpu.Jump(0x00, 0x3064);
        });
        DriveRun.RunWithChecks(TestImages.AsFlashed(Fw07.Image(build)), DriveParser.Parse(drive),
            new DriveRunOptions(Machine: new MachineOptions { ModelFlashChip = true }, Observers: [Attach]));

        Assert.Equal([Fw07.Slot1, Fw07.Slot3], samples.Where(s => s.Resets == 0).Select(s => s.Slot).Distinct());
        var after = samples.Where(s => s.Resets == 1).ToArray();
        Assert.True(after.Length > 200 && after[^1].Seconds > 9, $"{after.Length} frames to {after.LastOrDefault().Seconds:0.0} s");
        Assert.All(after, s => Assert.Equal((Fw07.Slot3, Fw07.Slot3), (s.Slot, s.Pedal)));
    }

    [Fw07SwitchTheory, MemberData(nameof(SwitchBuilds))]
    public void TheSlotInUseAtKeyOffIsTheOneAtTheNextKeyOn(string build)
    {
        // Slot 3 with the engine stopped, slot 2 while it idles, then the whole after-run and a second start.
        var drive = $"""
            drive kept-slot
            start blank
            set coolant=90 oil=90 intake=33 ambient=20
            2 on
            {Choose(1, 3)}
            0.5 on
            1.5 crank rpm=200
            4 idle
            {Choose(3, 2)}
            0.5 idle
            15 off
            3 on
            1.5 crank rpm=200
            2 idle
            """;
        var cycles = new List<List<(double Seconds, int Slot, int Tachometer)>>();
        void Attach(DriveContext context) => context.PowerCycleStarted += (machine, _) =>
        {
            var samples = new List<(double, int, int)>();
            cycles.Add(samples);
            machine.OnInstruction(0xD549C, m => samples.Add((m.Cycles / 24e6, m.Bus.Peek16(Fw07.SlotWord), m.Cpu.R(12))));
        };
        DriveRun.RunWithChecks(TestImages.AsFlashed(Fw07.Image(build)), DriveParser.Parse(drive),
            new DriveRunOptions(Machine: new MachineOptions { ModelFlashChip = true }, Observers: [Attach]));

        Assert.Equal(2, cycles.Count);
        Assert.Equal([Fw07.Slot1, Fw07.Slot3, Fw07.Slot2], cycles[0].Select(c => (ushort)c.Slot).Distinct());
        Assert.All(cycles[1], c => Assert.Equal(Fw07.Slot2, c.Slot));
        // Two thousand rpm for about a second and a half says which slot it is; then the tachometer is the engine's again.
        var shown = cycles[1].Where(c => c.Seconds < 1.4).ToArray();
        var after = cycles[1].Where(c => c.Seconds is > 2 and < 2.9).ToArray();
        Assert.True(shown.Length > 50 && after.Length > 50, $"{shown.Length} and {after.Length} frames");
        Assert.All(shown, c => Assert.Equal(2000, c.Tachometer));
        Assert.All(after, c => Assert.Equal(0, c.Tachometer));
    }
}
