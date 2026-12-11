using System;
using System.Collections.Generic;

namespace Guardian.Core
{
    public struct LatencySample
    {
        public double TimeS;
        public double? Ms;
    }

    /// <summary>
    /// Fixed-capacity ring of (time, info-age). Null ages are kept so the sparkline can break the line.
    /// Window returns samples in chronological order inside [now-span, now].
    /// </summary>
    public sealed class LatencyHistory
    {
        private readonly int capacity;
        private readonly double[] times;
        private readonly double?[] values;
        private int start;
        private int count;

        public LatencyHistory(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            this.capacity = capacity;
            times = new double[capacity];
            values = new double?[capacity];
        }

        public int Capacity { get { return capacity; } }
        public int Count { get { return count; } }

        public void Add(double timeS, double? ms)
        {
            if (count < capacity)
            {
                int index = (start + count) % capacity;
                times[index] = timeS;
                values[index] = ms;
                count++;
                return;
            }
            times[start] = timeS;
            values[start] = ms;
            start = (start + 1) % capacity;
        }

        public IEnumerable<LatencySample> Window(double nowS, double spanS)
        {
            double min = nowS - spanS;
            for (int i = 0; i < count; i++)
            {
                int index = (start + i) % capacity;
                double time = times[index];
                if (time < min || time > nowS) continue;
                yield return new LatencySample { TimeS = time, Ms = values[index] };
            }
        }
    }
}
