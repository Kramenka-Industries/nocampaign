using System;
using System.Collections.Generic;

namespace NoCampaign.Tests
{
    /// <summary>Minimal test harness: each case asserts with <see cref="Check"/> and the run exits non-zero on any failure.</summary>
    internal static class Program
    {
        private static readonly List<string> Failures = new List<string>();
        private static int checks;
        private static string current = string.Empty;

        private static int Main()
        {
            Run("focus model", CommanderFocusTests.Run);
            Run("subtasks", CommanderSubtaskTests.Run);
            Run("preparations", CommanderPrepTests.Run);
            Run("plan", CommanderPlanTests.Run);
            Run("air", CommanderAirTests.Run);
            Run("hud text", CommanderHudTextTests.Run);
            Run("focus state", CommanderFocusStateTests.Run);

            Console.WriteLine();
            Console.WriteLine(checks + " checks, " + Failures.Count + " failures.");
            for (int i = 0; i < Failures.Count; i++)
            {
                Console.WriteLine("  FAIL " + Failures[i]);
            }

            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action cases)
        {
            current = name;
            int before = Failures.Count;
            cases();
            Console.WriteLine((Failures.Count == before ? "ok   " : "FAIL ") + name);
        }

        internal static void Check(bool condition, string what)
        {
            checks++;
            if (!condition)
            {
                Failures.Add(current + ": " + what);
            }
        }

        internal static void Equal<T>(T expected, T actual, string what)
        {
            checks++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                Failures.Add(current + ": " + what + " (expected " + expected + ", got " + actual + ")");
            }
        }

        internal static void Near(float expected, float actual, float tolerance, string what)
        {
            checks++;
            if (Math.Abs(expected - actual) > tolerance)
            {
                Failures.Add(current + ": " + what + " (expected " + expected + ", got " + actual + ")");
            }
        }
    }
}
