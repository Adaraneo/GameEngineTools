// ChildActivityBudget.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    /// <summary>Hours a child spends in economic work by age; only the sourced part is here, play, sibling care and study shares are unverified and deliberately left out; data only, not wired.</summary>
    public static class ChildActivityBudget
    {
        /// <summary>Hours a day at age 6 y: farming children of 6 to 14 y work 4 to 6 h a day (Kramer 2005 review, second-hand); the 4 h end is the young end.</summary>
        public const double FarmingHoursAtSix = 4.0;

        /// <summary>Hours a day from age 14 y: the 6 h end of the 4 to 6 h range of Kramer 2005 (second-hand).</summary>
        public const double FarmingHoursAtFourteen = 6.0;

        /// <summary>Foraging has no source: the farming value times this factor (pick).</summary>
        public const double ForagingScale = 0.5;

        /// <summary>
        /// Hours of economic work a day (real hours of a 24 h day as in the source; callers on a longer world day decide whether to scale).
        /// 0 below 6 y (pick), linear from 4 h at 6 y to 6 h at 14 y (pick for the shape), 6 h from 14 y on; adults are out of scope.
        /// </summary>
        public static double WorkHoursPerDay(ChildSubsistenceEconomy economy, double ageYears)
        {
            double farming;
            if (ageYears < 6.0)
            {
                farming = 0.0;
            }
            else if (ageYears >= 14.0)
            {
                farming = FarmingHoursAtFourteen;
            }
            else
            {
                var t = (ageYears - 6.0) / 8.0;
                farming = FarmingHoursAtSix + (t * (FarmingHoursAtFourteen - FarmingHoursAtSix));
            }

            return economy == ChildSubsistenceEconomy.Farming ? farming : farming * ForagingScale;
        }
    }
}
