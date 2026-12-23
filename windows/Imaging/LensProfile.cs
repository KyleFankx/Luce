using System;

namespace Luce
{
    // Radial curves use half the sensor diagonal as unit. Validate and tabulate
    // once per exposure, never evaluate file-specific formulas in the pixel loop.
    sealed class LensProfile
    {
        const int Steps = 4096;
        double[] scale, gain;
        public bool HasDistortion { get { return scale != null; } }
        public bool Empty { get { return scale == null && gain == null; } }
        public string Description { get { return "RAW 内嵌 · " + (scale == null ? "暗角" : gain == null ? "畸变" : "畸变、暗角"); } }

        public static double Interpolate(double[] knots, double[] values, double r)
        {
            if (r <= knots[0]) return values[0];
            for (int i = 1; i < knots.Length; i++)
                if (r <= knots[i])
                    return values[i - 1] + (values[i] - values[i - 1]) * (r - knots[i - 1]) / (knots[i] - knots[i - 1]);
            return values[values.Length - 1];
        }

        public void Set(bool geometry, Func<double, double> curve, bool sourceRadius = false)
        {
            if ((geometry ? scale : gain) != null) return;
            var table = new double[Steps + 1];
            double previous = -1;
            bool changed = false;
            for (int i = 0; i <= Steps; i++)
            {
                double r = (double)i / Steps;
                double value = curve(r);
                if (!(value >= .25 && value <= 8)) return; // also rejects NaN and infinity
                if (geometry)
                {
                    double mapped = sourceRadius ? r / value : r * value;
                    if (value < .5 || value > 1.6 || mapped <= previous) return;
                    previous = mapped;
                }
                table[i] = value;
                if (Math.Abs(value - 1) > 1e-8) changed = true;
            }
            if (!changed) return;
            if (!geometry) gain = table;
            else scale = sourceRadius ? Invert(table) : table;
        }

        // Nikon and Fuji specify displacement at the source. Resampling needs
        // the inverse map. Both radii are monotonic, so a single pass suffices.
        static double[] Invert(double[] source)
        {
            var result = new double[Steps + 1];
            int right = 1;
            for (int i = 0; i <= Steps; i++)
            {
                while (right < Steps && right / source[right] < i) right++;
                double a = (right - 1) / source[right - 1], b = right / source[right];
                if (i > b) { result[i] = source[Steps]; continue; }
                double t = (i - a) / (b - a);
                result[i] = i == 0 ? source[0] : (right - 1 + t) / i;
            }
            return result;
        }

        static double Lookup(double[] table, double radius)
        {
            if (table == null) return 1;
            double x = Math.Min(1, radius) * Steps;
            int i = Math.Min(Steps - 1, (int)x);
            return table[i] + (table[i + 1] - table[i]) * (x - i);
        }

        public double Scale(double radius) { return Lookup(scale, radius); }
        public double Gain(double radius) { return Lookup(gain, radius); }
    }
}
