using Ms43Sim.Core;

namespace Ms43Sim.Tests.Support;

/// <summary>
/// A DS2 tester on a bench: one request at a time on the machine's K-line, its bytes paced by their echoes, and the
/// machine run until the ECU's whole reply frame came back or the wait ran out. Unlike <see cref="KLineTester"/>, the
/// test chooses each wait (an erase answers late) and sees each reply before choosing the next request.
/// </summary>
public sealed class Ds2Bench : IKLineDevice
{
    const double CpuHz = 24_000_000;
    readonly Machine machine;
    readonly Queue<byte> pending = new();
    readonly List<byte> heard = new();

    public Ds2Bench(Machine machine)
    {
        this.machine = machine;
        machine.KLine.Attach(this);
    }

    public int Baud { get; set; } = 9_600;

    public double BitCycles => CpuHz / Baud;

    /// <summary>Every request and its reply (null: none in time), in order.</summary>
    public List<(byte[] Request, byte[]? Reply)> Log { get; } = new();

    public void OnLineByte(byte value, bool own, ulong cycle)
    {
        if (own)
        {
            if (pending.Count > 0)
                machine.KLine.Send(pending.Dequeue(), BitCycles);
        }
        else
            heard.Add(value);
    }

    /// <summary>Sends one DS2 request to 12h and returns the ECU's reply frame, or null if none came whole within the wait.</summary>
    public byte[]? Exchange(IReadOnlyList<byte> payload, double waitSeconds = 1)
    {
        var frame = Ds2.Frame(payload);
        heard.Clear();
        pending.Clear();
        foreach (var b in frame.Skip(1))
            pending.Enqueue(b);
        machine.KLine.Send(frame[0], BitCycles);
        machine.Run((ulong)(waitSeconds * CpuHz) + (ulong)(frame.Length * 11 * BitCycles),
            _ => pending.Count == 0 && heard.Count >= 2 && heard.Count >= heard[1]);
        byte[]? reply = heard.Count >= 2 && heard.Count >= heard[1] ? heard.Take(heard[1]).ToArray() : null;
        Log.Add((frame, reply));
        return reply;
    }

    public void Wait(double seconds) => machine.Run((ulong)(seconds * CpuHz));

    public static string Hex(IEnumerable<byte>? bytes) => bytes is null ? "-" : string.Join(" ", bytes.Select(b => b.ToString("X2")));
}
