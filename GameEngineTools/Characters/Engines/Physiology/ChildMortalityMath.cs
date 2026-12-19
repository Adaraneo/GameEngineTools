// ChildMortalityMath.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using System;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Pure functions of the baseline mortality of a child from birth to the end of childhood, solved from the cumulative targets of the config.</summary>
    internal static class ChildMortalityMath
    {
        /// <summary>Hourly death risk of a child of <paramref name="ageYears"/> world years (<paramref name="daysInYear"/> world days a year); zero from <see cref="PhysiologyConfig.ChildMortalityEndYears"/>.</summary>
        internal static double HourlyRisk(double ageYears, double daysInYear, bool orphaned, PhysiologyConfig cfg)
        {
            if (ageYears < 0.0 || ageYears >= cfg.ChildMortalityEndYears || daysInYear <= 0.0)
            {
                return 0.0;
            }

            var hoursPerDay = WWorld.Spec.HoursPerDay;
            var hoursPerYear = daysInYear * hoursPerDay;
            var ageDays = ageYears * daysInYear;
            double risk;
            if (ageYears < 1.0)
            {
                risk = InfantRisk(ageDays, daysInYear, hoursPerDay, cfg);
            }
            else
            {
                var level = ChildAnnualHazard(cfg);
                risk = (ageYears < cfg.ChildMortalityEarlyYears ? level * cfg.ChildMortalityEarlyHazardRatio : level) / hoursPerYear;
            }

            return risk * (orphaned ? OrphanRatio(ageYears, daysInYear, cfg) : 1.0);
        }

        /// <summary>Mortality rate ratio of an orphan: the nursing value while it should be nursed, then falling linearly to 1 at <see cref="PhysiologyConfig.OrphanedMortalityEndYears"/>.</summary>
        internal static double OrphanRatio(double ageYears, double daysInYear, PhysiologyConfig cfg)
        {
            var nursingEnd = cfg.NursingDays / daysInYear;
            if (ageYears < nursingEnd)
            {
                return cfg.OrphanedInfantMortalityRatio;
            }

            if (ageYears >= cfg.OrphanedMortalityEndYears || cfg.OrphanedMortalityEndYears <= nursingEnd)
            {
                return 1.0;
            }

            var t = (ageYears - nursingEnd) / (cfg.OrphanedMortalityEndYears - nursingEnd);
            return cfg.OrphanedInfantMortalityRatio + (1.0 - cfg.OrphanedInfantMortalityRatio) * t;
        }

        /// <summary>Annual hazard after <see cref="PhysiologyConfig.ChildMortalityEarlyYears"/>: the cumulative hazard from 1 year to the end of childhood divided by the weighted years (the early years count with the ratio).</summary>
        internal static double ChildAnnualHazard(PhysiologyConfig cfg)
        {
            var survivalAtOne = 1.0 - cfg.InfantFirstYearDeathFraction;
            var survivalAtEnd = 1.0 - cfg.ChildDeathFractionToEnd;
            var early = Math.Max(0.0, cfg.ChildMortalityEarlyYears - 1.0);
            var late = Math.Max(0.0, cfg.ChildMortalityEndYears - Math.Max(1.0, cfg.ChildMortalityEarlyYears));
            var weighted = early * cfg.ChildMortalityEarlyHazardRatio + late;
            if (weighted <= 0.0 || survivalAtEnd <= 0.0 || survivalAtEnd >= survivalAtOne)
            {
                return 0.0;
            }

            return -Math.Log(survivalAtEnd / survivalAtOne) / weighted;
        }

        private static double InfantRisk(double ageDays, double daysInYear, double hoursPerDay, PhysiologyConfig cfg)
        {
            var neonatalDays = Math.Min(cfg.InfantNeonatalDays, daysInYear);
            var neonatal = Math.Min(cfg.InfantNeonatalDeathFraction, 0.999);
            var firstYear = Math.Min(cfg.InfantFirstYearDeathFraction, 0.999);
            if (ageDays < neonatalDays)
            {
                return neonatalDays <= 0.0 || neonatal <= 0.0 ? 0.0 : -Math.Log(1.0 - neonatal) / (neonatalDays * hoursPerDay);
            }

            var postDays = daysInYear - neonatalDays;
            if (postDays <= 0.0 || firstYear <= neonatal)
            {
                return 0.0;
            }

            // Survival to 1 year is (1 - neonatal) times the post-neonatal survival.
            return -Math.Log((1.0 - firstYear) / (1.0 - neonatal)) / (postDays * hoursPerDay);
        }
    }
}
