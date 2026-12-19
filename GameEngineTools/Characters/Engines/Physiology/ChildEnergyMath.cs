// ChildEnergyMath.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;

    /// <summary>Energy requirement of a growing child from its weight and weight gain: the total energy expenditure of Torun 2005 (doi:10.1079/phn2005791) plus the energy of the tissue laid down.</summary>
    internal static class ChildEnergyMath
    {
        private const double KcalPerMegajoule = 1000.0 / 4.184;

        /// <summary>Energy of a gram of weight gained, kcal: 8.6 kJ per gram (Torun 2005).</summary>
        private const double KcalPerGramGained = 8.6 / 4.184;

        /// <summary>Total energy expenditure in MJ per day from weight in kg: quadratic fits to doubly labelled water data for 1 to 18 years (Torun 2005); a sex that is neither takes the mean.</summary>
        internal static double TeeMegajoules(SexBiology sex, double weightKg)
        {
            var boys = 1.298 + 0.265 * weightKg - 0.0011 * weightKg * weightKg;
            var girls = 1.102 + 0.273 * weightKg - 0.0019 * weightKg * weightKg;
            return sex switch
            {
                SexBiology.Male => boys,
                SexBiology.Female => girls,
                _ => 0.5 * (boys + girls)
            };
        }

        /// <summary>Energy requirement in kcal per day: the expenditure (7 percent lower below 2 years, Torun 2005) plus 8.6 kJ per gram gained.</summary>
        internal static double RequirementKcalPerDay(SexBiology sex, double weightKg, double ageYears, double weightGainGramsPerDay)
        {
            var expenditure = TeeMegajoules(sex, weightKg) * (ageYears < 2.0 ? 0.93 : 1.0) * KcalPerMegajoule;
            return expenditure + KcalPerGramGained * weightGainGramsPerDay;
        }
    }
}
