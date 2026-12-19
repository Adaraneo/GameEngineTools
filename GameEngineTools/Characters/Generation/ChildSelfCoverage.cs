// ChildSelfCoverage.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using GameEngineTools.Characters.Core;

    /// <summary>The share S of its own consumption a child covers by its own production (household share = 1 - S), by economy, sex and age in world years; data only, not wired into any engine.</summary>
    public static class ChildSelfCoverage
    {
        // Farming, girls: 0 to 3 y pick; 0.5 at 6 y Kramer 2005 (second-hand); 1.0 at 15 y Kramer 2005 (net producer); linear between points is a pick.
        private static readonly (double Age, double Share)[] FarmingGirls = { (0.0, 0.0), (3.0, 0.0), (6.0, 0.5), (15.0, 1.0) };

        // Farming, boys: as the girls up to 6 y; 1.0 at 16.5 y Kramer 2005 (age of becoming a net producer); linear between points is a pick.
        private static readonly (double Age, double Share)[] FarmingBoys = { (0.0, 0.0), (3.0, 0.0), (6.0, 0.5), (16.5, 1.0) };

        // Foraging, both sexes: Kaplan et al. 2000 says only that net production stays negative through the teens (deepest about 14 y) and turns positive in late adolescence; every number is a pick.
        private static readonly (double Age, double Share)[] Foraging = { (0.0, 0.0), (3.0, 0.0), (6.0, 0.25), (14.0, 0.6), (19.0, 1.0) };

        /// <summary>The share of its own consumption the child covers itself, 0..1; a sex other than male or female takes the mean of both.</summary>
        public static double Share(ChildSubsistenceEconomy economy, SexBiology sex, double ageYears)
        {
            if (economy == ChildSubsistenceEconomy.Foraging)
            {
                return Interpolate(Foraging, ageYears);
            }

            if (sex == SexBiology.Female)
            {
                return Interpolate(FarmingGirls, ageYears);
            }

            if (sex == SexBiology.Male)
            {
                return Interpolate(FarmingBoys, ageYears);
            }

            return 0.5 * (Interpolate(FarmingGirls, ageYears) + Interpolate(FarmingBoys, ageYears));
        }

        internal static double Interpolate((double Age, double Share)[] points, double age)
        {
            if (age <= points[0].Age)
            {
                return points[0].Share;
            }

            for (var i = 1; i < points.Length; i++)
            {
                if (age <= points[i].Age)
                {
                    var t = (age - points[i - 1].Age) / (points[i].Age - points[i - 1].Age);
                    return points[i - 1].Share + (t * (points[i].Share - points[i - 1].Share));
                }
            }

            return points[^1].Share;
        }
    }
}
