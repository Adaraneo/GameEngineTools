// InfantMath.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using System;
    using GameEngineTools.World.Core.Time;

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

        /// <summary>Energy of the milk an infant asks for over <paramref name="hours"/> world hours (the rate is per 24 real hours).</summary>
        internal static double MilkKcal(double hours, PhysiologyConfig cfg)
            => cfg.MilkKcalPerDay * hours / 24.0;
    }
}
