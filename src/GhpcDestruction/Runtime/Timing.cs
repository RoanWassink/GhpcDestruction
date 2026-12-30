using System.Diagnostics;

namespace GhpcDestruction.Runtime
{
    enum Work { Mesh, Blast, Round, Crash, Count }

    /// <summary>Time the mod spends on the game's main thread, per kind of work. The test bed reads and clears it every frame.</summary>
    static class Timing
    {
        public static readonly double[] Milliseconds = new double[(int)Work.Count];
        public static long Start() => Stopwatch.GetTimestamp();
        public static void Stop(Work w, long start) => Milliseconds[(int)w] += (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
    }
}
