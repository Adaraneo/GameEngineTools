// BodyCompositionReference.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using System;
    using GameEngineTools.Characters.Core;

    /// <summary>Fat-mass and fat-free-mass indices of children and young people by age and sex (Shypailo &amp; Wong 2020, Am J Clin Nutr 112:566, doi:10.1093/ajcn/nqaa128, Tables 6 and 7), white reference group (owner decision); ages are world years.</summary>
    public static class BodyCompositionReference
    {
        /// <summary>Youngest age of the tables in years; younger ages are clamped to it.</summary>
        public const double MinAgeYears = 2.0;

        /// <summary>Oldest age of the tables in years; older ages are clamped to it.</summary>
        public const double MaxAgeYears = 21.0;

        /// <summary>Lowest body-fat fraction <see cref="FatFraction"/> returns (pick).</summary>
        public const double MinFatFraction = 0.03;

        /// <summary>Highest body-fat fraction <see cref="FatFraction"/> returns (pick).</summary>
        public const double MaxFatFraction = 0.6;

        private static readonly Lazy<BodyCompositionTable> Boys = new(() => BodyCompositionTable.Load("boys", "ffmi_wh", "lnfmi_wb"));
        private static readonly Lazy<BodyCompositionTable> Girls = new(() => BodyCompositionTable.Load("girls", "ffmi_wh", "lnfmi_w"));

        /// <summary>Fat mass index in kg/m² at the age and z-score; a sex that is neither male nor female gets the mean of both tables.</summary>
        public static double Fmi(SexBiology sex, double ageYears, double z)
            => Blend(sex, table => table.Fmi(ageYears, z));

        /// <summary>Fat-free mass index in kg/m² at the age and z-score; a sex that is neither male nor female gets the mean of both tables.</summary>
        public static double Ffmi(SexBiology sex, double ageYears, double z)
            => Blend(sex, table => table.Ffmi(ageYears, z));

        /// <summary>Body-fat fraction of a child with the given BMI: the FMI at the FMI z-score divided by the BMI, clamped to 0.03..0.6 (pick).</summary>
        public static double FatFraction(SexBiology sex, double ageYears, double bmi, double fmiZ)
            => Math.Clamp(Fmi(sex, ageYears, fmiZ) / Math.Max(bmi, 1.0), MinFatFraction, MaxFatFraction);

        private static double Blend(SexBiology sex, Func<BodyCompositionTable, double> read)
            => sex switch
            {
                SexBiology.Male => read(Boys.Value),
                SexBiology.Female => read(Girls.Value),
                _ => 0.5 * (read(Boys.Value) + read(Girls.Value))
            };
    }
}
