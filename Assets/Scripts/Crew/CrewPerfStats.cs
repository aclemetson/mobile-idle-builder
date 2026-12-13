using System.Diagnostics;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// C10c: what the crew world's managed code cost this frame, for the dev overlay (<c>crew perf</c>). <see cref="CrewService"/> writes it from
    /// <c>Update</c> (a Stopwatch pair, a few tens of ns); nothing else reads it but the overlay and the tests.
    /// </summary>
    public static class CrewPerfStats
    {
        /// <summary>Milliseconds the last <c>CrewService.Update</c> took (sync, hauler, trucks, power, wear, payday; staffing when it ran).</summary>
        public static double ServiceMs;

        /// <summary>Milliseconds of the last <c>CrewService.Update</c> that ran the hauler (a 4 Hz spike; 0 on the frames between).</summary>
        public static double HaulMs;

        public static long Now() => Stopwatch.GetTimestamp();
        public static double Since(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
    }
}
