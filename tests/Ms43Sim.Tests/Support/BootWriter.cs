using Ms43Sim.Core;

namespace Ms43Sim.Tests.Support;

/// <summary>
/// A calibration writer on <see cref="Ds2Bench"/>, from the MS43's own DS2 code:
/// the seed and key of the 90h handler (00:0470), then the 07h flash commands (00:0A88). Every reply is kept on the
/// bench's log. It is test code: the first sketch of the writer the head unit app would need.
/// </summary>
public sealed class BootWriter(Machine machine)
{
    public const int CalibrationStart = 0x70000, TagAddress = 0x7FFF0, BlockBytes = 0x76;

    public Ds2Bench Bench { get; } = new(machine);

    public Machine Machine => machine;

    /// <summary>The 0D identify reply.</summary>
    public byte[]? Identify() => Bench.Exchange(new byte[] { 0x0D });

    /// <summary>
    /// Asks for the seed with <c>90 42 4D 57 01</c> (busy, A1, until the boot's delay has run: about 6 s after key-on)
    /// and answers with the key: four bytes of the seed reply, from the index 01 mod its length, each plus two bytes of the
    /// boot block (0x3F9C+0x3F90, 0x3F9D+0x3F91, 0x3F98+0x3F92, 0x3F99+0x3F93; 00:055E-05AA). Returns the key's reply.
    /// </summary>
    public byte[]? Unlock(ReadOnlySpan<byte> bootBlock, double maxSeconds = 15)
    {
        byte[]? seed = null;
        for (var waited = 0.0; waited < maxSeconds; waited += 0.5)
        {
            seed = Bench.Exchange(new byte[] { 0x90, 0x42, 0x4D, 0x57, 0x01 });
            if (seed is { Length: > 5 })
                break;
            Bench.Wait(0.5);
        }
        if (seed is not { Length: > 5 })
            return null;
        var key = Key(seed, 0x01, bootBlock);
        return Bench.Exchange(new byte[] { 0x90, key[0], key[1], key[2], key[3] });
    }

    public static byte[] Key(byte[] seedReply, byte index, ReadOnlySpan<byte> bootBlock)
    {
        int[] a = { 0x3F9C, 0x3F9D, 0x3F98, 0x3F99 }, b = { 0x3F90, 0x3F91, 0x3F92, 0x3F93 };
        var start = index % seedReply[1];
        var key = new byte[4];
        for (var n = 0; n < 4; n++)
            key[n] = (byte)(seedReply[(start + n) % seedReply[1]] + bootBlock[a[n]] + bootBlock[b[n]]);
        return key;
    }

    static byte[] Command(byte sub, int address, IReadOnlyList<byte>? data = null)
    {
        var frame = new List<byte> { 0x07, sub, (byte)(address >> 16), (byte)(address >> 8), (byte)address, (byte)(data?.Count ?? 0) };
        if (data is not null)
            frame.AddRange(data);
        return frame.ToArray();
    }

    /// <summary><c>07 0F 07 00 00 00</c>: the calibration check. Its result byte (reply[8]) is 0Fh while the calibration is incomplete.</summary>
    public byte[]? Check(int address = CalibrationStart) => Bench.Exchange(Command(0x0F, address));

    /// <summary><c>07 06 07 00 00 00</c>: erases the calibration sector; the reply comes when the erase has ended.</summary>
    public byte[]? Erase(int address = CalibrationStart, double waitSeconds = 10) => Bench.Exchange(Command(0x06, address), waitSeconds);

    /// <summary>
    /// <c>07 02 aa aa aa nn data</c>: one block of at most 118 bytes, programmed and read back by the boot (reply[8] = 1).
    /// A request with no reply is sent again, up to <see cref="Retries"/> times, as MS4x Flasher does: at 125,000 baud the
    /// boot loop can miss a byte while its checksum task runs [emu], and the same data programmed twice is harmless.
    /// </summary>
    public byte[]? WriteBlock(int address, ReadOnlySpan<byte> data)
    {
        var frame = Command(0x02, address, data.ToArray());
        byte[]? r = null;
        for (var attempt = 0; attempt <= Retries && r is null; attempt++)
            r = Bench.Exchange(frame, Bench.Baud > 9_600 ? 0.1 : 2);
        return r;
    }

    /// <summary>How many times a request with no reply is sent again.</summary>
    public int Retries { get; set; } = 5;

    /// <summary>Requests sent again so far.</summary>
    public int Resent => Bench.Log.Count(e => e.Reply is null);

    /// <summary><c>91 01 E8 48 00</c>: the ECU to 125,000 baud; the bench follows on A0. Returns whether it switched.</summary>
    public bool SwitchTo125k()
    {
        var r = Bench.Exchange(new byte[] { 0x91, 0x01, 0xE8, 0x48, 0x00 });
        if (r is not [_, _, 0xA0, ..])
            return false;
        Bench.Baud = 125_000;
        Bench.Wait(0.05);
        return true;
    }

    /// <summary>
    /// Writes <paramref name="image"/> from <paramref name="from"/> to <paramref name="to"/> (file offsets) start to end
    /// in 118-byte blocks, at CPU address offset + <paramref name="cpuOffset"/>, skipping blocks that are all FFh (left
    /// erased); stops after <paramref name="blocks"/> blocks if given (a power cut). Returns the blocks whose reply was not
    /// A0 with result 01.
    /// </summary>
    public int WriteArea(byte[] image, int from, int to, int cpuOffset, int? blocks = null)
    {
        int written = 0, failed = 0;
        for (var at = from; at < to; at += BlockBytes)
        {
            if (written == blocks)
                break;
            var data = image.AsSpan(at, Math.Min(BlockBytes, to - at));
            if (!data.ContainsAnyExcept((byte)0xFF))
                continue;
            var r = WriteBlock(at + cpuOffset, data);
            written++;
            if (r is not { Length: 10 } || r[2] != 0xA0 || r[8] != 0x01)
                failed++;
        }
        return failed;
    }

    /// <summary>Writes the calibration, 0x70000 to 0x7FFEF; see <see cref="WriteArea"/>.</summary>
    public int WriteCalibration(byte[] image, int? blocks = null) => WriteArea(image, CalibrationStart, TagAddress, 0, blocks);

    /// <summary>The program, file 0x10000 to 0x6FFEF, at CPU 0x90000 (segment 09h, the flash mirror the program runs in).</summary>
    public int WriteProgram(byte[] image, int? blocks = null) => WriteArea(image, 0x10000, 0x6FFF0, 0x80000, blocks);

    /// <summary>
    /// The check again at <paramref name="address"/>, repeated while the boot answers busy (A1) or not at all: the boot
    /// writes the tag itself when the data is right.
    /// </summary>
    public byte[]? Finalize(int address = CalibrationStart, double maxSeconds = 60)
    {
        byte[]? r = null;
        for (var waited = 0.0; waited < maxSeconds; waited += 0.2)
        {
            r = Check(address);
            if (r is not null && r[2] != 0xA1)
                return r;
            Bench.Wait(0.2);
        }
        return r;
    }
}
