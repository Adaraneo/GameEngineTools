// InfantMath.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using System;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Pure functions of the infant model: the baseline mortality of the nursing months and the milk an infant asks for.</summary>
    internal static class InfantMath
    {
        /// <summary>Hourly death risk of an infant, from the neonatal and post-neonatal shares of live births; zero once nursing is over.</summary>
        internal static double HourlyRisk(double ageDays, bool orphaned, PhysiologyConfig cfg)
        {
            if (ageDays < 0.0 || ageDays >= cfg.NursingDays)
            {
                return 0.0;
            }

            var hoursPerDay = WWorld.Spec.HoursPerDay;
            var neonatal = ageDays < cfg.InfantNeonatalDays;
            var fraction = neonatal ? cfg.InfantNeonatalDeathFraction : cfg.InfantPostNeonatalDeathFraction;
            var days = neonatal ? cfg.InfantNeonatalDays : cfg.NursingDays - cfg.InfantNeonatalDays;
            if (fraction <= 0.0 || days <= 0.0)
            {
                return 0.0;
            }

            var risk = -Math.Log(1.0 - Math.Min(fraction, 0.999)) / (days * hoursPerDay);
            return orphaned ? risk * cfg.OrphanedInfantMortalityRatio : risk;
        }

        /// <summary>Energy a pregnancy takes from the reserve over <paramref name="hours"/> world hours: the second- and third-trimester requirement (per 24 real hours) less the fat she deposits, which a fed woman keeps; nothing in the first third.</summary>
        internal static double PregnancyKcal(PregnancyState? pregnancy, WDateOnly today, double hours, PhysiologyConfig cfg)
        {
            if (pregnancy is null)
            {
                return 0.0;
            }

            var term = pregnancy.ConceivedOn.DaysUntil(pregnancy.EstimatedDueDate);
            if (term <= 0)
            {
                return 0.0;
            }

            var share = pregnancy.ConceivedOn.DaysUntil(today) / (double)term;
            var requirement = share < 1.0 / 3.0 ? 0.0 : share < 2.0 / 3.0 ? cfg.PregnancySecondTrimesterKcalPerDay : cfg.PregnancyThirdTrimesterKcalPerDay;
            if (requirement <= 0.0)
            {
                return 0.0;
            }

            return Math.Max(0.0, requirement - FatDepositKcal(pregnancy, today, 24.0, cfg)) * hours / 24.0;
        }

        /// <summary>Energy of the fat a pregnancy lays down over <paramref name="hours"/> world hours: <see cref="GestationalBody.FatGainKg"/> spread evenly over the second and third thirds of the term (per 24 real hours); zero in the first third.</summary>
        internal static double FatDepositKcal(PregnancyState? pregnancy, WDateOnly today, double hours, PhysiologyConfig cfg)
        {
            if (pregnancy is null)
            {
                return 0.0;
            }

            var term = pregnancy.ConceivedOn.DaysUntil(pregnancy.EstimatedDueDate);
            if (term <= 0 || pregnancy.ConceivedOn.DaysUntil(today) / (double)term < 1.0 / 3.0)
            {
                return 0.0;
            }

            return GestationalBody.FatGainKg * cfg.FatEnergyKcalPerKg / (term * 2.0 / 3.0) * hours / 24.0;
        }

        /// <summary>Days of fat deposit a woman can owe before the lack of food is not made up later; pick.</summary>
        internal const double FatDepositCatchUpDays = 2.0;

        /// <summary>Total energy a child of <paramref name="ageDays"/> needs per 24 real hours: the milk of nursing up to the end of nursing, then linear to the toddler requirement, then flat.</summary>
        internal static double ToddlerEnergyKcalPerDay(double ageDays, PhysiologyConfig cfg)
        {
            if (ageDays <= cfg.NursingDays)
            {
                return cfg.MilkKcalPerDay;
            }

            if (ageDays >= cfg.ToddlerEnergyDays)
            {
                return cfg.ToddlerEnergyKcalPerDay;
            }

            return Lerp(cfg.MilkKcalPerDay, cfg.ToddlerEnergyKcalPerDay, (ageDays - cfg.NursingDays) / (cfg.ToddlerEnergyDays - cfg.NursingDays));
        }

        /// <summary>Energy of the milk a child of <paramref name="ageDays"/> still takes per 24 real hours: falls linearly from nursing to the anchor and through the two anchors to the end of weaning.</summary>
        internal static double ToddlerMilkKcalPerDay(double ageDays, PhysiologyConfig cfg)
        {
            if (ageDays <= cfg.NursingDays)
            {
                return cfg.MilkKcalPerDay;
            }

            if (ageDays >= cfg.WeaningEndDays)
            {
                return 0.0;
            }

            if (ageDays <= cfg.ToddlerMilkAnchorDays)
            {
                return Lerp(cfg.MilkKcalPerDay, cfg.ToddlerMilkKcalAtAnchor, (ageDays - cfg.NursingDays) / (cfg.ToddlerMilkAnchorDays - cfg.NursingDays));
            }

            if (ageDays <= cfg.ToddlerMilkSecondAnchorDays)
            {
                return Lerp(cfg.ToddlerMilkKcalAtAnchor, cfg.ToddlerMilkKcalAtSecondAnchor, (ageDays - cfg.ToddlerMilkAnchorDays) / (cfg.ToddlerMilkSecondAnchorDays - cfg.ToddlerMilkAnchorDays));
            }

            return Lerp(cfg.ToddlerMilkKcalAtSecondAnchor, 0.0, (ageDays - cfg.ToddlerMilkSecondAnchorDays) / (cfg.WeaningEndDays - cfg.ToddlerMilkSecondAnchorDays));
        }

        /// <summary>The care a weaned child asks for over <paramref name="hours"/> world hours: its milk, the food that makes up the rest of its energy, and water when it is thirsty (at most what the stomach empties in that time).</summary>
        internal static (double MilkKcal, double FoodKcal, double WaterL) ToddlerCare(double ageDays, double ageWorldYears, double hours, PhysiologyState state, SexBiology sex, double weightKg, PhysiologyConfig cfg)
        {
            // Up to 24 months the curve between nursing and the Butte value; from there the requirement follows the child's own weight and weight gain (Torun 2005).
            var perDay = ageDays < cfg.ToddlerEnergyDays
                ? ToddlerEnergyKcalPerDay(ageDays, cfg)
                : ChildEnergyMath.RequirementKcalPerDay(sex, weightKg, ageWorldYears, GrowthReference.WeightGainGramsPerDay(sex, ageWorldYears));
            var total = perDay * hours / 24.0;
            var milk = Math.Min(ToddlerMilkKcalPerDay(ageDays, cfg) * hours / 24.0, total);
            var water = state.Thirst >= cfg.ToddlerAsksForWaterThirst
                ? Math.Min(Math.Max(0.0, state.WaterDeficitL - state.GutWaterL), cfg.WaterGastricEmptyingLitresPerHour * hours)
                : 0.0;
            return (milk, total - milk, water);
        }

        private static double Lerp(double from, double to, double t) => from + (to - from) * t;

        /// <summary>Energy of the milk an infant asks for over <paramref name="hours"/> world hours (the rate is per 24 real hours).</summary>
        internal static double MilkKcal(double hours, PhysiologyConfig cfg)
            => cfg.MilkKcalPerDay * hours / 24.0;
    }
}
