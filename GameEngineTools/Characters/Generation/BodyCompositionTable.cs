// BodyCompositionTable.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;

    /// <summary>The FFMI and ln(FMI) references of one sex (Normal models, mean and SD by whole year of age), read from an embedded CSV.</summary>
    internal sealed class BodyCompositionTable
    {
        private readonly double[] _ages;
        private readonly double[] _ffmiMean;
        private readonly double[] _ffmiSd;
        private readonly double[] _lnFmiMean;
        private readonly double[] _lnFmiSd;

        private BodyCompositionTable(double[] ages, double[] ffmiMean, double[] ffmiSd, double[] lnFmiMean, double[] lnFmiSd)
        {
            _ages = ages;
            _ffmiMean = ffmiMean;
            _ffmiSd = ffmiSd;
            _lnFmiMean = lnFmiMean;
            _lnFmiSd = lnFmiSd;
        }

        /// <summary>Loads <c>GameEngineTools.Growth.shypailo-wong-2020-{sex}.csv</c> reading the named columns (without the _mean/_sd suffix); lines starting with # are skipped.</summary>
        internal static BodyCompositionTable Load(string sex, string ffmiColumn, string lnFmiColumn)
        {
            var name = $"GameEngineTools.Growth.shypailo-wong-2020-{sex}.csv";
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Body composition table '{name}' is not embedded in the assembly.");
            using var reader = new StreamReader(stream);
            string[]? header = null;
            var ages = new List<double>();
            var ffmiMean = new List<double>();
            var ffmiSd = new List<double>();
            var lnMean = new List<double>();
            var lnSd = new List<double>();
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                var parts = line.Split(',');
                if (header is null)
                {
                    header = parts;
                    continue;
                }

                double Read(string column) => double.Parse(parts[Array.IndexOf(header, column)], CultureInfo.InvariantCulture);
                ages.Add(Read("age_years"));
                ffmiMean.Add(Read(ffmiColumn + "_mean"));
                ffmiSd.Add(Read(ffmiColumn + "_sd"));
                lnMean.Add(Read(lnFmiColumn + "_mean"));
                lnSd.Add(Read(lnFmiColumn + "_sd"));
            }

            return new BodyCompositionTable(ages.ToArray(), ffmiMean.ToArray(), ffmiSd.ToArray(), lnMean.ToArray(), lnSd.ToArray());
        }

        /// <summary>FFMI in kg/m² at z standard deviations; mean and SD are interpolated linearly and the age is clamped to the table.</summary>
        internal double Ffmi(double ageYears, double z)
        {
            return Interpolate(_ffmiMean, ageYears) + Interpolate(_ffmiSd, ageYears) * z;
        }

        /// <summary>FMI in kg/m² at z standard deviations of its log-normal model; mean and SD of ln(FMI) are interpolated linearly and the age is clamped to the table.</summary>
        internal double Fmi(double ageYears, double z)
        {
            return Math.Exp(Interpolate(_lnFmiMean, ageYears) + Interpolate(_lnFmiSd, ageYears) * z);
        }

        private double Interpolate(double[] values, double ageYears)
        {
            var last = _ages.Length - 1;
            if (ageYears <= _ages[0])
            {
                return values[0];
            }

            if (ageYears >= _ages[last])
            {
                return values[last];
            }

            var hi = Array.FindIndex(_ages, a => a >= ageYears);
            var lo = hi - 1;
            return values[lo] + (values[hi] - values[lo]) * (ageYears - _ages[lo]) / (_ages[hi] - _ages[lo]);
        }
    }
}
