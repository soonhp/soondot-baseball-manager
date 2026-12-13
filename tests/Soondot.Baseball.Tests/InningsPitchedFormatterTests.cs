using System;
using System.Globalization;
using System.Threading;
using Soondot.Baseball.Statistics;

internal static class InningsPitchedFormatterTests
{
    private static int passed;

    private static void Expect(int outs, string expected)
    {
        string actual = InningsPitchedFormatter.Format(outs);
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new Exception($"Format({outs}): expected {expected}, got '{actual}'");
        passed++;
    }

    private static void ExpectRejected(int outs)
    {
        try
        {
            InningsPitchedFormatter.Format(outs);
        }
        catch (ArgumentOutOfRangeException error)
        {
            if (error.ParamName != "totalOuts")
                throw new Exception($"Format({outs}): wrong parameter '{error.ParamName}'");
            passed++;
            return;
        }
        throw new Exception($"Format({outs}): expected ArgumentOutOfRangeException");
    }

    public static int Main()
    {
        var thread = Thread.CurrentThread;
        var original = thread.CurrentCulture;
        try
        {
            foreach (string name in new[] { "ko-KR", "fr-FR" })
            {
                thread.CurrentCulture = new CultureInfo(name);
                Expect(17, "5.2");
                Expect(0, "0.0");
                Expect(1, "0.1");
                Expect(2, "0.2");
                Expect(3, "1.0");
                Expect(4, "1.1");
                Expect(5, "1.2");
                Expect(6, "2.0");
                Expect(18, "6.0");
                Expect(int.MaxValue - 2, "715827881.2");
                Expect(int.MaxValue - 1, "715827882.0");
                Expect(int.MaxValue, "715827882.1");
                ExpectRejected(-1);
                ExpectRejected(int.MinValue);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL {thread.CurrentCulture.Name}: {error.Message}");
            return 1;
        }
        finally
        {
            thread.CurrentCulture = original;
        }
        if (passed == 0) return 1;
        Console.WriteLine($"PASS {passed} cases (ko-KR, fr-FR)");
        return 0;
    }
}
