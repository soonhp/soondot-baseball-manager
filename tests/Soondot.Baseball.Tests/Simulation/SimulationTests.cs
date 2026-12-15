using System;
using Soondot.Baseball.Simulation;

// All identifiers, snapshots and scenarios are synthetic.
internal static partial class SimulationTests
{
    private static int cases;

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        cases++;
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { cases++; return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void Main(string[] args)
    {
        if (args.Length != 0) { ProgressTests.CheckpointProcess(args); return; }
        RandomVectors();
        SnapshotIsolation();
        Decisions();
        Console.WriteLine("PASS {0} simulation checks", cases);
        ProgressTests.Run();
        ProgressTests.SessionTests();
    }

    // Independent Python hashlib + arbitrary precision arithmetic modulo 2^64.
    private static void RandomVectors()
    {
        const string zero = "0000000000000000";
        const string max = "ffffffffffffffff";
        var start = RngV1.Create("s1", "g1", "match");
        Check(start.State == "e1a9628801ec797f" && start.Position == zero, "seed");
        Check(RngV1.Create("s1", "g2", "match").State == "18a75e5df5cbd4a9", "game");
        Check(RngV1.Create("s1", "g1", "ai").State == "aec9d04438c75e20", "ai");
        Check(RngV1.Create("s1", "g1", "visual").State == "bbe105e916c4b8c6", "visual");
        Check(RngV1.Create("s1", "season", "growth").State == "f545af5b7f0ec6a1", "growth");
        ulong x;
        var one = start.Raw(out x);
        Check(x == 0x1139f754ed904a16UL && one.State == "7fe0dc418136f594", "wrap");
        var two = one.Raw(out x);
        Check(x == 0xb63d4ddd10399e1eUL && two.Position == "0000000000000002", "second");
        var three = RngV1.Restore(two.State, two.Position).Raw(out x);
        Check(x == 0xbfceb9c84a5c8ed7UL && three.Position == "0000000000000003" &&
              three.State == "bc4fcfb47fcbedbe", "resume");
        var retry = start.Next(0x8000000000000001UL, out x);
        Check(x == 0x363d4ddd10399e1dUL && retry.Position == two.Position &&
              retry.State == "1e1855fb008171a9", "first raw rejected");
        var stream = start;
        foreach (ulong expected in new ulong[] { 2182, 7022, 8535, 7656, 8460 })
        {
            stream = stream.Next(10000, out x);
            Check(x == expected, "range");
        }
        var last = RngV1.Restore("61c8864680b583eb", "fffffffffffffffe");
        Throws<OverflowException>(() => last.Next(10000, out x)); // first raw is zero
        var end = last.Next(1, out x);
        Check(end.Position == max && end.State == zero && x == 0, "last permitted draw");
        Throws<OverflowException>(() => end.Raw(out x));
        Throws<ArgumentOutOfRangeException>(() => start.Next(0, out x));
        Throws<ArgumentException>(() => RngV1.Create("s1", "g1", "unknown"));
        Throws<ArgumentException>(() => RngV1.Create("s1\"", "g1", "ai"));
        Throws<ArgumentException>(() => RngV1.Create("s1", "", "match"));
        foreach (string bad in new[] { null, "0", zero + "0", max.ToUpperInvariant(), "000000000000000\n" })
        {
            Throws<FormatException>(() => RngV1.Restore(bad, zero));
            Throws<FormatException>(() => RngV1.Restore(zero, bad));
        }
    }
}
