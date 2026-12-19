// GrowthTable.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;

    /// <summary>One WHO growth indicator for one sex as L, M and S by age in days, read from an embedded CSV.</summary>
    internal sealed class GrowthTable
    {
        private readonly double[] _days;
        private readonly double[] _l;
        private readonly double[] _m;
        private readonly double[] _s;

        private GrowthTable(double[] days, double[] l, double[] m, double[] s)
        {
            _days = days;
            _l = l;
            _m = m;
            _s = s;
        }

        /// <summary>Loads the embedded table <c>GameEngineTools.Growth.who-{indicator}-{sex}.csv</c>.</summary>
        internal static GrowthTable Load(string indicator, string sex)
        {
            var name = $"GameEngineTools.Growth.who-{indicator}-{sex}.csv";
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Growth table '{name}' is not embedded in the assembly.");
            using var reader = new StreamReader(stream);
            var days = new List<double>();
            var l = new List<double>();
            var m = new List<double>();
            var s = new List<double>();
            reader.ReadLine();
            while (reader.ReadLine() is { Length: > 0 } line)
            {
                var parts = line.Split(',');
                days.Add(double.Parse(parts[0], CultureInfo.InvariantCulture));
                l.Add(double.Parse(parts[1], CultureInfo.InvariantCulture));
                m.Add(double.Parse(parts[2], CultureInfo.InvariantCulture));
                s.Add(double.Parse(parts[3], CultureInfo.InvariantCulture));
            }

            return new GrowthTable(days.ToArray(), l.ToArray(), m.ToArray(), s.ToArray());
        }

        /// <summary>The value at <paramref name="z"/> standard deviations for the age; L, M and S are interpolated linearly and the age is clamped to the table.</summary>
        internal double ValueAt(double ageDays, double z)
        {
            var (l, m, s) = Lms(ageDays);
            return Math.Abs(l) < 1e-9 ? m * Math.Exp(s * z) : m * Math.Pow(1.0 + l * s * z, 1.0 / l);
        }

        /// <summary>The z-score of a measurement at the age; the inverse of <see cref="ValueAt"/>.</summary>
        internal double ZOf(double ageDays, double value)
        {
            var (l, m, s) = Lms(ageDays);
            return Math.Abs(l) < 1e-9 ? Math.Log(value / m) / s : (Math.Pow(value / m, l) - 1.0) / (l * s);
        }

        private (double L, double M, double S) Lms(double ageDays)
        {
            var last = _days.Length - 1;
            if (ageDays <= _days[0])
            {
                return (_l[0], _m[0], _s[0]);
            }

            if (ageDays >= _days[last])
            {
                return (_l[last], _m[last], _s[last]);
            }

            var index = Array.BinarySearch(_days, ageDays);
            if (index >= 0)
            {
                return (_l[index], _m[index], _s[index]);
            }

            var hi = ~index;
            var lo = hi - 1;
            var t = (ageDays - _days[lo]) / (_days[hi] - _days[lo]);
            return (_l[lo] + (_l[hi] - _l[lo]) * t, _m[lo] + (_m[hi] - _m[lo]) * t, _s[lo] + (_s[hi] - _s[lo]) * t);
        }
    }
}
