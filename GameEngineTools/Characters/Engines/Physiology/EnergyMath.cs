// EnergyMath.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using System;
    using static GameEngineTools.Characters.Engines.ActionNames;

    /// <summary>
    /// Pure energy balance of the body: basal rate, expenditure by activity, and how a surplus or deficit changes fat and fat-free mass.
    /// Design, sources and picks: docs/plans/energy-reserve.md; every coefficient not cited there is a pick, see <see cref="PhysiologyConfig"/>.
    /// </summary>
    internal static class EnergyMath
    {
        // Mifflin et al. 1990 (Am J Clin Nutr 51:241, PMID 2305711): REE = 10 weight + 6.25 height - 5 age + 5 (men) or - 161 (women).
        private const double MifflinWeight = 10.0;
        private const double MifflinHeight = 6.25;
        private const double MifflinAge = 5.0;
        private const double MifflinMale = 5.0;
        private const double MifflinFemale = -161.0;

        // Floor so a very light or old body never gets a non-positive rate.
        private const double MinBasalKcalPerDay = 500.0;

        // Age of the reference body the hunger rates are scaled against (pick).
        private const double ReferenceAgeYears = 30.0;

        /// <summary>The body at the start: fat from the given fraction of the weight, the rest fat-free; the fat mass never starts below the configured minimum.</summary>
        internal static EnergyReserveState Initial(double weightKg, double bodyFatFraction, PhysiologyConfig cfg)
        {
            var fat = Math.Max(cfg.MinFatKg, weightKg * Math.Clamp(bodyFatFraction, 0.0, 0.7));
            var lean = Math.Max(cfg.MinLeanKg, weightKg - fat);
            return new EnergyReserveState(fat, lean, fat);
        }

        /// <summary>Total body weight in kg.</summary>
        internal static double WeightKg(EnergyReserveState r)
            => r.FatKg + r.LeanKg;

        /// <summary>Resting energy expenditure in kcal per day (Mifflin–St Jeor), before any starvation adaptation.</summary>
        internal static double BasalKcalPerDay(double weightKg, double heightCm, double ageYears, bool female)
        {
            var rate = MifflinWeight * weightKg + MifflinHeight * heightCm - MifflinAge * ageYears + (female ? MifflinFemale : MifflinMale);
            return Math.Max(MinBasalKcalPerDay, rate);
        }

        /// <summary>1 for a body whose fat is at its reference, falling to 1 minus the configured maximum as the fat is depleted (direction after Dulloo and Jacquet 1998, magnitude a pick).</summary>
        internal static double Adaptation(EnergyReserveState r, PhysiologyConfig cfg)
            => 1.0 - cfg.StarvationBmrAdaptationMax * Depletion(r);

        /// <summary>How much of its reference fat the body has lost, 0 to 1.</summary>
        internal static double Depletion(EnergyReserveState r)
            => r.FatReferenceKg > 0.0 ? Math.Clamp(1.0 - r.FatKg / r.FatReferenceKg, 0.0, 1.0) : 0.0;

        /// <summary>The action's MET with the cost above rest reduced as the fat is depleted (a starving body moves less and more cheaply); rest and sleep are not reduced.</summary>
        internal static double EffectiveMet(EnergyReserveState r, string? action, PhysiologyConfig cfg)
        {
            var met = MetOf(action, cfg);
            return met <= 1.0 ? met : 1.0 + (met - 1.0) * (1.0 - cfg.StarvationActivityReductionMax * Depletion(r));
        }

        /// <summary>Energy cost of an action in MET (multiples of the resting rate): the task's MET for field labour, the sleep factor asleep, the waking baseline for everything else.</summary>
        internal static double MetOf(string? action, PhysiologyConfig cfg) => action switch
        {
            Plough => cfg.PloughMet,
            Sow => cfg.SowMet,
            Reap => cfg.ReapMet,
            Thresh => cfg.ThreshMet,
            Sleep => cfg.SleepEnergyFactor,
            _ => cfg.AwakeBaselineMet
        };

        /// <summary>Resting energy in kcal over the given hours: the basal rate of this body after the starvation adaptation, at 1 MET (what the Minnesota resting expenditure measures).</summary>
        internal static double RestingKcal(EnergyReserveState r, double hours, double heightCm, double ageYears, bool female, PhysiologyConfig cfg)
            => BasalKcalPerDay(WeightKg(r), heightCm, ageYears, female) / 24.0 * Adaptation(r, cfg) * hours;

        /// <summary>Energy spent in kcal over the given hours doing the action.</summary>
        internal static double ExpenditureKcal(EnergyReserveState r, string? action, double hours, double heightCm, double ageYears, bool female, PhysiologyConfig cfg)
            => RestingKcal(r, hours, heightCm, ageYears, female, cfg) * EffectiveMet(r, action, cfg);

        /// <summary>
        /// Moves the stores by a net energy (kcal; negative = deficit). Fat and fat-free mass change in the Forbes proportion (Hall 2007, doi:10.1017/S0007114507691946),
        /// the energy of the change is fat at its density plus the fat-free change at its own (Hall 2008, doi:10.1038/sj.ijo.0803720); at the fat floor the rest of a deficit comes from fat-free mass.
        /// </summary>
        internal static EnergyReserveState Apply(EnergyReserveState r, double netKcal, PhysiologyConfig cfg)
        {
            if (netKcal == 0.0 || double.IsNaN(netKcal))
                return r;

            var fat = Math.Max(r.FatKg, cfg.MinFatKg);
            var lean = r.LeanKg;
            var ratio = cfg.ForbesConstantKg / fat;
            var energyPerFatKg = cfg.FatEnergyKcalPerKg + cfg.LeanChangeEnergyKcalPerKg * ratio;
            var dFat = netKcal / energyPerFatKg;
            var dLean = dFat * ratio;

            if (fat + dFat < cfg.MinFatKg)
            {
                // The fat that is left is spent; the rest of the deficit is covered by fat-free mass alone.
                var takenFat = cfg.MinFatKg - fat;
                var takenLean = takenFat * ratio;
                var covered = takenFat * energyPerFatKg;
                dFat = takenFat;
                dLean = takenLean + (netKcal - covered) / cfg.LeanChangeEnergyKcalPerKg;
            }

            return r with
            {
                FatKg = Math.Max(cfg.MinFatKg, fat + dFat),
                LeanKg = Math.Max(cfg.MinLeanKg, lean + dLean)
            };
        }

        /// <summary>How much faster than the reference body (config mass and height, age 30, male) this body's hunger rises: its resting expenditure against the reference one (appetite follows resting rate and fat-free mass, Caudwell et al. 2013, doi:10.3945/ajcn.111.029975); 1 before the stores exist.</summary>
        internal static double AppetiteFactor(EnergyReserveState? r, double heightCm, double ageYears, bool female, PhysiologyConfig cfg)
        {
            if (r is null)
                return 1.0;

            var reference = BasalKcalPerDay(cfg.BodyMassKg, cfg.ReferenceHeightCm, ReferenceAgeYears, false);
            return BasalKcalPerDay(WeightKg(r), heightCm, ageYears, female) * Adaptation(r, cfg) / reference;
        }

        /// <summary>Hunger points added in the given hours by the fat deficit against the reference: the configured kcal per day for each kg below it, negative for a surplus (Polidori et al. 2016, doi:10.1002/oby.21653).</summary>
        internal static double AppetiteFeedbackPoints(EnergyReserveState? r, double hours, PhysiologyConfig cfg)
        {
            if (r is null || cfg.KcalPerHungerPoint <= 0.0)
                return 0.0;

            var deficitKg = r.FatReferenceKg - r.FatKg;
            return cfg.AppetiteFeedbackKcalPerDayPerKg * deficitKg / 24.0 * hours / cfg.KcalPerHungerPoint;
        }

        /// <summary>Moves the defended fat towards the actual fat with the rise or fall time constant (exponential, so the result does not depend on the step); the fall is the slower.</summary>
        internal static EnergyReserveState AdvanceSetPoint(EnergyReserveState r, double hours, double hoursPerYear, PhysiologyConfig cfg)
        {
            var years = r.FatKg > r.FatReferenceKg ? cfg.SetPointRiseYears : cfg.SetPointFallYears;
            if (years <= 0.0 || hoursPerYear <= 0.0 || hours <= 0.0)
                return r;

            var share = 1.0 - Math.Exp(-hours / (years * hoursPerYear));
            return r with { FatReferenceKg = r.FatReferenceKg + (r.FatKg - r.FatReferenceKg) * share };
        }

        /// <summary>Muscle fraction after the fat-free mass changed: muscle changes in proportion to the fat-free mass (Gallagher et al. 2000, doi:10.1152/ajpendo.2000.279.1.E124; a lower bound for starvation, where cell mass falls faster, Hargrove et al. 2008).</summary>
        internal static double MuscleAfterLeanChange(double muscleFraction, double leanBefore, double leanAfter)
            => leanBefore > 0.0 ? muscleFraction * leanAfter / leanBefore : muscleFraction;

        /// <summary>Fat-free mass after the muscle fraction changed (sarcopenia): only the muscle share of it follows, the rest of the fat-free mass stays.</summary>
        internal static double LeanAfterMuscleChange(double lean, double muscleBefore, double muscleAfter, bool female, PhysiologyConfig cfg)
        {
            if (muscleBefore <= 0.0)
                return lean;

            var share = female ? cfg.MuscleShareOfLeanFemale : cfg.MuscleShareOfLeanMale;
            return Math.Max(cfg.MinLeanKg, lean * (1.0 + share * (muscleAfter / muscleBefore - 1.0)));
        }

        /// <summary>Body mass index in kg/m2 from the stores and the height; 0 when the height is unknown.</summary>
        internal static double Bmi(EnergyReserveState r, double heightCm)
            => heightCm > 0.0 ? WeightKg(r) / Math.Pow(heightCm / 100.0, 2) : 0.0;

        /// <summary>BMI at which starvation is lethal: about 13 in men and 11 in women (Henry 1990, from secondary summaries).</summary>
        internal static double LethalBmi(bool female, PhysiologyConfig cfg)
            => female ? cfg.StarvationLethalBmiFemale : cfg.StarvationLethalBmiMale;

        /// <summary>Hourly death risk from emaciation: zero above the onset BMI, rising linearly to the configured maximum at the lethal BMI (shape and maximum are picks).</summary>
        internal static double StarvationRiskPerHour(EnergyReserveState? r, double heightCm, bool female, PhysiologyConfig cfg)
        {
            var bmi = r is null ? 0.0 : Bmi(r, heightCm);
            if (bmi <= 0.0)
                return 0.0;

            var lethal = LethalBmi(female, cfg);
            var onset = lethal + cfg.StarvationOnsetBmiMargin;
            return cfg.StarvationMaxRiskPerHour * Math.Clamp((onset - bmi) / (onset - lethal), 0.0, 1.0);
        }

        /// <summary>Lowest hunger score a thin body keeps: zero at the underweight BMI, rising linearly to the configured maximum at the lethal BMI (semistarvation raises hunger, Keys 1950; values a pick).</summary>
        internal static double HungerFloor(EnergyReserveState? r, double heightCm, bool female, PhysiologyConfig cfg)
        {
            var bmi = r is null ? 0.0 : Bmi(r, heightCm);
            if (bmi <= 0.0)
                return 0.0;

            var lethal = LethalBmi(female, cfg);
            return cfg.HungerFloorMax * Math.Clamp((cfg.HungerFloorBmi - bmi) / (cfg.HungerFloorBmi - lethal), 0.0, 1.0);
        }
    }
}
