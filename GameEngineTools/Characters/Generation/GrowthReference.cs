// GrowthReference.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using System;
    using GameEngineTools.Characters.Core;

    /// <summary>Height and BMI of a child by age and sex from the WHO Child Growth Standards (0 to 5 years) joined to the WHO Growth Reference (5 to 19 years); ages are in world years.</summary>
    public static class GrowthReference
    {
        /// <summary>Reference days in one world year: the tables are in days and months of 365.25 days, a world year of growth maps onto one reference year.</summary>
        public const double ReferenceDaysPerYear = 365.25;

        /// <summary>Age in years at which the tables end and the adult height of a blueprint is read.</summary>
        public const double AdultAgeYears = 19.0;

        private static readonly (double AgeYears, double Share)[] CanalizationAges =
        {
            (0.0, 0.27), (1.0, 0.67), (2.0, 0.75), (3.0, 0.79), (6.0, 1.0)
        };

        private static readonly Lazy<GrowthTable> HeightBoys = new(() => GrowthTable.Load("height", "boys"));
        private static readonly Lazy<GrowthTable> HeightGirls = new(() => GrowthTable.Load("height", "girls"));
        private static readonly Lazy<GrowthTable> BmiBoys = new(() => GrowthTable.Load("bmi", "boys"));
        private static readonly Lazy<GrowthTable> BmiGirls = new(() => GrowthTable.Load("bmi", "girls"));

        /// <summary>Length or height in cm at the age and z-score; a sex that is neither male nor female gets the mean of both tables.</summary>
        public static double HeightCm(SexBiology sex, double ageYears, double z)
            => Blend(sex, HeightBoys.Value, HeightGirls.Value, table => table.ValueAt(Days(ageYears), z));

        /// <summary>BMI in kg/m² at the age and z-score; a sex that is neither male nor female gets the mean of both tables.</summary>
        public static double Bmi(SexBiology sex, double ageYears, double z)
            => Blend(sex, BmiBoys.Value, BmiGirls.Value, table => table.ValueAt(Days(ageYears), z));

        /// <summary>The z-score of a height at the age.</summary>
        public static double HeightZ(SexBiology sex, double ageYears, double heightCm)
            => Blend(sex, HeightBoys.Value, HeightGirls.Value, table => table.ZOf(Days(ageYears), heightCm));

        /// <summary>The z-score of a BMI at the age.</summary>
        public static double BmiZ(SexBiology sex, double ageYears, double bmi)
            => Blend(sex, BmiBoys.Value, BmiGirls.Value, table => table.ZOf(Days(ageYears), bmi));

        /// <summary>Age on the reference curves of a child whose puberty is offset by the timing years (acting between 7 and 11 years, held through puberty, fading out between 15 and 19, so everyone reaches the same adult height) and whose spurt has the SITAR velocity (Cole, Donaldson and Ben-Shlomo 2010, doi:10.1093/ije/dyq115): the timed age is stretched about the spurt centre by exp(velocity times the puberty weight), so a child with positive velocity runs through the spurt faster (sharper, shorter) and reaches the same adult height; the velocity is limited so that the age never runs backwards.</summary>
        public static double MaturationAge(double ageYears, double timingYears, double velocity = 0.0, double spurtCentreYears = 13.0)
        {
            var weight = PubertyWeight(ageYears);
            var timed = ageYears - timingYears * weight;
            if (velocity == 0.0)
            {
                return timed;
            }

            return spurtCentreYears + (timed - spurtCentreYears) * Math.Exp(SafeVelocity(velocity, timingYears) * weight);
        }

        /// <summary>Height in cm of a child on its own curve: the canalized percentile of the adult z, lowered by the profile's deficit, read at the age shifted and stretched by the profile.</summary>
        public static double ChildHeightCm(SexBiology sex, double ageYears, double adultZ, GrowthProfile profile)
            => HeightCm(sex, Math.Max(0.0, MaturationAge(ageYears, profile.TimingYears, profile.Velocity, profile.SpurtCentreYears)), adultZ * PercentileShare(ageYears) - profile.HeightZOffset);

        private static double PubertyWeight(double ageYears)
            => Math.Clamp((ageYears - 7.0) / 4.0, 0.0, 1.0) * Math.Clamp((AdultAgeYears - ageYears) / 4.0, 0.0, 1.0);

        // The age axis stays increasing while 1 - 0.25|timing| - 0.25 * |velocity| * 7.5 > 0 (the weight slopes by 0.25 per year, the timed age is at most 7.5 years from the centre); 0.9 keeps a margin (pick).
        private static double SafeVelocity(double velocity, double timingYears)
        {
            var limit = 0.9 * Math.Max(0.0, 1.0 - 0.25 * Math.Abs(timingYears)) / (0.25 * 7.5);
            return Math.Clamp(velocity, -limit, limit);
        }

        /// <summary>Weight gain of the median child at the age in grams per day: the centred difference of the median weight (median BMI times median height squared) over half a year.</summary>
        public static double WeightGainGramsPerDay(SexBiology sex, double ageYears)
        {
            var from = Math.Max(0.0, ageYears - 0.25);
            var to = Math.Min(AdultAgeYears, ageYears + 0.25);
            if (to <= from)
            {
                return 0.0;
            }

            return (MedianWeightKg(sex, to) - MedianWeightKg(sex, from)) * 1000.0 / ((to - from) * ReferenceDaysPerYear);
        }

        /// <summary>Share of the adult z-score a child has at the age (expected z = r times the adult z): the correlation of recumbent length with adult height, 0.27 at birth, 0.67 at 1 year, 0.75 at 2 and 0.79 at 3 years (Tanner et al. 1956, Arch Dis Child 31:372, doi:10.1136/adc.31.159.372); from 3 to 6 years it rises linearly to 1 (pick, no source), 1 afterwards so the adult height is unchanged.</summary>
        public static double PercentileShare(double ageYears)
        {
            if (ageYears <= 0.0)
            {
                return CanalizationAges[0].Share;
            }

            for (var i = 1; i < CanalizationAges.Length; i++)
            {
                var (toAge, toShare) = CanalizationAges[i];
                if (ageYears <= toAge)
                {
                    var (fromAge, fromShare) = CanalizationAges[i - 1];
                    return fromShare + (toShare - fromShare) * (ageYears - fromAge) / (toAge - fromAge);
                }
            }

            return 1.0;
        }

        private static double MedianWeightKg(SexBiology sex, double ageYears)
        {
            var height = HeightCm(sex, ageYears, 0.0) / 100.0;
            return Bmi(sex, ageYears, 0.0) * height * height;
        }

        private static double Days(double ageYears) => ageYears * ReferenceDaysPerYear;

        private static double Blend(SexBiology sex, GrowthTable boys, GrowthTable girls, Func<GrowthTable, double> read)
            => sex switch
            {
                SexBiology.Male => read(boys),
                SexBiology.Female => read(girls),
                _ => 0.5 * (read(boys) + read(girls))
            };
    }
}
