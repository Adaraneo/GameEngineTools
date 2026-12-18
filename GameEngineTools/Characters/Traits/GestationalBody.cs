// GestationalBody.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Traits
{
    using System;
    using GameEngineTools.Characters.Engines.Physiology;

    /// <summary>Visible change of a woman's body in pregnancy and lactation: pure functions of the stage, read by the appearance view.</summary>
    public static class GestationalBody
    {
        /// <summary>Fat mass gained over the term by normal-BMI women in kg (Butte et al. 2004, doi:10.1093/ajcn/79.6.1078); it goes into the mother's reserve, paid by her food, and is spread evenly over the second and third thirds (pick).</summary>
        public const double FatGainKg = 4.6;

        /// <summary>Weight gained over the whole term in kg; the mean of 1367 Filipino women with measured pre-pregnant weights (Siega-Riz and Adair 1993, doi:10.1093/ajcn/57.3.365); the part that is not fat (<see cref="FatGainKg"/> is a different cohort, so the split is a pick) is shown as <see cref="PregnancyMassKg"/>.</summary>
        public const double TermGainKg = 8.4;

        /// <summary>Share of the term gain reached at the end of the first third of the term; pick (the shape of the curve is not sourced), the rest rises linearly to term.</summary>
        public const double FirstThirdGainShare = 0.10;

        /// <summary>Growth of the breast volume by the end of pregnancy in ml (Cox et al. 1999, PMID 10226182; 8 women, pre-pregnant volumes 293 to 964 ml); rises linearly over the term (pick).</summary>
        public const double PregnancyBreastGrowthMl = 145.0;

        /// <summary>Growth of the breast volume over the pre-pregnant volume at one month of lactation in ml (Cox et al. 1999, PMID 10226182); held while the mother nurses (pick), nothing is known of its course later.</summary>
        public const double LactationBreastGrowthMl = 211.0;

        /// <summary>Mass of the pregnancy that is not fat, in kg at the stage the state records (fetus, placenta, fluid, womb); the fat is in the reserve. Zero when not pregnant.</summary>
        public static double PregnancyMassKg(PregnancyState? pregnancy)
        {
            var share = TermShare(pregnancy);
            if (share <= 0.0)
            {
                return 0.0;
            }

            var third = 1.0 / 3.0;
            var gain = share < third
                ? FirstThirdGainShare * share / third
                : FirstThirdGainShare + (1.0 - FirstThirdGainShare) * (share - third) / (1.0 - third);
            return (TermGainKg - FatGainKg) * gain;
        }

        /// <summary>Growth of the breast volume in ml: linear over the term in pregnancy, the one-month lactation value while nursing, zero otherwise.</summary>
        public static double BreastVolumeChangeMl(PregnancyState? pregnancy, PostpartumState? postpartum)
        {
            if (pregnancy is not null)
            {
                return PregnancyBreastGrowthMl * TermShare(pregnancy);
            }

            return postpartum is { IsBreastfeeding: true } ? LactationBreastGrowthMl : 0.0;
        }

        /// <summary>Label for a portrait: nothing in the first third of the term (the gain is a tenth), "visibly pregnant" in the second, "heavily pregnant, late term" in the last.</summary>
        public static string? VisibleStateLabel(PregnancyState? pregnancy)
        {
            var share = TermShare(pregnancy);
            return share < 1.0 / 3.0 ? null : share < 2.0 / 3.0 ? "visibly pregnant" : "heavily pregnant, late term";
        }

        private static double TermShare(PregnancyState? pregnancy)
        {
            if (pregnancy is null)
            {
                return 0.0;
            }

            var term = pregnancy.ConceivedOn.DaysUntil(pregnancy.EstimatedDueDate);
            return term <= 0 ? 0.0 : Math.Clamp(pregnancy.DaysPregnant / (double)term, 0.0, 1.0);
        }
    }
}
