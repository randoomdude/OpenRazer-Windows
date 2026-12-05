using System;
using System.Diagnostics;

namespace NagaDesk
{
    internal sealed class WheelMeasurement
    {
        internal int ReportCount { get; private set; }
        internal long NetDelta { get; private set; }
        internal short MinDelta { get; private set; }
        internal short MaxDelta { get; private set; }
        internal double ElapsedMilliseconds { get { return (last - first) * 1000.0 / Stopwatch.Frequency; } }

        private long first;
        private long last;

        internal void Reset()
        {
            ReportCount = 0;
            NetDelta = 0;
            MinDelta = MaxDelta = 0;
            first = last = 0;
        }

        internal void Add(short delta, long timestamp)
        {
            if (ReportCount == 0)
            {
                first = timestamp;
                MinDelta = MaxDelta = delta;
            }
            last = timestamp;
            ReportCount++;
            NetDelta += delta;
            MinDelta = Math.Min(MinDelta, delta);
            MaxDelta = Math.Max(MaxDelta, delta);
        }

        internal string Summary()
        {
            if (ReportCount == 0)
                return "No vertical wheel reports recorded in this trial.";
            return String.Format(
                "Vertical wheel · {0} reports · net {1:+0;-0;0} · per report {2:+0;-0;0} to {3:+0;-0;0} · {4:0} ms",
                ReportCount, NetDelta, MinDelta, MaxDelta, ElapsedMilliseconds);
        }
    }
}
