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

    /// <summary>Pure functions of the infant model: the milk and care an infant or toddler asks for.</summary>
    internal static class InfantMath
    {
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

        /// <summary>Days of a month, the unit of the weaning ages in the config (the 13.9 months of Onyango 2002 as 423 days).</summary>
        internal const double DaysPerMonth = 30.4375;

        /// <summary>Draws a child's weaning age in world days: normal around the mean of Sellen 2001, clamped to the configured range (clamp is a pick).</summary>
        internal static double DrawWeaningAgeDays(IRandomSource rng, PhysiologyConfig cfg)
        {
            var u1 = 1.0 - rng.NextUnit();
            var u2 = 1.0 - rng.NextUnit();
            var z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            var months = Math.Clamp(cfg.WeaningMeanMonths + cfg.WeaningSdMonths * z, cfg.WeaningMinMonths, cfg.WeaningMaxMonths);
            return months * DaysPerMonth;
        }

        /// <summary>Energy of the milk a child of <paramref name="ageDays"/> still takes per 24 real hours: falls linearly from nursing to the anchor, stays there until <paramref name="weaningAgeDays"/> and falls to zero over the taper.</summary>
        internal static double ToddlerMilkKcalPerDay(double ageDays, double weaningAgeDays, PhysiologyConfig cfg)
        {
            if (ageDays <= cfg.NursingDays)
            {
                return cfg.MilkKcalPerDay;
            }

            var taperLeft = (weaningAgeDays + cfg.WeaningTaperDays - ageDays) / cfg.WeaningTaperDays;
            var taper = Math.Clamp(taperLeft, 0.0, 1.0);
            if (ageDays >= weaningAgeDays + cfg.WeaningTaperDays)
            {
                return 0.0;
            }

            var breastfed = ageDays <= cfg.ToddlerMilkAnchorDays
                ? Lerp(cfg.MilkKcalPerDay, cfg.ToddlerMilkKcalAtAnchor, (ageDays - cfg.NursingDays) / (cfg.ToddlerMilkAnchorDays - cfg.NursingDays))
                : cfg.ToddlerMilkKcalAtAnchor;
            return breastfed * taper;
        }

        /// <summary>The care a weaned child asks for over <paramref name="hours"/> world hours: its milk, the food that makes up the rest of its energy, and water when it is thirsty (at most what the stomach empties in that time).</summary>
        internal static (double MilkKcal, double FoodKcal, double WaterL) ToddlerCare(double ageDays, double ageWorldYears, double hours, PhysiologyState state, SexBiology sex, double weightKg, PhysiologyConfig cfg)
        {
            // Up to 24 months the curve between nursing and the Butte value; from there the requirement follows the child's own weight and weight gain (Torun 2005).
            var perDay = ageDays < cfg.ToddlerEnergyDays
                ? ToddlerEnergyKcalPerDay(ageDays, cfg)
                : ChildEnergyMath.RequirementKcalPerDay(sex, weightKg, ageWorldYears, GrowthReference.WeightGainGramsPerDay(sex, ageWorldYears));
            var total = perDay * hours / 24.0;
            var milk = Math.Min(ToddlerMilkKcalPerDay(ageDays, state.WeaningAgeDays, cfg) * hours / 24.0, total);
            var water = state.Thirst >= cfg.ToddlerAsksForWaterThirst
                ? Math.Min(Math.Max(0.0, state.WaterDeficitL - state.GutWaterL), cfg.WaterGastricEmptyingLitresPerHour * hours)
                : 0.0;
            return (milk, total - milk, water);
        }

        /// <summary>Closes the open energy request of the growth deficit account: the unmet share of what was asked adds to the deficit z in proportion to the years it covered, while the child was inside the window.</summary>
        internal static PhysiologyState SettleGrowthDeficit(PhysiologyState state, double ageWorldYears, PhysiologyConfig cfg)
        {
            if (state.GrowthRequestedKcal <= 0.0)
            {
                return state;
            }

            var unmet = Math.Clamp(1.0 - state.GrowthFedKcal / state.GrowthRequestedKcal, 0.0, 1.0);
            var inWindow = ageWorldYears - state.GrowthRequestYears < cfg.GrowthDeficitWindowYears;
            var deficit = inWindow ? state.GrowthDeficitZ + cfg.GrowthDeficitZPerUnmetYear * unmet * state.GrowthRequestYears : state.GrowthDeficitZ;
            return state with { GrowthDeficitZ = deficit, GrowthRequestedKcal = 0.0, GrowthFedKcal = 0.0, GrowthRequestYears = 0.0 };
        }

        /// <summary>Opens the request of this tick in the growth deficit account (the age of its start is inside the window; later requests are not kept).</summary>
        internal static PhysiologyState OpenGrowthRequest(PhysiologyState state, double kcal, double years)
            => kcal > 0.0 ? state with { GrowthRequestedKcal = kcal, GrowthFedKcal = 0.0, GrowthRequestYears = years } : state;

        private static double Lerp(double from, double to, double t) => from + (to - from) * t;

        /// <summary>Energy of the milk an infant asks for over <paramref name="hours"/> world hours (the rate is per 24 real hours).</summary>
        internal static double MilkKcal(double hours, PhysiologyConfig cfg)
            => cfg.MilkKcalPerDay * hours / 24.0;
    }
}
