// DefaultPhysiologyEngine.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using System;
    using Characters.Core;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Logging;
    using GameEngineTools.World.Core.Astro;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using static ActionNames;

    /// <summary>
    /// Default implementation of the physiology engine.
    /// Models homeostasis (energy, hunger, thirst, pain, immune system, fever) and, for female
    /// characters of sufficient age, the menstrual cycle including ovulation, conception, pregnancy
    /// discovery, and birth.
    /// </summary>
    /// <remarks>
    /// Continuous drift is applied in <see cref="Tick"/> proportional to elapsed game hours.
    /// Discrete one-time effects (sleep recovery, sexual encounters) are applied in <see cref="Handle"/>.
    /// All state mutations produce a new <see cref="PhysiologyState"/> record; the engine is
    /// functionally pure once the random source is fixed.
    /// </remarks>
    internal sealed class DefaultPhysiologyEngine : IPhysiologyEngine
    {
        /// <summary>Gets the current physiological state of the character.</summary>
        public PhysiologyState State { get; private set; }

        /// <summary>Gets the configuration used to drive physiological drift and cycle behaviour.</summary>
        public PhysiologyConfig Config { get; }

        // The configuration for this character's body (see PhysiologyConfig.ForBody), re-made when the body mass changes.
        private PhysiologyConfig? _bodyConfig;
        private double _bodyConfigFor;

        private PhysiologyConfig BodyConfig => _bodyConfig ?? Config;

        private void UseBody(IHumanContext ctx)
        {
            var kg = ctx.BodyMassKg > 0.0 ? ctx.BodyMassKg : Config.BodyMassKg;
            if (_bodyConfig is null || Math.Abs(kg - _bodyConfigFor) > 0.05)
            {
                _bodyConfig = Config.ForBody(kg);
                _bodyConfigFor = kg;
            }
        }

        private readonly ILogger _log;
        private readonly IRandomSource _rng;
        private readonly double _menarcheAge;
        private readonly double _pubertyOnsetAge;
        private readonly MenstrualCycleConfig _cycleCfg;

        private double _accHours;
        private double _injuryAccHours;
        private double _postpartumAccHours;
        private bool _mensesOn;
        private readonly WDateOnly _birthDate;
        private readonly SexBiology _biology;
        private readonly Bereavement.BereavementConfig _bereavementCfg;

        /// <summary>
        /// Optional world object provider for resolving nutritional profiles
        /// of consumed objects. <c>null</c> = use config defaults for all food.
        /// </summary>
        private readonly IWorldObjectProvider? _objectProvider;

        /// <summary>
        /// Initialises the engine, computing an initial <see cref="PhysiologyState"/> including
        /// a seeded menstrual cycle when <paramref name="biology"/> is
        /// <see cref="SexBiology.Female"/>, the cycle is enabled in config, and
        /// <paramref name="now"/> minus <paramref name="birthDate"/> meets the minimum age.
        /// </summary>
        /// <param name="cfg">Physiology configuration (energy recovery, pain recovery, conception rates, etc.).</param>
        /// <param name="cycleCfg">Menstrual cycle configuration (mean length, variability, menses days).</param>
        /// <param name="loggerFactory">Logger factory injected by the DI container.</param>
        /// <param name="rng">Random source; use <c>ZeroRandom</c> in tests for determinism.</param>
        /// <param name="biology">Biological sex of the character — cycle only initialises for Female.</param>
        /// <param name="birthDate">Character birth date, used to check minimum cycle age.</param>
        /// <param name="now">Current in-world date at engine construction.</param>
        public DefaultPhysiologyEngine(
            IOptions<PhysiologyConfig> cfg,
            IOptions<MenstrualCycleConfig> cycleCfg,
            ILoggerFactory loggerFactory,
            IRandomSource rng,
            SexBiology biology,
            WDateOnly birthDate,
            WDateOnly now,
            IWorldObjectProvider? objectProvider = null,
            IOptions<Bereavement.BereavementConfig>? bereavementCfg = null)
        {
            Config = cfg.Value;
            _cycleCfg = cycleCfg.Value;
            _birthDate = birthDate;
            _biology = biology;
            _bereavementCfg = bereavementCfg?.Value ?? new Bereavement.BereavementConfig();

            _log = loggerFactory.CreateLogger<DefaultPhysiologyEngine>();
            _rng = rng;

            _menarcheAge = biology == SexBiology.Female
                ? Math.Clamp(BodyConfig.MenarcheMeanAge + Normal(rng, 0, BodyConfig.MenarcheAgeStdDev), BodyConfig.MenstrualCycleBeginsInAge, BodyConfig.MenarcheMeanAge + 3 * BodyConfig.MenarcheAgeStdDev)
                : 0.0;

            var initialCycle = (BodyConfig.EnableMenstrualCycle && biology == SexBiology.Female && ComputeAgeYears(now) >= Math.Ceiling(_menarcheAge) && now != default)
                ? SeedCycle(_cycleCfg, rng, now)
                : null;

            _pubertyOnsetAge = biology == SexBiology.Male
                ? Math.Clamp(BodyConfig.MalePubertyOnsetMeanAge + Normal(rng, 0, BodyConfig.MalePubertyOnsetAgeStdDev), 8.0, BodyConfig.MalePubertyOnsetMeanAge + 3 * BodyConfig.MalePubertyOnsetAgeStdDev)
                : 0.0;

            var initialTestosterone = (BodyConfig.EnableTestosteroneCycle && biology == SexBiology.Male)
                ? new TestosteroneState(Level: 60 * (now != default ? PubertyFactor(ComputeAgeYears(now)) : 1.0))
                : null;

            _objectProvider = objectProvider;

            // Only a character still under the dependency age ever takes milk, so only it draws a weaning age (the others keep the mean).
            var weaningAgeDays = now == default || ComputeAgeYears(now) < BodyConfig.ChildDependencyYears
                ? InfantMath.DrawWeaningAgeDays(rng, BodyConfig)
                : BodyConfig.WeaningMeanMonths * InfantMath.DaysPerMonth;

            // Only a character still growing draws a spurt velocity (SITAR gamma, clamped to two SD); the others keep the median curve.
            var spurtVelocity = now == default || ComputeAgeYears(now) < Generation.GrowthReference.AdultAgeYears
                ? Math.Clamp(Normal(rng, 0.0, BodyConfig.SpurtVelocitySd), -2.0 * BodyConfig.SpurtVelocitySd, 2.0 * BodyConfig.SpurtVelocitySd)
                : 0.0;

            State = new PhysiologyState(
                Energy: 70,
                SleepDebtHours: 2,
                Hunger: 25,
                Thirst: 20,
                Pain: 5,
                ImmuneLoad: 10,
                BodyTempDelta: 0,
                Cycle: initialCycle,
                Nutrition: BodyConfig.EnableNutrition ? new NutritionState() : null,
                Testosterone: initialTestosterone,
                Aging: new PhysicalAgingState(AgeYears: now != default ? ComputeAgeYears(now) : 0),
                PubertyTimingYears: biology == SexBiology.Female ? _menarcheAge - BodyConfig.MenarcheMeanAge
                    : biology == SexBiology.Male ? _pubertyOnsetAge - BodyConfig.MalePubertyOnsetMeanAge : 0.0,
                WeaningAgeDays: weaningAgeDays,
                SpurtVelocity: spurtVelocity);

            _mensesOn = initialCycle?.Phase == CyclePhase.Menses;
        }

        /// <summary>
        /// Returns the character's age in whole years, correctly adjusted for birth month and day.
        /// Used for discrete guards (menopause, cycle init, testosterone aging).
        /// </summary>
        private int ComputeAgeYears(WDateOnly today)
        {
            var age = today.Year - _birthDate.Year;
            if (today.Month < _birthDate.Month ||
                (today.Month == _birthDate.Month && today.Day < _birthDate.Day))
                age--;
            return Math.Max(0, age);
        }

        /// <summary>
        /// Returns the character's fractional age in years for continuous growth calculations
        /// (hair greying, wrinkles, sarcopenia). More precise than integer age.
        /// </summary>
        private double ComputeAgeYearsFractional(WDateOnly today)
        {
            // Approximate days elapsed since birth, divided by the length of the current calendar year.
            var days = today.DayIndex - _birthDate.DayIndex;
            return Math.Max(0.0, days / (double)WWorld.Spec.Calendar.DaysInYear(today.Year));
        }

        #region Drift computation

        /// <summary>
        /// Hours of this tick during which a short consuming action (<c>Eat</c>, <c>EatStored</c>, <c>Drink</c>) is really going on. The plan reaches Physiology one step
        /// after it is chosen (Physiology runs before Behavior), lasts its expected duration, and the decision that replaces it comes only at the next decision step, so
        /// counting the whole step would make a ten minute drink worth a whole thirty minute step.
        /// </summary>
        internal static double ActionHours(GameEngineTools.Characters.Engines.Behavior.PlannedAction plan, WDateTime now, WTimeSpan dt, double h)
        {
            // The lag is however long Physiology took to see the plan, at most one step (a plan seen at its own start has none).
            var lag = WTimeSpan.Min(dt, now > plan.Start ? now - plan.Start : WTimeSpan.Zero);
            var from = plan.Start + lag;
            var to = from + plan.ExpectedDuration;
            var end = now + dt;
            var lo = now > from ? now : from;
            var hi = end < to ? end : to;
            return Math.Clamp(WDateTime.Difference(hi, lo).TotalHours, 0.0, h);
        }

        /// <summary>Activity of an action in MET, 1 being quiet seated rest: what the heat model produces its heat from (the task's MET for field labour, the sleep factor asleep).</summary>
        internal static double ActivityOf(string? action, PhysiologyConfig config) => action switch
        {
            Plough => config.PloughMet,
            Sow => config.SowMet,
            Reap => config.ReapMet,
            Thresh => config.ThreshMet,
            Sleep => config.SleepActivityFactor,
            _ => 1.0
        };

        /// <summary>How much faster than an ordinary waking hour an action burns energy and raises hunger: the task's MET against the waking baseline, 1 for everything else.</summary>
        internal static double MetabolicFactorOf(string? action, PhysiologyConfig config) => action is Plough or Sow or Reap or Thresh
            ? Math.Max(1.0, ActivityOf(action, config) / Math.Max(1.0, config.AwakeBaselineMet))
            : 1.0;

        /// <summary>
        /// Computes the continuous physiological drift for a single tick as a pure
        /// function of the current action, elapsed hours, and configuration.
        /// </summary>
        /// <remarks>
        /// Single source of truth for baseline action-driven drift. Intentionally
        /// <c>static</c> and side-effect free (no engine fields, no state mutation,
        /// no events, no RNG) so it can be unit-tested exhaustively and can never be
        /// accidentally duplicated in <see cref="Handle"/> — the cause of BUG-1/2/3.
        /// State-dependent inputs (post-menopause immune factor, per-object hydration)
        /// are passed in as parameters, keeping the decision logic in <see cref="Tick"/>.
        /// </remarks>
        /// <param name="action">Current plan name (see <see cref="ActionNames"/>), or null when idle.</param>
        /// <param name="h">Elapsed game hours this tick (already sanitised by <c>SafeHours</c>).</param>
        /// <param name="config">Drift rate configuration.</param>
        /// <param name="hydrationGain">Per-object hydration gain for <c>Drink</c>, or null for the config default.</param>
        /// <param name="immuneDecayFactor">Multiplier on immune recovery (e.g. 0.7 post-menopause); pass 1.0 for default.</param>
        /// <param name="airCelsius">Air temperature around the character; above the comfort point it adds sweat, hence thirst.</param>
        /// <param name="waterDeficitL">Body water deficit in litres; the kidneys conserve as it grows, so the water lost without sweat falls toward the obligatory rate.</param>
        /// <returns>The additive deltas to apply to the physiological state this tick.</returns>
        internal static PhysiologyDrift ComputeDrift(
            string? action,
            double h,
            PhysiologyConfig config,
            double? hydrationGain,
            double immuneDecayFactor,
            double airCelsius = 20.0,
            double waterDeficitL = 0.0)
        {
            // Energy: depletes while awake, slower during self-care, untouched during sleep
            // (sleep recovery is a one-time effect in Handle(SleepEnded), NOT here).
            // Field labour burns more of each: the awake rates are multiplied by the task's MET against the waking baseline.
            var activity = ActivityOf(action, config);
            var exertion = MetabolicFactorOf(action, config);

            var energy = action switch
            {
                SelfCare => config.EnergyDriftSelfCarePerHour * h,
                Sleep => 0.0,
                _ => config.EnergyDriftAwakePerHour * h * exertion
            };

            // Hunger: rises with the energy spent, also while eating; eating relieves it by the energy of what was eaten (FoodConsumed), not by time.
            var hunger = action switch
            {
                Sleep => config.HungerDriftSleepPerHour * h,
                _ => config.HungerDriftAwakePerHour * h * exertion
            };

            // Thirst: same pattern. Drink uses the object's hydration value when supplied.
            // Work and heat do not multiply the base rate: the sweat they make is added on top (litres converted to thirst points).
            var sweatThirst = HeatMath.SweatThirstPerHour(HeatMath.PotentialSweat(HeatMath.HeatProduction(activity, airCelsius, config), config), config);
            var thirst = action switch
            {
                Drink => -(hydrationGain ?? config.ThirstDrinkingGainPerHour) * h,
                Sleep => (WaterMath.LossPointsPerHour(true, waterDeficitL, config) + sweatThirst) * h,
                _ => (WaterMath.LossPointsPerHour(false, waterDeficitL, config) + sweatThirst) * h
            };

            // Pain: passive recovery always; sleep adds its bonus; self-care is strongest.
            var pain = action switch
            {
                SelfCare => -config.PainSelfCareRecoveryPerHour * h,
                Sleep => -(config.PainPassiveRecoveryPerHour + config.PainSleepRecoveryPerHour) * h,
                _ => -config.PainPassiveRecoveryPerHour * h
            };

            // Immune load: recovers slowly by default, faster during self-care; the decay
            // factor (<= 1.0) slows recovery for states such as post-menopause.
            var immune = action switch
            {
                SelfCare => config.ImmuneDriftSelfCarePerHour * h * immuneDecayFactor,
                _ => config.ImmuneDriftAwakePerHour * h * immuneDecayFactor
            };

            return new PhysiologyDrift(energy, hunger, thirst, pain, immune);
        }

        #endregion Drift computation

        /// <summary>
        /// Advances continuous physiological drift by one time step.
        /// Called each game tick to apply gradual changes to energy, hunger, thirst, pain,
        /// immune load, and body temperature, modulated by the character's current action.
        /// Also advances the menstrual cycle day counter (once per accumulated 24 game hours)
        /// or pregnancy progression if the character is pregnant.
        /// </summary>
        /// <param name="now">Current in-world date-time, used for pregnancy/cycle date calculations.</param>
        /// <param name="dt">Elapsed time since the last tick; drift is scaled by <c>dt.TotalHours</c>.</param>
        /// <param name="ctx">
        /// Character context providing <c>ctx.Snapshot.Behavior.CurrentPlan?.Name</c> to select
        /// action-specific drift branches (Sleep, Eat, Drink, SelfCare, or default awake rate).
        /// </param>
        /// <param name="outbox">Collector for cycle and pregnancy domain events.</param>
        public void Tick(WDateTime now, WTimeSpan dt, IHumanContext ctx, IEventCollector outbox)
        {
            UseBody(ctx);
            var h = SafeHours(dt);
            var s = State;
            // Calendar-scale rates follow the world's day and year length, which are configurable per planet.
            var hoursPerDay = (double)WWorld.Spec.HoursPerDay;
            var hoursPerYear = WWorld.Spec.HoursInYear(now.Date.Year);

            // Dead characters do not drift — death is terminal. This also covers the
            // combat path: once CharacterDied is handled in Phase A (Status → Dead),
            // any remaining Phase B physiology tick is a no-op.
            if (s.Status == StatusType.Dead)
                return;

            var action = ctx.Snapshot.Behavior.CurrentPlan?.Name;
            var nutProfile = ResolveNutritionalProfile(ctx);

            // Post-menopause: estrogen lost → slower immune recovery (30% slowdown).
            // This state-driven factor stays in Tick() and enters ComputeDrift as a parameter.
            var isPostMenopauseImmune = s.Cycle?.Phase == CyclePhase.Paused
                && s.Pregnancy is null && (s.Aging?.AgeYears ?? 0) >= 45;
            var immuneDecayFactor = isPostMenopauseImmune ? 0.7 : 1.0;

            // DECISION (2026-06, peer-review verified): NOT modeling a cyclical (within-cycle) estradiol→
            // immune-recovery coupling here, despite the symmetry with the menopause factor above.
            // Estrogen's immune effect is biphasic/dose-dependent (Calabrese 2001, biphasic dose-response
            // review), and the female autoimmune burden (~78.8% of autoimmune-disease patients are women
            // — Fairweather & Rose) shows "more estrogen = better immunity" is too simple and, for
            // autoimmunity, roughly backwards. The best within-cycle meta-analysis (Notbohm et al. 2023,
            // Acta Physiologica 238:e14013; 159 studies) found NO systematic follicular-vs-luteal
            // difference in CRP or adaptive immune markers — only some innate cell counts, which is not
            // the same as recovery speed. The post-menopause factor above stays unchanged: it rests on a
            // different, more robust evidence base (chronic estrogen-loss state, not within-cycle
            // fluctuation).

            // Single source of truth for action-driven drift (energy, hunger, thirst, pain, immune).
            var airC = ctx.Snapshot.AmbientTemperature;
            var waterDeficit = WaterMath.Deficit(s, BodyConfig);
            var drift = ComputeDrift(action, h, BodyConfig, nutProfile?.HydrationGain, immuneDecayFactor, airC, waterDeficit);
            var drunkPoints = 0.0;
            if (action is Eat or EatStored or Drink && ctx.Snapshot.Behavior.CurrentPlan is { } consuming)
            {
                // Only the part of the step the action really lasts counts as eating or drinking; the rest of the step is an ordinary one.
                var actionH = ActionHours(consuming, now, dt, h);
                var rest = ComputeDrift(null, h - actionH, BodyConfig, null, immuneDecayFactor, airC, waterDeficit);
                var part = ComputeDrift(action, actionH, BodyConfig, nutProfile?.HydrationGain, immuneDecayFactor, airC, waterDeficit);
                drift = new PhysiologyDrift(part.Energy + rest.Energy, part.Hunger + rest.Hunger, part.Thirst + rest.Thirst, part.Pain + rest.Pain, part.Immune + rest.Immune);
                if (action == Drink)
                    drunkPoints = Math.Max(0.0, -part.Thirst);
            }

            // What is drunk goes into the stomach and is passed on to the body at the gastric emptying rate; only that lowers the deficit.
            var lossPoints = Math.Max(0.0, drift.Thirst + drunkPoints);
            var gut = s.GutWaterL + drunkPoints * BodyConfig.LitresPerThirstPoint;
            var absorbed = WaterMath.Emptied(gut, h, BodyConfig);
            gut -= absorbed;
            var newDeficit = Math.Clamp(waterDeficit + lossPoints * BodyConfig.LitresPerThirstPoint - absorbed, 0.0, 0.2 * BodyConfig.BodyMassKg);

            // Stored heat follows what the sweat cannot carry away (thirst before this tick's drift, so a dry throat already weakens it).
            var production = HeatMath.HeatProduction(ActivityOf(action, BodyConfig), airC, BodyConfig);
            var heatLoad = HeatMath.AdvanceHeatLoad(s.HeatLoad, HeatMath.HeatLoadTarget(production, WaterMath.DeficitPoints(waterDeficit, BodyConfig), BodyConfig), h, BodyConfig);

            var feverDelta = s.ImmuneLoad > 30 ? (s.ImmuneLoad - 30) / 70.0 * 2.0 : 0.0;
            // Circadian body temperature: a sinusoidal wave ±CircadianTempAmplitude (Waterhouse 2005)
            var hoursOfDayT = (double)(now.Hour % WWorld.Spec.HoursPerDay);
            // Anchor the peak at SolarNoon+5h when we have an astronomical context (Waterhouse: body temperature ~5h after noon)
            var circTempPeakHour = ctx.Snapshot.Celestial is { } celT && !double.IsNaN(celT.SolarNoonHour)
                ? celT.SolarNoonHour + 5.0
                : WWorld.Spec.FromClock24(BodyConfig.CircadianTempPeakHour);
            // cos: maximum na circTempPeakHour, minimum na ±HalfDay
            var circadianTempComponent = BodyConfig.CircadianTempAmplitude
                * Math.Cos((hoursOfDayT - circTempPeakHour) * 2 * Math.PI / WWorld.Spec.HoursPerDay);
            var targetBodyTemp = feverDelta + circadianTempComponent;

            // Hunger rises with the body's energy need (resting rate against the reference body) and with the fat it has lost.
            var bodyHeightCm = ctx.HeightCm > 0.0 ? ctx.HeightCm : BodyConfig.ReferenceHeightCm;
            var bodyFemale = _biology == SexBiology.Female;
            var appetite = EnergyMath.AppetiteFactor(s.EnergyReserve, bodyHeightCm, s.Aging?.AgeYears ?? 30.0, bodyFemale, BodyConfig);
            var appetiteFeedback = EnergyMath.AppetiteFeedbackPoints(s.EnergyReserve, h, BodyConfig);

            // A full stomach holds hunger where it is (early satiety), whatever the body needs.
            var stomachFull = BodyConfig.StomachCapacityKcal > 0.0 && s.GutKcal >= BodyConfig.StomachCapacityKcal;

            s = s with
            {
                Energy = Clamp01p(s.Energy + drift.Energy),
                Hunger = stomachFull ? s.Hunger : Clamp01p(s.Hunger + Math.Max(0.0, drift.Hunger * appetite + appetiteFeedback)),
                Thirst = WaterMath.ViewThirst(newDeficit, gut, BodyConfig),
                WaterDeficitL = newDeficit,
                GutWaterL = gut,
                Pain = Clamp01p(s.Pain + drift.Pain),
                ImmuneLoad = Clamp01p(s.ImmuneLoad + drift.Immune),
                BodyTempDelta = Math.Clamp(Approach(s.BodyTempDelta, targetBodyTemp, 0.1 * h), -1.0, 3.5),
                HeatLoad = heatLoad
            };
            // A child under ChildDependencyYears lives on milk and then on what its caregiver gives it: no reserve, no hunger, no starvation death.
            var ageDays = now.Date.DayIndex - _birthDate.DayIndex;
            var ageWorldYears = ageDays / (double)WWorld.Spec.Calendar.DaysInYear(now.Date.Year);
            var protectedInfant = ageDays >= 0 && ageWorldYears < BodyConfig.ChildDependencyYears;
            if (protectedInfant)
            {
                s = s with { Hunger = 0.0 };
                s = InfantMath.SettleGrowthDeficit(s, ageWorldYears, BodyConfig);
                var requestYears = h / WWorld.Spec.HoursInYear(now.Date.Year);
                if (ageDays < BodyConfig.NursingDays)
                {
                    var milkKcal = InfantMath.MilkKcal(h, BodyConfig);
                    if (!s.OrphanedInfant)
                    {
                        outbox.Add(new MilkRequested(now, ctx.Id, milkKcal));
                    }

                    s = InfantMath.OpenGrowthRequest(s, milkKcal, requestYears);
                }
                else
                {
                    var care = InfantMath.ToddlerCare(ageDays, ageWorldYears, h, s, ctx.Biology, ctx.BodyMassKg > 0.0 ? ctx.BodyMassKg : BodyConfig.BodyMassKg, BodyConfig);
                    outbox.Add(new ToddlerCareRequested(now, ctx.Id, care.MilkKcal, care.FoodKcal, care.WaterL));
                    s = InfantMath.OpenGrowthRequest(s, care.MilkKcal + care.FoodKcal, requestYears);
                }
            }
            else
            {
                s = AdvanceEnergyReserve(s, ctx, action, h, hoursPerYear, now);
            }

            // The lactation flag lapses a day after the last milk, so a mother whose child has died or been weaned recovers her fertility.
            if (s.Postpartum is { IsBreastfeeding: true } ppLapse && s.LastNursedAt is { } lastNursed && (now - lastNursed).TotalDays > 1.0)
            {
                s = s with { Postpartum = ppLapse with { IsBreastfeeding = false } };
            }

            var starvationRisk = protectedInfant ? 0.0 : EnergyMath.StarvationRiskPerHour(s.EnergyReserve, bodyHeightCm, bodyFemale, BodyConfig);
            if (!stomachFull && !protectedInfant)
            {
                s = s with { Hunger = Math.Max(s.Hunger, EnergyMath.HungerFloor(s.EnergyReserve, bodyHeightCm, bodyFemale, BodyConfig)) };
            }

            // Nutrition drift — Calories/Protein decline and are replenished by eating;
            // Iron is restored by eating iron-rich food and decays passively; VitaminD declines slowly
            if (s.Nutrition is { } nut)
            {
                // Both Eat (world Food object) and EatStored (pantry/held food, Tier 1) count as a meal.
                var isEating = action is Eat or EatStored;
                var caloriesDelta = isEating ? (nutProfile?.CalorieGain ?? BodyConfig.CaloriesEatingGainPerHour) * h : -BodyConfig.NutritionDecayPerHour * h;
                var proteinDelta = isEating ? (nutProfile?.ProteinGain ?? BodyConfig.ProteinEatingGainPerHour) * h : -BodyConfig.NutritionDecayPerHour * h;
                // Iron is restored by eating iron-rich food (see NutritionalProfile.IronGain) and otherwise
                // decays slowly at a fixed passive rate. There is NO scientific basis for faster iron
                // restoration during sleep: hepcidin (the hormone that suppresses dietary iron absorption)
                // is LOWEST in the early morning and RISES 2-6x by afternoon, meaning absorption capacity is
                // highest in the morning, not overnight.
                // Source: Kemna EHJM et al., Clin Chem 2007;53(4):620-628 (primary study)
                // Source: Schaap CCM et al., Clin Chem 2013;59(3):527-535, DOI 10.1373/clinchem.2012.194977 (primary study)
                // Vitamin C co-ingested in the same meal boosts absorption of the non-heme iron
                // portion only (single-meal effect; see NutritionMath). Heme iron is unaffected.
                var ironDelta = isEating
                    ? NutritionMath.ComputeEffectiveIronGain(
                          nutProfile?.IronGain ?? BodyConfig.IronEatingGainPerHour,
                          nutProfile?.HemeIronFraction ?? 0.0,
                          nutProfile?.VitaminCMilligrams ?? 0.0) * h
                    : -BodyConfig.IronDecayPerHour * h;
                // Glycemic state: a spike when eating, a rebound dip 1–2 h after a meal
                var glucoseDelta = isEating ? BodyConfig.BloodGlucoseEatingGain * h : 0.0;
                var postMealHours = isEating ? 0.0 : nut.PostMealHours + h;
                var inDipWindow = postMealHours > BodyConfig.BloodGlucoseDipStartHours
                                 && postMealHours < BodyConfig.BloodGlucoseDipEndHours;
                var glucoseDecay = BodyConfig.BloodGlucoseBaseDecayPerHour + (inDipWindow ? BodyConfig.BloodGlucoseDipDecayBonus : 0);
                if (!isEating) glucoseDelta -= glucoseDecay * h;

                s = s with
                {
                    Nutrition = nut with
                    {
                        Calories = Clamp01p(nut.Calories + caloriesDelta),
                        VitaminD = ComputeVitaminD(nut.VitaminD, h, ctx.Snapshot.Celestial, ctx.Snapshot.InteractionSurface.Kind),
                        Iron = Clamp01p(nut.Iron + ironDelta),
                        Protein = Clamp01p(nut.Protein + proteinDelta),
                        BloodGlucoseLevel = Math.Clamp(nut.BloodGlucoseLevel + glucoseDelta, 0, 100),
                        PostMealHours = postMealHours
                    }
                };
            }

            // Injury — adds pain and heals gradually (once per 24 h)
            if (s.Injury is { } inj)
            {
                s = s with { Pain = Clamp01p(s.Pain + inj.Severity * 0.05 * h) };
                if (inj.Type == InjuryType.Infection)
                    s = s with { ImmuneLoad = Clamp01p(s.ImmuneLoad + BodyConfig.InjuryInfectionImmuneLoadPerDay / hoursPerDay * h) };

                _injuryAccHours += h;
                while (_injuryAccHours >= hoursPerDay)
                {
                    _injuryAccHours -= hoursPerDay;
                    var recoveryPerDay = action is Sleep or SelfCare
                        ? BodyConfig.InjuryRestRecoveryPerDay
                        : BodyConfig.InjuryActiveRecoveryPerDay;
                    inj = inj with { Severity = Math.Max(0, inj.Severity - recoveryPerDay), DaysSinceOnset = inj.DaysSinceOnset + 1 };
                    if (inj.Severity <= 0)
                    {
                        s = s with { Injury = null };
                        outbox.Add(new InjuryHealed(now, ctx.Id));
                        _injuryAccHours = 0;
                        break;
                    }
                    s = s with { Injury = inj };
                }
            }

            // Postpartum — minimal pain and maximum energy depending on the phase
            if (s.Postpartum is not null)
            {
                var (painFloor, energyCap) = s.Postpartum.Phase switch
                {
                    PostpartumPhase.Immediate => (70.0, 30.0),
                    PostpartumPhase.FirstWeek => (40.0, 45.0),
                    PostpartumPhase.SixWeeks => (15.0, 65.0),
                    _ => (0.0, 100.0)
                };
                if (s.Postpartum.Phase != PostpartumPhase.FullRecovery)
                    s = s with { Pain = Math.Max(s.Pain, painFloor), Energy = Math.Min(s.Energy, energyCap) };

                _postpartumAccHours += h;
                while (_postpartumAccHours >= hoursPerDay && s.Postpartum is not null)
                {
                    _postpartumAccHours -= hoursPerDay;
                    s = AdvancePostpartum(s, now, ctx, outbox);
                }
            }

            if (s.Pregnancy is { } pregnancy)
            {
                s = AdvancePregnancy(s, now, ctx, outbox, pregnancy);
            }
            else if (s.Cycle is not null && s.Cycle.Phase != CyclePhase.Paused)
            {
                _accHours += h;
                while (_accHours >= hoursPerDay)
                {
                    _accHours -= hoursPerDay;
                    s = AdvanceCycleDay(s, now, ctx, outbox);
                }
            }

            // Allostatic load — accumulates under chronic neglect of needs
            {
                var alloAccum = 0.0;
                if (s.Hunger > BodyConfig.AllostaticLoadThresholdHunger) alloAccum += BodyConfig.AllostaticLoadAccumRatePerHour * h;
                if (s.Thirst > BodyConfig.AllostaticLoadThresholdThirst) alloAccum += BodyConfig.AllostaticLoadAccumRatePerHour * h;
                if (s.SleepDebtHours >= BodyConfig.AllostaticLoadThresholdSleepDebt) alloAccum += BodyConfig.AllostaticLoadAccumRatePerHour * h;
                if (s.Pain > BodyConfig.AllostaticLoadThresholdPain) alloAccum += BodyConfig.AllostaticLoadAccumRatePerHour * h;
                if (s.ImmuneLoad > BodyConfig.AllostaticLoadThresholdImmune) alloAccum += BodyConfig.AllostaticLoadAccumRatePerHour * h;

                var alloDecay = action switch
                {
                    Sleep or SelfCare => BodyConfig.AllostaticLoadDecayRatePerHour * h,
                    Idle => BodyConfig.AllostaticLoadDecayRatePerHour * BodyConfig.AllostaticLoadIdleDecayFactor * h,
                    _ => 0
                };

                s = s with { AllostaticLoad = Math.Clamp(s.AllostaticLoad + alloAccum - alloDecay, 0, 100) };
            }

            // Sleep inertia — linear decay after waking
            if (s.SleepInertiaHours > 0)
                s = s with { SleepInertiaHours = Math.Max(0, s.SleepInertiaHours - h) };

            // Borbély two-process sleep regulation (Process S) + Van Dongen cognitive deficit.
            // Process S saturates; the cognitive deficit does not — preserving the dissociation.
            {
                var asleep = action == Sleep;
                // A body adapted to the planet's day runs the sleep model on a stretched or compressed hour (1 on Earth).
                var bodyScale = WWorld.Spec.BodyClockScale;
                // Seed on first tick from existing sleep debt so restored saves behave sensibly.
                var processS = s.ProcessS ?? SleepRegulationCalculator.ProcessSFromDebtHours(s.SleepDebtHours, BodyConfig, hoursPerDay, bodyScale);
                var deficit = s.CognitiveDeficit ?? 0.0;

                processS = asleep
                    ? SleepRegulationCalculator.DecayProcessS(processS, h, BodyConfig, bodyScale)
                    : SleepRegulationCalculator.BuildupProcessS(processS, h, BodyConfig, bodyScale);
                deficit = SleepRegulationCalculator.UpdateCognitiveDeficit(deficit, processS, h / bodyScale, asleep, BodyConfig);

                var clampedS = Math.Clamp(processS, 0.0, 1.0);
                var fractionalHour = (now.Hour % hoursPerDay) + now.Minute / (double)WWorld.Spec.MinutesPerHour;
                s = s with
                {
                    ProcessS = clampedS,
                    SleepPropensity = SleepRegulationCalculator.ComputeSleepPropensity(
                        clampedS, fractionalHour, hoursPerDay, s.CircadianPhaseShiftHours, BodyConfig),
                    WakeMargin = SleepRegulationCalculator.ComputeWakeMargin(
                        clampedS, fractionalHour, hoursPerDay, s.CircadianPhaseShiftHours, BodyConfig),
                    CognitiveDeficit = Math.Max(0.0, deficit),
                    // Process S is the single source of truth; SleepDebtHours is its derived view for the other engines.
                    SleepDebtHours = SleepRegulationCalculator.DebtHoursFromProcessS(processS, BodyConfig, hoursPerDay, bodyScale)
                };
            }

            // SAM system — very fast decay (Sympatho-Adrenomedullary, adrenaline/noradrenaline)
            if (s.AcuteArousalLevel > 0)
                s = s with { AcuteArousalLevel = Math.Max(0, s.AcuteArousalLevel - BodyConfig.AcuteArousalDecayPerHour * h) };

            // Physical fatigue — accumulation during Work, decay during rest/sleep
            // Sarcopenia: less muscle mass = Work fatigue accumulates faster
            {
                var muscleFactor = s.Aging?.MuscleMassFraction ?? 1.0;
                var gravityFactor = ctx.Snapshot.Celestial?.SurfaceGravityVsEarth ?? 1.0;
                var fatigueDelta = action switch
                {
                    Work => (BodyConfig.PhysicalFatigueAccumPerWorkHour / Math.Max(0.1, muscleFactor)) * gravityFactor * h,
                    Sleep => -BodyConfig.PhysicalFatigueDecayPerSleepHour * h,
                    Idle => -BodyConfig.PhysicalFatigueDecayPerIdleHour * h,
                    SelfCare => -(BodyConfig.PhysicalFatigueDecayPerIdleHour + BodyConfig.PhysicalFatigueSelfCareDecayBonus) * h,
                    _ => -BodyConfig.PhysicalFatigueDecayPerIdleHour * 0.5 * h
                };
                s = s with { PhysicalFatigueLevel = Math.Clamp(s.PhysicalFatigueLevel + fatigueDelta, 0, 100) };
            }

            // Chronic pain — a cumulative counter (Dantzer 2008)
            if (s.Pain > BodyConfig.ChronicPainAccumThreshold)
                s = s with { ChronicPainDays = s.ChronicPainDays + h / hoursPerDay };
            else
                s = s with { ChronicPainDays = Math.Max(0, s.ChronicPainDays - h / (hoursPerDay * BodyConfig.ChronicPainDecayFactor * 2)) };

            // Cortisol — diurnal curve (HPA axis) + chronic stress + immune elevation
            {
                var hoursOfDay = (double)(now.Hour % WWorld.Spec.HoursPerDay);
                // Anchor CAR (the Cortisol Awakening Response) at SunriseHour+2h (the light signal sets the peak)
                var cortisolPeakHour = ctx.Snapshot.Celestial is { } celC && !double.IsNaN(celC.SunriseHour)
                    ? celC.SunriseHour + 2.0
                    : WWorld.Spec.FromClock24(BodyConfig.CortisolDiurnalPeakHour);
                var diurnal = BodyConfig.CortisolDiurnalAmplitude
                              * Math.Exp(-Math.Pow(WWorld.Spec.ToClock24(hoursOfDay - cortisolPeakHour), 2) / 8.0);
                // Hypocortisolism paradox (Fries 2005): under extreme AlloLoad the HPA axis downregulates
                var alloComponent = s.AllostaticLoad < BodyConfig.HypocortisolismAlloThreshold
                    ? s.AllostaticLoad * BodyConfig.CortisolAlloWeight
                    : Math.Max(0, BodyConfig.HypocortisolismAlloThreshold * BodyConfig.CortisolAlloWeight
                               - (s.AllostaticLoad - BodyConfig.HypocortisolismAlloThreshold) * BodyConfig.HypocortisolismDeclineRate);
                var immuneComponent = Math.Max(0, s.ImmuneLoad - 40) * BodyConfig.CortisolImmuneWeight;
                var targetCortisol = Math.Clamp(50 + diurnal + alloComponent + immuneComponent, 0, 100);
                // Faster up (CAR), slower down — biologically faithful
                var cortRate = targetCortisol > s.CortisolLevel ? 20.0 * h : 8.0 * h;
                s = s with { CortisolLevel = Math.Clamp(Approach(s.CortisolLevel, targetCortisol, cortRate), 0, 100) };
            }

            // Circadian phase shift — the social jet-lag model. The displacement is measured as a fraction of the day (24-hour-clock
            // hours) and changes per hour of body time, so it behaves the same on any day length; the shift itself is stored in world hours.
            {
                var spec = WWorld.Spec;
                var hoursOfDay = (double)(now.Hour % spec.HoursPerDay);
                var bodyHours = h / spec.BodyClockScale;
                var naturalSleep = (spec.FromClock24(BodyConfig.NaturalSleepStartHour - BodyConfig.ChronotypeOffsetHours) + hoursPerDay) % hoursPerDay;
                if (action == Sleep)
                {
                    // Signed: sleeping later than the natural time delays the clock (+), earlier advances it (-); positive = later peaks.
                    var mismatch = hoursOfDay - naturalSleep;
                    if (mismatch > hoursPerDay / 2) mismatch -= hoursPerDay;
                    else if (mismatch < -hoursPerDay / 2) mismatch += hoursPerDay;
                    var mismatchClock = spec.ToClock24(Math.Abs(mismatch));
                    if (mismatchClock > 2.0)
                        s = s with
                        {
                            CircadianPhaseShiftHours = Math.Clamp(
                                s.CircadianPhaseShiftHours + Math.Sign(mismatch) * spec.FromClock24((mismatchClock - 2.0) * 0.05 * bodyHours),
                                -spec.FromClock24(6.0), spec.FromClock24(6.0))
                        };
                }
                // Slow recovery toward the chronotype (the body resynchronizes ~1 h/day)
                s = s with
                {
                    CircadianPhaseShiftHours = Approach(
                        s.CircadianPhaseShiftHours, -spec.FromClock24(BodyConfig.ChronotypeOffsetHours),
                        spec.FromClock24(BodyConfig.CircadianPhaseRecoveryPerHour * bodyHours))
                };
            }

            // Recovery debt — a physical recovery deficit beyond sleep debt
            {
                if (s.AllostaticLoad > BodyConfig.RecoveryDebtAccumAlloThreshold)
                    s = s with
                    {
                        RecoveryDebtHours = Math.Min(72,
                        s.RecoveryDebtHours + BodyConfig.RecoveryDebtAccumRatePerHour * h)
                    };
                var debtDecay = action switch
                {
                    Sleep => BodyConfig.RecoveryDebtDecayPerSleepHour * h,
                    SelfCare => BodyConfig.RecoveryDebtDecayPerSelfCareHour * h,
                    _ => 0.0
                };
                s = s with { RecoveryDebtHours = Math.Max(0, s.RecoveryDebtHours - debtDecay) };
            }

            // Age effects
            {
                var ageYears = ComputeAgeYears(now.Date);

                // Menopause: women ≥ MenopauseAge → cycle permanently Paused
                if (s.Cycle is { Phase: not CyclePhase.Paused } && ageYears >= BodyConfig.MenopauseAge)
                    s = s with { Cycle = s.Cycle with { Phase = CyclePhase.Paused, OvulationWindow = false, LibidoMod = 1.0 } };

                // Menarche: a girl who had no cycle at construction starts cycling when she reaches the onset age.
                if (s.Cycle is null && BodyConfig.EnableMenstrualCycle && _biology == SexBiology.Female && s.Pregnancy is null && s.Postpartum is null
                    && ComputeAgeYearsFractional(now.Date) >= _menarcheAge && ageYears < BodyConfig.MenopauseAge)
                    s = s with { Cycle = SeedCycle(_cycleCfg, ctx.Random, now.Date, startAtMenses: true) };

                // Testosterone aging is applied as a lowered set point in the diurnal block below (a level offset here was erased).

                // Inflammaging: nad 60 → baseline ImmuneLoad pomalu roste
                if (ageYears > BodyConfig.AgingImmuneBaselineStart)
                {
                    var ageImmuneBonus = (ageYears - BodyConfig.AgingImmuneBaselineStart) * BodyConfig.AgingImmuneBaselinePerYear;
                    s = s with { ImmuneLoad = Math.Min(100, s.ImmuneLoad + ageImmuneBonus * h / hoursPerYear) };
                }
            }

            // Physical aging — hair, wrinkles, muscle mass, bone density
            if (s.Aging is { } aging)
            {
                var ageYears = ComputeAgeYearsFractional(now.Date);
                var ageYearsInt = ComputeAgeYears(now.Date);

                // Hair growth (~1.25 cm/month in reality, ~0.00175 cm/h in the game world)
                var newHairLen = Math.Min(120.0, aging.HairLengthCm + BodyConfig.HairGrowthCmPerHour * h);

                // Greying: age + cortisol accelerator
                var greying = 0.0;
                if (ageYears > BodyConfig.HairGreyingAgeStart)
                {
                    greying += (ageYears - BodyConfig.HairGreyingAgeStart) * BodyConfig.HairGreyingRatePerYear * h / hoursPerYear;
                    greying += s.CortisolLevel * BodyConfig.HairGreyingCortisolBoost * h / hoursPerYear;
                }

                // Hair density: androgenic alopecia (men) + stress
                var densityChange = 0.0;
                if (s.Testosterone is { } _ && ageYears > BodyConfig.HairLossAgeStartMale)
                    densityChange -= (ageYears - BodyConfig.HairLossAgeStartMale) * BodyConfig.HairLossRatePerYearMale * h / hoursPerYear;
                if (s.AllostaticLoad > BodyConfig.HairLossStressThreshold)
                    densityChange -= BodyConfig.HairLossStressRate * h;
                else
                    densityChange += BodyConfig.HairDensityRecoveryPerHour * h;

                // Wrinkles: age + cortisol
                var wrinkles = 0.0;
                if (ageYears > BodyConfig.WrinklingAgeStart)
                {
                    wrinkles += (ageYears - BodyConfig.WrinklingAgeStart) * BodyConfig.WrinklingRatePerYear * h / hoursPerYear;
                    wrinkles += s.CortisolLevel * BodyConfig.WrinklingCortisolBoost * h / hoursPerYear;
                }

                // Sarcopenia: decline in muscle mass after age 30
                var muscleChange = ageYears > BodyConfig.SarcopeniaAgeStart
                    ? -BodyConfig.SarcopeniaRatePerYear * h / hoursPerYear
                    : 0.0;

                // Bone density: aging + post-menopause
                var isPostMenoForBone = s.Cycle?.Phase == CyclePhase.Paused
                    && s.Pregnancy is null && ageYears >= BodyConfig.MenopauseAge;
                var boneDeclineRate = ageYears > BodyConfig.BoneDensityDeclineAgeStart
                    ? BodyConfig.BoneDensityDeclinePerYear * (isPostMenoForBone ? BodyConfig.BoneDensityMenopauseMultiplier : 1.0)
                    : 0.0;
                var newBoneDensity = Math.Max(0.2, aging.BoneDensity - boneDeclineRate * h / hoursPerYear);

                s = s with
                {
                    Aging = aging with
                    {
                        AgeYears = ageYearsInt,
                        HairLengthCm = newHairLen,
                        GreyFraction = Math.Clamp(aging.GreyFraction + greying, 0, 1),
                        HairDensity = Math.Clamp(aging.HairDensity + densityChange, 0.1, 1),
                        WrinkleScore = Math.Clamp(aging.WrinkleScore + wrinkles, 0, 100),
                        MuscleMassFraction = Math.Clamp(aging.MuscleMassFraction + muscleChange,
                                                        BodyConfig.SarcopeniaMuscleMin, 1.0),
                        BoneDensity = newBoneDensity
                    }
                };

                // The muscle lost to age leaves the fat-free store too (its muscle share of it).
                if (s.EnergyReserve is { } reserveAfterAging && s.Aging!.MuscleMassFraction != aging.MuscleMassFraction)
                {
                    var lean = EnergyMath.LeanAfterMuscleChange(reserveAfterAging.LeanKg, aging.MuscleMassFraction, s.Aging.MuscleMassFraction, _biology == SexBiology.Female, BodyConfig);
                    s = s with { EnergyReserve = reserveAfterAging with { LeanKg = lean } };
                }
            }

            // Altitude — hypoxie a AMS
            {
                var alt = ctx.Snapshot.AltitudeMeters;
                if (alt > BodyConfig.AltitudeHypoxiaThreshold)
                {
                    var kmAbove = (alt - BodyConfig.AltitudeHypoxiaThreshold) / 1000.0;
                    s = s with { Energy = Clamp01p(s.Energy - BodyConfig.AltitudeEnergyDecayBonusPerKm * kmAbove * h) };
                    if (alt > BodyConfig.AltitudeAMSThreshold)
                        s = s with { Pain = Clamp01p(s.Pain + BodyConfig.AltitudeAMSPainPerHour * h) };
                }
            }

            // Chronic social isolation → cortisol (Cacioppo 2015)
            {
                var needSocial = ctx.Snapshot.Psychology?.Motivations?.NeedSocial ?? 50;
                if (needSocial > BodyConfig.SocialIsolationCortisolThreshold)
                {
                    var isolSeverity = Math.Min((needSocial - BodyConfig.SocialIsolationCortisolThreshold) / 20.0, 1.0);
                    s = s with { CortisolLevel = Math.Clamp(s.CortisolLevel + isolSeverity * BodyConfig.SocialIsolationCortisolRatePerHour * h, 0, 100) };
                }
            }

            // Testosterone — diurnal rhythm + HPA-HPG cross-talk + sleep debt (men only)
            if (s.Testosterone is { } testo)
            {
                var hoursOfDay = (double)(now.Hour % WWorld.Spec.HoursPerDay);
                var diurnal = 20.0 * Math.Exp(-Math.Pow(WWorld.Spec.ToClock24(hoursOfDay - WWorld.Spec.FromClock24(BodyConfig.TestosteronePeakHour)), 2) / 10.0);
                var alloSuppression = Math.Max(0, s.AllostaticLoad - 50) / 10.0 * BodyConfig.TestosteroneAlloSuppression;
                var sleepPenalty = Math.Max(0, s.SleepDebtHours - 2) * BodyConfig.TestosteroneSleepDebtPenaltyPerHour;
                var agePenalty = Math.Max(0, ComputeAgeYears(now.Date) - BodyConfig.AgingTestosteronePenaltyStart) * BodyConfig.AgingTestosteronePenaltyPerYear;
                var targetLevel = Math.Clamp((50 + diurnal - alloSuppression - sleepPenalty - agePenalty) * PubertyFactor(ComputeAgeYearsFractional(now.Date)), 0, 100);
                s = s with
                {
                    Testosterone = testo with
                    { Level = Math.Clamp(Approach(testo.Level, targetLevel, 10.0 * h), 0, 100) }
                };
            }

            #region Natural mortality check

            {
                var infantRisk = ChildMortalityMath.HourlyRisk(ageWorldYears, WWorld.Spec.Calendar.DaysInYear(now.Date.Year), s.OrphanedInfant, BodyConfig);
                if (infantRisk > 0.0 && ctx.Random.Chance(1.0 - Math.Pow(1.0 - infantRisk, h)))
                {
                    var infantCause = s.OrphanedInfant ? DeathCause.Starvation : DeathCause.SystemicFailure;
                    using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
                    {
                        _log.NaturalDeathOccurred(ctx.Id.Value.ToString(), infantCause.ToString(), now.Date.Year - _birthDate.Year, infantRisk, 0.0, 0.0, ageDays, s.OrphanedInfant);
                    }

                    State = s with { Status = StatusType.Dead };
                    outbox.Add(new CharacterDied(now, ctx.Id, infantCause));
                    return;
                }
            }

            {
                var ageYears = now.Date.Year - _birthDate.Year;
                if (ageYears >= BodyConfig.NaturalMortalityGompertzStart || HasCriticalState(s, starvationRisk))
                {
                    var risk = NaturalMortalityCalculator.ComputeHourlyRisk(s, ageYears, BodyConfig, starvationRisk);

                    // Widowhood effect: a recently-bereaved surviving partner carries an elevated
                    // mortality hazard (acute cardiovascular stress), strongest in the first ~6 months
                    // and worse for men. Moon 2011; Shor 2012; Parkes 1969.
                    risk *= WidowhoodHazardMultiplier(ctx, now);

                    // P(death in dt hours) = 1 − (1 − risk_per_hour)^dt
                    var tickRisk = 1.0 - Math.Pow(1.0 - risk, h);
                    if (ctx.Random.Chance(tickRisk))
                    {
                        var cause = NaturalMortalityCalculator.ResolveCause(s, ageYears, BodyConfig, starvationRisk);
                        using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
                        {
                            _log.NaturalDeathOccurred(ctx.Id.Value.ToString(), cause.ToString(), ageYears, risk,
                                s.EnergyReserve is { } deathReserve ? EnergyMath.Bmi(deathReserve, bodyHeightCm) : 0.0, starvationRisk, ageDays, s.OrphanedInfant);
                        }
                        State = s with { Status = StatusType.Dead };
                        outbox.Add(new CharacterDied(now, ctx.Id, cause));

                        return;
                    }
                }
            }

            #endregion Natural mortality check

            State = s with
            {
                DayAccumulatorHours = _accHours,
                InjuryAccumulatorHours = _injuryAccHours,
                PostpartumAccumulatorHours = _postpartumAccHours,
            };
        }

        /// <summary>
        /// Moves the fat and fat-free stores by this tick's energy balance (what the gut absorbs against what the action spends), setting them from the body on the first tick.
        /// </summary>
        private PhysiologyState AdvanceEnergyReserve(PhysiologyState s, IHumanContext ctx, string? action, double h, double hoursPerYear, WDateTime now)
        {
            var cfg = BodyConfig;
            var reserve = s.EnergyReserve ?? EnergyMath.Initial(
                ctx.BodyMassKg > 0.0 ? ctx.BodyMassKg : cfg.BodyMassKg,
                ctx.BodyFatFraction > 0.0 ? ctx.BodyFatFraction : cfg.ReferenceBodyFatFraction,
                cfg);

            var heightCm = ctx.HeightCm > 0.0 ? ctx.HeightCm : cfg.ReferenceHeightCm;
            var ageYears = s.Aging?.AgeYears ?? 30.0;
            var resting = EnergyMath.RestingKcal(reserve, h, heightCm, ageYears, _biology == SexBiology.Female, cfg);
            var spent = resting * EnergyMath.EffectiveMet(reserve, action, cfg) + InfantMath.PregnancyKcal(s.Pregnancy, now.Date, h, cfg);
            var absorbed = Math.Min(Math.Max(0.0, s.GutKcal), Math.Max(0.0, cfg.EnergyAbsorptionKcalPerHour) * h);
            var net = absorbed - spent;
            var owed = s.Pregnancy is { } pregnant
                ? Math.Min(pregnant.FatDepositOwedKcal + InfantMath.FatDepositKcal(pregnant, now.Date, h, cfg), FatDepositCatchUpCap(pregnant, now.Date, cfg))
                : 0.0;
            var fatOnly = Math.Min(Math.Max(0.0, net), owed);
            var advanced = EnergyMath.Apply(reserve, net - fatOnly, cfg);
            if (fatOnly > 0.0)
            {
                advanced = advanced with { FatKg = advanced.FatKg + fatOnly / cfg.FatEnergyKcalPerKg };
            }

            var aging = s.Aging is { } a
                ? a with { MuscleMassFraction = Math.Clamp(EnergyMath.MuscleAfterLeanChange(a.MuscleMassFraction, reserve.LeanKg, advanced.LeanKg), cfg.SarcopeniaMuscleMin, 1.0) }
                : null;
            return s with
            {
                EnergyReserve = EnergyMath.AdvanceSetPoint(advanced, h, hoursPerYear, cfg),
                Pregnancy = s.Pregnancy is { } carrying ? carrying with { FatDepositOwedKcal = owed - fatOnly } : null,
                Aging = aging,
                GutKcal = s.GutKcal - absorbed,
                AbsorbedKcalTotal = s.AbsorbedKcalTotal + absorbed,
                SpentKcalTotal = s.SpentKcalTotal + spent,
                RestingKcalTotal = s.RestingKcalTotal + resting
            };
        }

        private static double FatDepositCatchUpCap(PregnancyState pregnancy, WDateOnly today, PhysiologyConfig cfg)
            => InfantMath.FatDepositKcal(pregnancy, today, 24.0, cfg) * InfantMath.FatDepositCatchUpDays;

        /// <summary>
        /// Resolves the nutritional profile of the object currently being consumed,
        /// or <c>null</c> when no provider is wired or the current action is not
        /// food/drink-related.
        /// </summary>
        private NutritionalProfile? ResolveNutritionalProfile(IHumanContext ctx)
        {
            if (_objectProvider is null)
                return null;

            var interaction = ctx.Snapshot.Behavior.CurrentPlan?.ObjectInteraction;
            if (interaction is null)
                return null;

            return _objectProvider.FindObject(interaction.ObjectId)?.NutritionalProfile;
        }

        /// <summary>
        /// The widowhood mortality-hazard multiplier (≥1) for this character, derived from any active
        /// partner-loss in the bereavement snapshot: <see cref="Bereavement.BereavementConfig.WidowhoodHazardFirst"/>
        /// during the acute window, tapering to <see cref="Bereavement.BereavementConfig.WidowhoodHazardTail"/>,
        /// then 1.0. Male survivors are scaled by <see cref="Bereavement.BereavementConfig.WidowhoodMaleFactor"/>.
        /// Returns 1.0 when the character has no partner loss (no effect, preserves legacy behaviour).
        /// </summary>
        private double WidowhoodHazardMultiplier(IHumanContext ctx, WDateTime now)
            => Bereavement.BereavementMath.WidowhoodHazardMultiplier(
                ctx.Snapshot.Bereavement, _biology, now, _bereavementCfg);

        private bool HasCriticalState(PhysiologyState s, double starvationRisk) =>
            starvationRisk > 0.0
            || WaterMath.IsLethal(s, BodyConfig)
            || (s.Energy <= BodyConfig.NaturalMortalityExhaustionEnergyMax && s.SleepDebtHours >= BodyConfig.NaturalMortalityExhaustionSleepDebtMin)
            || s.AllostaticLoad >= BodyConfig.NaturalMortalityAlloThreshold
            || s.ImmuneLoad >= BodyConfig.NaturalMortalityImmuneThreshold
            || s.BodyTempDelta + (s.HeatLoad) > BodyConfig.HeatstrokeOnsetC;

        /// <summary>
        /// Reacts to discrete domain events by applying instantaneous state mutations.
        /// Handled events:
        /// <list type="bullet">
        ///   <item><description>
        ///     <see cref="Sleep.SleepEnded"/> — applies sleep-quality-weighted recovery to
        ///     <c>SleepDebtHours</c>, <c>ImmuneLoad</c>, <c>Pain</c>, and <c>Energy</c>.
        ///   </description></item>
        ///   <item><description>
        ///     <see cref="SexualEncounterOutcome"/> with <c>ReproductivePotential = true</c> —
        ///     rolls for conception via <see cref="ConceptionChance"/> and, on success, emits
        ///     <see cref="PregnancyStarted"/> and transitions the cycle to <c>Paused</c>.
        ///   </description></item>
        /// </list>
        /// </summary>
        /// <param name="event">The domain event to react to.</param>
        /// <param name="ctx">Character context, used to check biology and roll random chance.</param>
        /// <param name="outbox">Collector for follow-on events (PregnancyStarted).</param>
        public void Handle(IDomainEvent @event, IHumanContext ctx, IEventCollector outbox)
        {
            UseBody(ctx);
            var s = State;

            switch (@event)
            {
                // --- End of the sleep session ---
                // Continuous drift (energy, hunger, thirst) happens in Tick() via CurrentPlan.Name == "Sleep".
                // Here we apply a one-time aggregate effect based on the quality and duration of sleep.
                case Sleep.SleepEnded se:
                    {
                        var h = Math.Max(0, se.TotalHoursSlept);
                        var rawQuality = se.Quality / 100.0;

                        // Age factor on sleep quality: less deep sleep after 50 → worse effective quality
                        var sleepAgeYears = se.OccurredAt.Date.Year - _birthDate.Year;
                        var ageQualityFactor = sleepAgeYears > BodyConfig.AgeSleepQualityThreshold
                            ? Math.Max(0.5, 1.0 - (sleepAgeYears - BodyConfig.AgeSleepQualityThreshold) * BodyConfig.AgeSleepQualityPenaltyPerYear)
                            : 1.0;
                        var qualityFactor = rawQuality * ageQualityFactor;

                        var remainingDept = s.SleepDebtHours;
                        var maxRecovery = remainingDept * 0.55; // Max 55 % za jednu noc
                        var actualRecovery = Math.Min(maxRecovery, h * 0.9 * qualityFactor);

                        // Recovery debt slows energy recovery (min. 30% efficiency)
                        var recoveryFactor = Math.Max(0.3, 1.0 - s.RecoveryDebtHours / 48.0);
                        // Age factor: energy recovers more slowly after age 40
                        var ageFactor = sleepAgeYears > BodyConfig.AgingEnergyRecoveryPenaltyStart
                            ? Math.Max(0.3, 1.0 - (sleepAgeYears - BodyConfig.AgingEnergyRecoveryPenaltyStart) * BodyConfig.AgingEnergyRecoveryPenaltyPerYear)
                            : 1.0;
                        // Sleep inertia: worse quality = longer inertia (quality=100 → 0.75h; quality=0 → 1.5h)
                        var inertiaHours = BodyConfig.SleepInertiaMaxHours * (1.0 - se.Quality / 100.0 * 0.5);

                        s = s with
                        {
                            // Sleep debt: the maximum repayment depends on quality
                            SleepDebtHours = Math.Max(0, remainingDept - actualRecovery),

                            // Immune system: deep-sleep regeneration
                            ImmuneLoad = Clamp01p(s.ImmuneLoad - 3.0 * qualityFactor),

                            Pain = rawQuality >= 0.40
                                ? Clamp01p(s.Pain - 5.0 * qualityFactor)
                                : s.Pain,

                            // Energy is restored by sleep; recovery is reduced under recovery debt and age
                            Energy = Clamp01p(s.Energy + h * BodyConfig.EnergyRecoveryPerSleepHour * qualityFactor * recoveryFactor * ageFactor),

                            // Sleep inertia — cognitive sluggishness after waking
                            SleepInertiaHours = inertiaHours
                        };

                        using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
                        {
                            _log.PhysiologySleepEnded(ctx.Id.Value.ToString(), h, se.Quality, s.SleepDebtHours);
                        }

                        break;
                    }

                case SexualEncounterOutcome se when se.Accepted && se.ReproductivePotential:
                    s = TryStartPregnancy(s, se, ctx, outbox);
                    break;

                case InjuryReceived ir:
                    {
                        // Bone fragility: low bone density → higher effective injury severity
                        var boneFactor = s.Aging is { BoneDensity: < 1.0 } bone
                            ? 1.0 + (1.0 - bone.BoneDensity) * BodyConfig.BoneFragilityInjuryMultiplier
                            : 1.0;
                        var effectiveSeverity = Math.Clamp(ir.Severity * boneFactor, 0, 100);
                        s = s with
                        {
                            Injury = new InjuryState(effectiveSeverity, 0, ir.Type),
                            AcuteArousalLevel = Math.Min(100, s.AcuteArousalLevel + BodyConfig.InjuryAcuteArousalSpike)
                        };
                        break;
                    }

                // Social pain = physical pain (Eisenberger et al., 2003) — rejection activates the HPA axis
                case InteractionOutcome io when io.From == ctx.Id && !io.Accepted:
                    {
                        var n = ctx.Personality.BigFive.Neuroticism;
                        var spike = BodyConfig.SocialPainCortisolSpike * (1.0 + n * 0.5);
                        s = s with { CortisolLevel = Math.Clamp(s.CortisolLevel + spike, 0, 100) };
                        break;
                    }

                // Social support as a cortisol buffer (Eisenberger 2007):
                // an accepted interaction from a close person dampens HPA activity
                case InteractionOutcome io when io.To == ctx.Id && io.Accepted:
                    {
                        ctx.Snapshot.Relationships.Edges.TryGetValue(io.From, out var edge);
                        var closeness = edge?.Closeness ?? 0;
                        if (closeness >= BodyConfig.SocialSupportClosenessThreshold)
                        {
                            var bufferStrength = (closeness - BodyConfig.SocialSupportClosenessThreshold) / 50.0;
                            s = s with { CortisolLevel = Math.Max(0, s.CortisolLevel - BodyConfig.SocialSupportCortisolBuffer * bufferStrength) };
                        }
                        break;
                    }

                case ContraceptionChanged cc:
                    s = s with { CurrentContraception = cc.Level };
                    break;

                case HairCut hc:
                    if (s.Aging is { } hairAging)
                        s = s with { Aging = hairAging with { HairLengthCm = Math.Clamp(hc.NewLengthCm, 0, 120) } };
                    break;

                case HairDyed:
                    if (s.Aging is { } dyedAging)
                        s = s with { Aging = dyedAging with { GreyFraction = 0.0 } };
                    break;

                case BreastfeedingChanged bc:
                    if (s.Postpartum is { } ppBf)
                        s = s with { Postpartum = ppBf with { IsBreastfeeding = bc.IsBreastfeeding } };
                    break;

                // Combat death routed in from CharacterBase.DecreaseHealth() via the inbox.
                // Mirror it into the persisted state so the snapshot reflects death from any
                // cause — not just the natural-mortality path in Tick().
                case CharacterDied:
                    s = s with { Status = StatusType.Dead };
                    break;

                // Object affordance applied via UseInPlace (DefaultObjectInteractionEngine →
                // AffordanceApplicationService). Hunger/Thirst reduction is proportional to
                // the object's satisfaction value — roast beef (0.80) beats an apple (0.25).
                case Objects.ObjectAffordanceApplied oaa when oaa.Actor == ctx.Id:
                    s = ApplyObjectAffordance(s, oaa);
                    break;

                // Milk counts as eaten and absorbed at once (a child under ChildDependencyYears has no gut buffer or energy reserve) and its water goes into the stomach like a drink.
                case MilkFed mf when mf.Child == ctx.Id:
                {
                    var milkGut = s.GutWaterL + mf.Kcal * BodyConfig.MilkMlPerKcal / 1000.0;
                    s = s with
                    {
                        GrowthFedKcal = s.GrowthFedKcal + mf.Kcal,
                        EatenKcalTotal = s.EatenKcalTotal + mf.Kcal,
                        AbsorbedKcalTotal = s.AbsorbedKcalTotal + mf.Kcal,
                        WaterDeficitL = WaterMath.Deficit(s, BodyConfig),
                        GutWaterL = milkGut,
                        Thirst = WaterMath.ViewThirst(WaterMath.Deficit(s, BodyConfig), milkGut, BodyConfig)
                    };
                }

                    break;

                // Food and water a caregiver gave a toddler: the energy counts as eaten and absorbed at once, the water goes into the stomach.
                case CareFed cf when cf.Child == ctx.Id:
                {
                    var careGut = s.GutWaterL + cf.WaterL;
                    s = s with
                    {
                        GrowthFedKcal = s.GrowthFedKcal + cf.Kcal,
                        EatenKcalTotal = s.EatenKcalTotal + cf.Kcal,
                        AbsorbedKcalTotal = s.AbsorbedKcalTotal + cf.Kcal,
                        WaterDeficitL = WaterMath.Deficit(s, BodyConfig),
                        GutWaterL = careGut,
                        Thirst = WaterMath.ViewThirst(WaterMath.Deficit(s, BodyConfig), careGut, BodyConfig)
                    };
                }

                    break;

                // The milk a nursing mother gave is taken from her reserve and keeps the lactation flag up.
                case LactationCost lc when lc.Mother == ctx.Id:
                {
                    var milkReserve = s.EnergyReserve ?? EnergyMath.Initial(
                        ctx.BodyMassKg > 0.0 ? ctx.BodyMassKg : BodyConfig.BodyMassKg,
                        ctx.BodyFatFraction > 0.0 ? ctx.BodyFatFraction : BodyConfig.ReferenceBodyFatFraction,
                        BodyConfig);
                    s = s with
                    {
                        EnergyReserve = EnergyMath.Apply(milkReserve, -lc.Kcal, BodyConfig),
                        SpentKcalTotal = s.SpentKcalTotal + lc.Kcal,
                        LastNursedAt = lc.OccurredAt,
                        Postpartum = s.Postpartum is { } ppMilk ? ppMilk with { IsBreastfeeding = true } : s.Postpartum
                    };
                }

                    break;

                case InfantOrphaned io when io.Child == ctx.Id:
                    s = s with { OrphanedInfant = true };
                    break;

                // Food eaten goes into the gut and is absorbed over the following hours.
                case Objects.FoodConsumed fc when fc.Actor == ctx.Id:
                {
                    var eaten = fc.Kcal ?? BodyConfig.UnsourcedPortionKcal;
                    s = s with { GutKcal = s.GutKcal + eaten, EatenKcalTotal = s.EatenKcalTotal + eaten, Hunger = Clamp01p(s.Hunger - eaten / BodyConfig.KcalPerHungerPoint) };
                }

                    break;
            }

            // SAM spiky mimo switch — NightmareTriggered a StressSpiked
            if (@event is Sleep.NightmareTriggered)
                s = s with { AcuteArousalLevel = Math.Min(100, s.AcuteArousalLevel + BodyConfig.NightmareAcuteArousalSpike) };
            if (@event is Psychology.StressSpiked sp2 && sp2.NewStress > 70)
            {
                var samSpike = (sp2.NewStress - 70) * BodyConfig.StressSpikedAcuteArousalWeight;
                s = s with { AcuteArousalLevel = Math.Min(100, s.AcuteArousalLevel + samSpike) };
            }

            State = s;
        }

        private PhysiologyState AdvanceCycleDay(PhysiologyState s, WDateTime now, IHumanContext ctx, IEventCollector box)
        {
            if (s.Cycle is null || s.Cycle.Phase == CyclePhase.Paused)
                return s;

            var (day, phase, length, ovulDay) = CalculateCycleProgression(s.Cycle!);

            s = s with { Cycle = UpdateSuppressionAccumulator(s, ctx, now, box) };

            s = EmitCycleProgressionEvents(s, now, ctx, box, day, phase, length, ovulDay);
            s = ApplyCycleSymptoms(s);

            // PhysiologyCycle (5001) is logged once per tick by OrchestratedHuman.LogState
            // (alongside the 5000/5100/5200 snapshots). Logging it here too double-sourced it.

            return s;
        }

        private (int day, CyclePhase phase, int length, int ovulDay) CalculateCycleProgression(MenstrualCycleState c)
        {
            // The length is drawn once per cycle (when it wraps to day 1) and read from the stored value
            // afterwards; re-rolling it every day made the wrap day, ovulation day and phase flicker.
            var length = c.CurrentCycleLength;
            var day = c.DayInCycle + 1;
            if (day > length)
            {
                day = 1;
                length = Math.Max(_cycleCfg.MinCycleLengthDays, Math.Min(_cycleCfg.MaxCycleLengthDays,
                    _cycleCfg.MeanCycleLengthDays + (int)Math.Round(Normal(_rng, 0, _cycleCfg.VariabilityDaysStdDev))));
            }
            // Ovulation = cycle length − mean luteal phase. Luteal length ≈ 11.7-12.4 days across two
            // pooled cohort studies (Najmabadi et al. 2020: 11.7 days SD 2.8; Bull et al. 2019: 12.4 days,
            // 95% CI 7-17) — NOT the textbook fixed 14 days.
            // The follicular phase is the main source of variability — ovulDay changes every cycle.
            var ovulDay = Math.Max(_cycleCfg.MensesMeanDays + 2, length - _cycleCfg.LutealMeanDays);
            var phase = PhaseFor(day, length, _cycleCfg.MensesMeanDays, ovulDay);
            return (day, phase, length, ovulDay);
        }

        // Share of ovulatory cycles by years since menarche: anovulatory 55–82 % in the first two years, 10–20 % up to five (1997 review); linear in between, full by year 8.
        private static double OvulatoryFraction(double yearsSinceMenarche) => yearsSinceMenarche switch
        {
            <= 2.0 => 0.3,
            <= 5.0 => 0.3 + 0.55 * (yearsSinceMenarche - 2.0) / 3.0,
            _ => Math.Min(1.0, 0.85 + 0.15 * (yearsSinceMenarche - 5.0) / 3.0)
        };

        // Share of the adult testosterone level: prepubertal boys sit at a few percent (<7–20 vs 300–1200 ng/dL), adult range from 17–18.
        private double PubertyFactor(double ageYears)
        {
            var progress = Math.Clamp((ageYears - _pubertyOnsetAge) / BodyConfig.MalePubertyDurationYears, 0.0, 1.0);
            return BodyConfig.PrepubertalTestosteroneFraction + (1.0 - BodyConfig.PrepubertalTestosteroneFraction) * progress;
        }

        private PhysiologyState EmitCycleProgressionEvents(PhysiologyState s, WDateTime now, IHumanContext ctx, IEventCollector box, int day, CyclePhase phase, int length, int ovulDay)
        {
            var c = s.Cycle!;
            box.Add(new CycleDayAdvanced(now, ctx.Id, day, phase));

            var isMenses = phase == CyclePhase.Menses;
            if (!_mensesOn && isMenses) { box.Add(new MensesStarted(now, ctx.Id)); _mensesOn = true; }
            if (_mensesOn && !isMenses) { box.Add(new MensesEnded(now, ctx.Id)); _mensesOn = false; }

            // High/Moderate contraception suppresses ovulation
            // AnovulatoryCycleActive suppresses ovulation due to HPA suppression.
            var contraceptionSuppressesOvul = s.CurrentContraception is ContraceptionLevel.High or ContraceptionLevel.Moderate;
            // A new cycle after menarche is often anovulatory while the axis matures (rolled once, on day 1).
            var ovulatoryShare = OvulatoryFraction(ComputeAgeYearsFractional(now.Date) - _menarcheAge);
            var immature = day == 1 ? ovulatoryShare < 1.0 && !ctx.Random.Chance(ovulatoryShare) : c.ImmatureAnovulatoryCycle;
            var ovulWindow = phase == CyclePhase.Ovulation && !contraceptionSuppressesOvul && !s.Cycle!.AnovulatoryCycleActive && !immature;
            if (_cycleCfg.EnableOvulationWindowEvents && ovulWindow && !c.OvulationWindow)
                box.Add(new OvulationWindowOpened(now, ctx.Id));

            // On reset to day 1, store the actual length of this cycle (ovulDay is then computed from it).
            var currentLength = day == 1 ? length : c.CurrentCycleLength;

            var next = c with
            {
                DayInCycle = day,
                Phase = phase,
                OvulationWindow = ovulWindow,
                ImmatureAnovulatoryCycle = immature,
                LastMensesStart = (day == 1) ? now.Date : c.LastMensesStart,
                CurrentCycleLength = currentLength
            };
            return s with { Cycle = next };
        }

        private PhysiologyState ApplyCycleSymptoms(PhysiologyState s)
        {
            var (pain, bloatTarget, tenderTarget, libido, estradiol, progesterone) = SymptomsFor(s.Cycle!, s.CurrentContraception);
            var day = (double)s.Cycle!.DayInCycle;
            var ovulDay = (double)Math.Max(_cycleCfg.MensesMeanDays + 2, s.Cycle.CurrentCycleLength - _cycleCfg.LutealMeanDays);
            var lutealFactor = Math.Max(0, (day - (ovulDay + 7)) / 7.0);
            var isPmddActive = _cycleCfg.PmsRisk > 0.3 && lutealFactor > 0.5;
            return s with
            {
                Pain = Clamp01p(s.Pain + pain),
                Cycle = s.Cycle with
                {
                    SymptomBloat = ApproachClamped(s.Cycle.SymptomBloat, bloatTarget, _cycleCfg.SymptomTrackingRatePerDay),
                    SymptomBreastTender = ApproachClamped(s.Cycle.SymptomBreastTender, tenderTarget, _cycleCfg.SymptomTrackingRatePerDay),
                    LibidoMod = libido,
                    PmddActive = isPmddActive,
                    Estradiol = estradiol,
                    Progesterone = progesterone
                }
            };
        }

        private PhysiologyState AdvancePregnancy(PhysiologyState s, WDateTime now, IHumanContext ctx, IEventCollector outbox, PregnancyState pregnancy)
        {
            var daysPregnant = pregnancy.ConceivedOn.DaysUntil(now.Date);
            // LibidoMod per trimester (Basson 2006 review): 1st tri ↓ (nausea/fatigue), 2nd tri ↑, 3rd tri ↓↓
            var pregnancyLibidoMod = daysPregnant < 93 ? 0.5 : daysPregnant < 186 ? 0.8 : 0.4;

            if (!pregnancy.Discovered && daysPregnant >= BodyConfig.PregnancyDiscoveryMinDays)
            {
                pregnancy = pregnancy with { Discovered = true, DiscoveredOn = now.Date };
                s = s with { Pregnancy = pregnancy };
                outbox.Add(new PregnancyDiscovered(now, ctx.Id, pregnancy.OtherParent));
                using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
                {
                    _log.PhysiologyPregnancyDiscovered(
                        ctx.Id.Value.ToString(),
                        pregnancy.OtherParent.Value.ToString(),
                        daysPregnant);
                }
            }

            if (now.Date >= pregnancy.EstimatedDueDate)
            {
                outbox.Add(new ChildBorn(now, ctx.Id, pregnancy.OtherParent));
                using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
                {
                    _log.PhysiologyChildBorn(
                        ctx.Id.Value.ToString(),
                        pregnancy.OtherParent.Value.ToString(),
                        pregnancy.ConceivedOn.ToString(),
                        pregnancy.EstimatedDueDate.ToString());
                }

                return s with
                {
                    Pregnancy = null,
                    Pain = 90,  // porod je akutně bolestivý
                    Energy = 20,  // vyčerpaná po porodu
                    Cycle = s.Cycle is null
                        ? null
                        : s.Cycle with { Phase = CyclePhase.Paused, OvulationWindow = false, LibidoMod = 0.3 },
                    Postpartum = new PostpartumState(0, PostpartumPhase.Immediate, HormonalCrashActive: true),
                    // Postpartum HairLoss: estrogen propad → telogen effluvium
                    Aging = s.Aging is { } birthAging
                        ? birthAging with { HairDensity = Math.Max(0.1, birthAging.HairDensity - BodyConfig.HairLossPostpartumAmount) }
                        : s.Aging
                };
            }

            return s with
            {
                Pregnancy = pregnancy with { DaysPregnant = (int)daysPregnant },
                Cycle = s.Cycle is null
                    ? null
                    : s.Cycle with { Phase = CyclePhase.Paused, OvulationWindow = false, LibidoMod = pregnancyLibidoMod }
            };
        }

        private PhysiologyState AdvancePostpartum(PhysiologyState s, WDateTime now, IHumanContext ctx, IEventCollector outbox)
        {
            var pp = s.Postpartum!;
            var days = pp.DaysSinceBirth + 1;
            var newPhase = days switch
            {
                <= 3 => PostpartumPhase.Immediate,
                <= 7 => PostpartumPhase.FirstWeek,
                <= 42 => PostpartumPhase.SixWeeks,
                _ => PostpartumPhase.FullRecovery
            };

            if (newPhase != pp.Phase)
                outbox.Add(new PostpartumPhaseChanged(now, ctx.Id, newPhase));

            // Postpartum LibidoMod: the prolactin-mediated suppression eases over ~6 months (0.3 → 1.0).
            // Breastfeeding prolongs the suppression via prolactin → multiply by 0.7.
            var postpartumLibidoMod = Math.Clamp(0.3 + (days / 180.0) * 0.7, 0.3, 1.0);
            if (pp.IsBreastfeeding) postpartumLibidoMod = Math.Max(0.3, postpartumLibidoMod * 0.7);
            if (s.Cycle?.Phase == CyclePhase.Paused)
                s = s with { Cycle = s.Cycle with { LibidoMod = postpartumLibidoMod } };

            if (newPhase == PostpartumPhase.FullRecovery)
            {
                // The cycle resumes now; breastfeeding keeps the record (and its fertility suppression) up to LactationFertilityDays.
                var lactating = pp.IsBreastfeeding && days < BodyConfig.LactationFertilityDays;
                return s with
                {
                    Postpartum = lactating ? pp with { DaysSinceBirth = days, Phase = newPhase, HormonalCrashActive = false } : null,
                    Cycle = s.Cycle is { Phase: CyclePhase.Paused } ? s.Cycle with { Phase = CyclePhase.Follicular, LibidoMod = 1.0 } : s.Cycle
                };
            }

            // Deactivate the hormonal crash after 7 days (the progesterone/estrogen crash phase ends)
            var hormonalCrash = days <= 7;
            return s with { Postpartum = pp with { DaysSinceBirth = days, Phase = newPhase, HormonalCrashActive = hormonalCrash } };
        }

        private PhysiologyState TryStartPregnancy(PhysiologyState s, SexualEncounterOutcome encounter, IHumanContext ctx, IEventCollector outbox)
        {
            if (ctx.Biology != SexBiology.Female || s.Pregnancy is not null || (encounter.From != ctx.Id && encounter.To != ctx.Id))
            {
                return s;
            }

            // No cycle (before menarche) or a paused one (menopause, postpartum) cannot conceive.
            if (s.Cycle is null || s.Cycle.Phase == CyclePhase.Paused)
            {
                return s;
            }

            var otherParent = encounter.From == ctx.Id
                ? encounter.To
                : encounter.From;
            var conceptionChance = ConceptionChance(s, encounter);
            var conceived = ctx.Random.Chance(conceptionChance);

            using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
            {
                _log.PhysiologyConceptionEvaluated(
                    ctx.Id.Value.ToString(),
                    otherParent.Value.ToString(),
                    conceptionChance,
                    s.Cycle?.OvulationWindow == true,
                    encounter.Intent.ToString(),
                    encounter.Contraception.ToString(),
                    conceived ? "Conceived" : "NotConceived");
            }

            if (!conceived)
            {
                return s;
            }

            var pregnancy = new PregnancyState(
                otherParent,
                encounter.OccurredAt.Date,
                encounter.OccurredAt.Date.AddDays(BodyConfig.PregnancyTermDays));

            outbox.Add(new PregnancyStarted(encounter.OccurredAt, ctx.Id, otherParent, pregnancy.EstimatedDueDate));
            using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultPhysiologyEngine)))
            {
                _log.PhysiologyPregnancyStarted(
                    ctx.Id.Value.ToString(),
                    otherParent.Value.ToString(),
                    pregnancy.EstimatedDueDate.ToString());
            }

            return s with
            {
                Pregnancy = pregnancy,
                Cycle = s.Cycle is null
                    ? null
                    : s.Cycle with { Phase = CyclePhase.Paused, OvulationWindow = false, LibidoMod = 0.5 } // 1. trimestr
            };
        }

        /// <summary>
        /// Calculates the probability of conception for a given encounter, clamped to [0.0, 0.65].
        /// </summary>
        /// <remarks>
        /// Calculation pipeline:
        /// <code>
        /// chance = BaseConceptionChancePerEncounter
        ///   × (OvulationConceptionMultiplier if OvulationWindow is open, else 1.0)
        ///   × intent factor  (AvoidPregnancy=0.35, Indifferent=1.0, Open=1.10, TryingForChild=1.35)
        ///   × contraception factor (None=1.0, Low=0.55, Moderate=0.25, High=0.04)
        /// </code>
        /// The intent factor models behavioral differences (e.g., timing intercourse); the
        /// contraception factor models method efficacy. The hard cap of 0.65 prevents edge-case
        /// probabilities from becoming near-certain.
        /// </remarks>
        /// <param name="s">Current physiology state, checked for an open ovulation window.</param>
        /// <param name="encounter">Sexual encounter carrying intent and contraception metadata.</param>
        /// <returns>Conception probability in [0.0, 0.65].</returns>
        private double ConceptionChance(PhysiologyState s, SexualEncounterOutcome encounter)
        {
            var chance = BodyConfig.BaseConceptionChancePerEncounter;

            var ageYears = s.Aging?.AgeYears ?? 0;
            chance *= Math.Clamp(1.0 - Math.Max(0, ageYears - BodyConfig.FertilityDeclineStartAge) * BodyConfig.FertilityDeclinePerYear, 0.0, 1.0);

            // Wilcox 1995: pregnancies occur only within the six days ending on the ovulation day (0.10 five days before, 0.33 on the day).
            if (s.Cycle is { AnovulatoryCycleActive: false, ImmatureAnovulatoryCycle: false } cycle)
            {
                var ovulationDay = Math.Max(_cycleCfg.MensesMeanDays + 2, cycle.CurrentCycleLength - _cycleCfg.LutealMeanDays);
                var daysBeforeOvulation = ovulationDay - cycle.DayInCycle;
                chance *= daysBeforeOvulation is >= 0 and <= 5
                    ? BodyConfig.OvulationConceptionMultiplier * (0.10 + 0.23 * (5 - daysBeforeOvulation) / 5.0) / 0.33
                    : 0.0;
            }
            else
            {
                chance = 0.0;
            }

            if (s.Postpartum is { IsBreastfeeding: true })
            {
                chance *= BodyConfig.LactationConceptionMultiplier;
            }

            chance *= encounter.Intent switch
            {
                ReproductiveIntent.AvoidPregnancy => 0.35,
                ReproductiveIntent.TryingForChild => 1.35,
                ReproductiveIntent.OpenToPregnancy => 1.10,
                _ => 1.0
            };

            chance *= encounter.Contraception switch
            {
                ContraceptionLevel.None => 1.0,
                ContraceptionLevel.Low => 0.55,
                ContraceptionLevel.Moderate => 0.25,
                ContraceptionLevel.High => 0.04,
                _ => 0.25
            };

            return Math.Clamp(chance, 0.0, 0.65);
        }

        /// <summary>
        /// Returns per-day physiological symptom deltas for the current cycle phase.
        /// Values represent increments applied once per 24 accumulated game hours.
        /// </summary>
        /// <param name="c">Current menstrual cycle state from which <c>Phase</c> is read.</param>
        /// <returns>
        /// A tuple of (pain delta, bloat <b>target</b>, breast-tenderness <b>target</b>, libido multiplier).
        /// Pain is a per-day delta accumulated into the general Pain channel (which decays separately);
        /// bloat and tenderness are absolute target levels (0..100) that the state relaxes toward in
        /// <see cref="ApplyCycleSymptoms"/>, so they oscillate with the cycle instead of accumulating:
        /// <list type="bullet">
        ///   <item><description>
        ///     <b>Menses</b>: Pain +3, Bloat +2, Tenderness +2, LibidoMod 0.90.
        ///     Elevated prostaglandin levels cause cramping and bloating;
        ///     reduced libido is driven by discomfort and low estrogen.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Follicular</b>: Pain −2, Bloat −1, Tenderness −1, LibidoMod 1.05.
        ///     Rising estrogen reduces inflammation; energy and libido recover.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Ovulation</b>: Pain 0, Bloat 0, Tenderness 0, LibidoMod 1.15.
        ///     Peak estrogen and LH surge; libido is highest; symptoms minimal.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Luteal</b>: Pain +1, Bloat +1, Tenderness +1, LibidoMod 0.95.
        ///     Progesterone dominance; mild PMS precursors, slightly reduced libido.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Paused</b> (pregnancy/other): neutral zero deltas, LibidoMod 1.0.
        ///   </description></item>
        /// </list>
        /// </returns>
        /// <summary>
        /// Sinusoidal model of menstrual-cycle symptoms (replacing the phase-step constants).
        /// The calculation is a continuous function of the day in the cycle — Gaussian curves for menses and the luteal phase.
        /// Scientific basis: the estrogen/progesterone drift is smooth, not a binary switch
        /// (reference: physiology-psychology.md).
        /// </summary>
        private (double pain, double bloatTarget, double tenderTarget, double libidoMod, double estradiol, double progesterone) SymptomsFor(
            MenstrualCycleState c,
            ContraceptionLevel contraception = ContraceptionLevel.Unspecified)
        {
            if (c.Phase == CyclePhase.Paused)
                return (0.0, 0.0, 0.0, 1.0, 20.0, 10.0);

            var day = (double)c.DayInCycle;
            // Ovulation day for this cycle — dynamic per cycle (stored in CurrentCycleLength).
            var ovulDay = (double)Math.Max(_cycleCfg.MensesMeanDays + 2, c.CurrentCycleLength - _cycleCfg.LutealMeanDays);
            var mensesMid = _cycleCfg.MensesMeanDays / 2.0;

            // Pain: a Gaussian spike during menses + luteal escalation
            var mensesPain = 4.0 * Math.Exp(-Math.Pow(day - mensesMid, 2) / (2 * mensesMid));
            var lutealPain = 1.5 * Math.Max(0, (day - (ovulDay + 7)) / 7.0);
            var rawPain = (mensesPain + lutealPain) * _cycleCfg.PainBaseMultiplier;

            // Bloat TARGET (0..100): a Gaussian peak during menses + a late-luteal (PMS) ramp.
            // Returns the target level the state relaxes toward in ApplyCycleSymptoms — not an increment.
            var mensesBloat = _cycleCfg.MensesBloatPeak * Math.Exp(-Math.Pow(day - mensesMid, 2) / (2 * mensesMid));
            var lutealBloat = _cycleCfg.LutealBloatPeak * Math.Max(0, (day - (ovulDay + 7)) / 7.0);
            var bloatTarget = (mensesBloat + lutealBloat) * _cycleCfg.BloatBaseMultiplier;

            // Breast tenderness TARGET (0..100): dominant in the late luteal phase, mild during menses.
            var mensesTender = _cycleCfg.MensesBreastTenderPeak * Math.Exp(-Math.Pow(day - mensesMid, 2) / (2 * mensesMid));
            var lutealTender = _cycleCfg.LutealBreastTenderPeak * Math.Max(0, (day - (ovulDay + 5)) / 7.0);
            var tenderTarget = (mensesTender + lutealTender) * _cycleCfg.BreastTenderMultiplier;

            // Ovarian hormones (proxies, 0..100) → desire (estradiol+ / progesterone−).
            var (estradiol, progesterone) = CycleHormones(day, ovulDay, mensesMid);
            var libidoMod = CycleLibido(estradiol, progesterone, day, mensesMid);

            // PMDD amplifier — luteal symptoms are more severe for characters with PmsRisk > 0.3
            // Contraception (High/Moderate) reduces PMS/PMDD severity
            var contraFactor = contraception switch
            {
                ContraceptionLevel.High => 0.2,
                ContraceptionLevel.Moderate => 0.5,
                ContraceptionLevel.Low => 0.8,
                _ => 1.0
            };
            var lutealFactor = Math.Max(0, (day - (ovulDay + 7)) / 7.0);   // 0..1 v luteálu
            var pmddMultiplier = 1.0 + _cycleCfg.PmsRisk * lutealFactor * 1.5 * contraFactor;
            rawPain *= pmddMultiplier;
            bloatTarget *= pmddMultiplier;
            tenderTarget *= pmddMultiplier;

            return (rawPain, bloatTarget, tenderTarget, libidoMod, estradiol, progesterone);
        }

        /// <summary>
        /// Ovarian-hormone proxies [0..100] for a given cycle day. Estradiol: follicular ramp +
        /// periovulatory surge (~ovulDay) + smaller mid-luteal bump. Progesterone: ~0 before
        /// ovulation, sharp rise to a mid-luteal peak (~ovulDay+7), falls pre-menses.
        /// Source: human-behavior-npc B.2 (estradiol+/progesteron− → touha; replicated).
        /// </summary>
        private static (double estradiol, double progesterone) CycleHormones(double day, double ovulDay, double mensesMid)
        {
            var follicularRamp = 18.0 * Math.Clamp((day - mensesMid) / Math.Max(1.0, ovulDay - mensesMid), 0, 1);
            var ovulSurge = 80.0 * Math.Exp(-Math.Pow(day - ovulDay, 2) / (2 * 2.0 * 2.0));
            var lutealEstroBump = 35.0 * Math.Exp(-Math.Pow(day - (ovulDay + 7), 2) / (2 * 4.0 * 4.0));
            var estradiol = Math.Clamp(10.0 + follicularRamp + ovulSurge + lutealEstroBump, 5, 100);

            var progRaw = 90.0 * Math.Exp(-Math.Pow(day - (ovulDay + 7), 2) / (2 * 4.5 * 4.5));
            var progesterone = Math.Clamp(4.0 + (day >= ovulDay ? progRaw : progRaw * 0.05), 3, 100);
            return (estradiol, progesterone);
        }

        /// <summary>
        /// Cycle desire multiplier from ovarian hormones: <c>1 + 0.30·E − 0.20·P</c> (E,P normalised
        /// 0..1) plus a mild menses dip, clamped to [0.80, 1.25]. Direction and within-subject
        /// magnitude confirmed: estradiol+ on desire (Roney &amp; Simmons 2013, Hormones and Behavior
        /// 63(4):636-645, γ≈+0.16 at 2-day lag), progesterone− on desire (γ≈−0.13 to −0.20).
        /// Periovulatory peak (~+25% at this clamp) matches the modest, replicated fertile-window
        /// desire increase (Arslan et al. 2018/2021, JPSP, 26,000-entry preregistered diary study;
        /// d-equivalent effect sizes 0.12-0.43) — NOT the often-cited but overstated 25-60% figure.
        /// The 0.30/0.20 coefficients are a tuned heuristic translation of those within-subject betas
        /// onto GET's 0-100 proxy scale, not a direct unit-for-unit mapping.
        /// ✅ VERIFIED 2026-06 (see GET_MenstrualCycle_Hormone_Calibration_Implementation_Plan_v2.md).
        /// </summary>
        // DECISION (2026-06, peer-review verified): do NOT add a fertile-window shift in
        // preferred-partner traits (masculinity, facial/body symmetry — "ovulatory shift hypothesis").
        // Large preregistered studies (Jones et al. 2018; Jünger et al. 2018; Marcinkowska et al.
        // 2016/2018; Stern et al. 2020/2021) consistently find null effects; the supporting 2014
        // meta-analysis (Gildersleeve et al.) is contradicted by a same-year counter-analysis
        // (Wood et al.) and has not held up. Only the overall desire/initiation increase modeled
        // here is well-replicated.
        private static double CycleLibido(double estradiol, double progesterone, double day, double mensesMid)
        {
            var mensesDip = -0.10 * Math.Exp(-Math.Pow(day - mensesMid, 2) / 4.0);
            // Upper clamp tightened to 1.25 — Roney & Simmons (2013) and Arslan et al. (2018/2021)
            // support a modest ~10-25% periovulatory desire increase, not higher; 1.30 left unused
            // headroom beyond what's evidenced.
            return Math.Clamp(
                1.0 + 0.30 * (estradiol / 100.0) - 0.20 * (progesterone / 100.0) + mensesDip,
                0.80, 1.25);
        }

        private static CyclePhase PhaseFor(int day, int length, int mensesDays, int ovulationDay)
        {
            if (day <= mensesDays)
            {
                return CyclePhase.Menses;
            }

            if (day < ovulationDay)
            {
                return CyclePhase.Follicular;
            }

            if (day >= ovulationDay && day <= ovulationDay + 1)
            {
                return CyclePhase.Ovulation;
            }

            return CyclePhase.Luteal;
        }

        private static MenstrualCycleState SeedCycle(MenstrualCycleConfig cfg, IRandomSource rng, WDateOnly now, bool startAtMenses = false)
        {
            // Sample the length of this initialization cycle from the same distribution as at runtime.
            var cycleLength = Math.Max(cfg.MinCycleLengthDays, Math.Min(cfg.MaxCycleLengthDays,
                cfg.MeanCycleLengthDays + (int)Math.Round(Normal(rng, 0, cfg.VariabilityDaysStdDev))));
            var ovulDay = Math.Max(cfg.MensesMeanDays + 2, cycleLength - cfg.LutealMeanDays);
            var day = startAtMenses ? 1 : rng.Next(1, Math.Max(2, cycleLength));
            day = Math.Clamp(day, 1, cfg.MaxCycleLengthDays);
            var phase = PhaseFor(day, cycleLength, cfg.MensesMeanDays, ovulDay);

            // Back-estimate when menstruation began
            var lastMensesStart = now.AddDays(-(day - 1));

            // Seed hormones consistent with the starting day (so a fresh cycle isn't at defaults
            // until the first day rollover).
            var mensesMid = cfg.MensesMeanDays / 2.0;
            var (estradiol, progesterone) = CycleHormones(day, ovulDay, mensesMid);
            return new MenstrualCycleState(
                Phase: phase,
                DayInCycle: day,
                OvulationWindow: false,
                SymptomPain: 0, SymptomBreastTender: 0, SymptomBloat: 0,
                LibidoMod: CycleLibido(estradiol, progesterone, day, mensesMid),
                LastMensesStart: lastMensesStart,
                CurrentCycleLength: cycleLength,
                Estradiol: estradiol,
                Progesterone: progesterone);
        }

        private double SafeHours(WTimeSpan dt) => Math.Max(0, dt.TotalHours);

        private static double Normal(IRandomSource r, double mean, double std)
        {
            // Box-Muller
            var u1 = 1.0 - r.NextUnit();
            var u2 = 1.0 - r.NextUnit();
            var z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            return mean + std * z;
        }

        private static double Approach(double value, double target, double by) =>
            (value < target) ? Math.Min(target, value + by) : Math.Max(target, value - by);

        private static double Clamp01p(double v) => Math.Max(0, Math.Min(100, v));

        /// <summary>
        /// Moves <paramref name="current"/> toward <paramref name="target"/> by a fraction
        /// <paramref name="rate"/> (0..1) and clamps the result to [0, 100]. Used for cyclic
        /// symptoms that must track a phase target (rise <i>and</i> fall) rather than accumulate.
        /// </summary>
        private static double ApproachClamped(double current, double target, double rate)
            => Clamp01p(current + (target - current) * Math.Clamp(rate, 0.0, 1.0));

        /// <summary>
        /// Computes the new vitamin D level: subtracts the diurnal loss and — if the character
        /// is outdoors under sufficient irradiance — adds solar restoration.
        /// </summary>
        private double ComputeVitaminD(double current, double h, CelestialContext? celestial, SurfaceKind surface)
        {
            // Outdoors under sufficient irradiance: skin synthesis restores vitamin D.
            if (celestial is { } cel
                && cel.IrradianceFactor > BodyConfig.VitaminDSunThreshold
                && surface is SurfaceKind.Public or SurfaceKind.Social)
            {
                var restoration = Math.Min(
                    BodyConfig.VitaminDRestorationPerHourPerIrradiance * cel.IrradianceFactor * h,
                    BodyConfig.VitaminDMaxOutdoorRestorationPerHour * h);
                return Clamp01p(current + restoration);
            }

            // No sufficient sun exposure: passive decay only, deliberately set to a fraction of
            // IronDecayPerHour to reflect 25(OH)D's much longer serum half-life (~15 days).
            return Clamp01p(current - BodyConfig.VitaminDDecayPerHour * h);
        }

        /// <inheritdoc/>
        public void RestoreState(PhysiologyState state)
        {
            State = state;
            RestoreAccumulators(state);
        }

        /// <summary>Reinstates the partial-day counters and the menses flag the engine keeps outside its state record.</summary>
        private void RestoreAccumulators(PhysiologyState state)
        {
            _accHours = state.DayAccumulatorHours;
            _injuryAccHours = state.InjuryAccumulatorHours;
            _postpartumAccHours = state.PostpartumAccumulatorHours;
            _mensesOn = state.Cycle?.Phase == CyclePhase.Menses;
        }

        /// <summary>
        /// Replaces the current state with the provided snapshot.
        /// Used by the persistence layer to reload serialized state after a save/load cycle,
        /// and by tests to set up specific initial conditions.
        /// </summary>
        /// <param name="state">The state to restore.</param>
        public void RestoreState(PhysiologyState state, WDateOnly today = default)
        {
            var ageYears = ComputeAgeYears(today);

            if (state.Aging is not null)
                state = state with { Aging = state.Aging with { AgeYears = ageYears } };

            if (state.Cycle is not null && ageYears > 0 && ageYears < Math.Floor(_menarcheAge))
                state = state with { Cycle = null };

            State = state;
            RestoreAccumulators(state);
        }

        #region Object affordance application

        /// <summary>
        /// Applies the physiological effect of a single object affordance event.
        /// Only <see cref="AffordanceType.Hunger"/> and <see cref="AffordanceType.Thirst"/>
        /// map to direct physiology changes. All other types (MoodBoost, Warmth, Social…)
        /// belong to <c>DefaultPsychologyEngine</c>.
        /// </summary>
        /// <param name="s">Current physiology state.</param>
        /// <param name="oaa">Affordance event carrying type and satisfaction [0..1].</param>
        private PhysiologyState ApplyObjectAffordance(PhysiologyState s, Objects.ObjectAffordanceApplied oaa)
            => oaa.AffordanceType switch
            {
                // Hunger is relieved by the energy eaten (FoodConsumed), not by the affordance.
                AffordanceType.Hunger => s,

                AffordanceType.Thirst => s with
                {
                    WaterDeficitL = WaterMath.Deficit(s, BodyConfig),
                    GutWaterL = s.GutWaterL + oaa.Satisfaction * BodyConfig.AffordanceThirstMaxDelta * BodyConfig.LitresPerThirstPoint,
                    Thirst = WaterMath.ViewThirst(WaterMath.Deficit(s, BodyConfig), s.GutWaterL + oaa.Satisfaction * BodyConfig.AffordanceThirstMaxDelta * BodyConfig.LitresPerThirstPoint, BodyConfig)
                },

                // All other affordance types are not physiology concerns.
                _ => s
            };

        #endregion Object affordance application

        #region Cycle — HPA suppression

        /// <summary>
        /// Updates the HPA-axis suppression accumulator based on current stress and sleep debt.
        /// Called once per game-day during cycle progression.
        /// </summary>
        /// <remarks>
        /// Biological mechanism: elevated cortisol (from chronic stress or sleep deprivation)
        /// suppresses GnRH pulse frequency via the hypothalamic KNDy neuron network,
        /// reducing LH amplitude below the threshold needed to trigger ovulation.
        /// References: Fenster et al. (1999); Schliep et al. (2015, Human Reproduction).
        /// </remarks>
        /// <param name="s">Current physiology state — provides sleep debt.</param>
        /// <param name="ctx">Character context — provides previous-tick stress via snapshot.</param>
        /// <param name="now">Current in-world time for event timestamps.</param>
        /// <param name="outbox">Collector for suppression events.</param>
        /// <returns>Updated <see cref="MenstrualCycleState"/> with recalculated suppression fields.</returns>
        private MenstrualCycleState UpdateSuppressionAccumulator(
            PhysiologyState s,
            IHumanContext ctx,
            WDateTime now,
            IEventCollector outbox)
        {
            var c = s.Cycle!;

            // Read stress from the previous tick's snapshot (1-tick lag is intentional and acceptable
            // for a slow-acting HPA mechanism that operates over days, not minutes).
            var stress = ctx.Snapshot.Psychology.Stress;
            var sleepDebt = s.SleepDebtHours;

            // Suppression load: stress above threshold OR significant sleep debt both activate HPA suppression.
            // Sleep debt contribution: each hour above threshold = 0.5 stress-equivalent points.
            var sleepDebtContribution = Math.Max(0, sleepDebt - _cycleCfg.AnovulatorySleepDebtThresholdHours) * 0.5;
            var effectiveLoad = stress + sleepDebtContribution;
            var isSuppressive = effectiveLoad >= _cycleCfg.AnovulatoryStressThreshold;

            var wasAnovulatory = c.AnovulatoryCycleActive;
            double newAccDays;

            if (isSuppressive)
            {
                // Accumulate: count up toward onset threshold.
                newAccDays = c.StressSuppressionAccDays + 1.0;
            }
            else
            {
                // Recovery: decay faster (asymmetric — matches allostatic load recovery pattern).
                newAccDays = Math.Max(0, c.StressSuppressionAccDays - 1.5);
            }

            // Determine new suppression flag.
            var isNowAnovulatory = newAccDays >= _cycleCfg.AnovulatoryOnsetDays
                                   || (wasAnovulatory && newAccDays > 0);
            // ^ Keep suppression active until accumulator fully clears (hysteresis).

            // Emit transition events.
            if (!wasAnovulatory && isNowAnovulatory)
                outbox.Add(new CycleSuppressionStarted(now, ctx.Id, stress));

            if (wasAnovulatory && !isNowAnovulatory)
                outbox.Add(new CycleSuppressionLifted(now, ctx.Id));

            return c with
            {
                StressSuppressionAccDays = newAccDays,
                AnovulatoryCycleActive = isNowAnovulatory
            };
        }

        #endregion Cycle — HPA suppression
    }
}
