// IPhysiology.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using Characters.Core;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Psychology;
    using GameEngineTools.World.Utils.Time;

    /// <summary>
    /// Tuning constants for <see cref="IPhysiologyEngine"/>. Every rate, threshold and
    /// multiplier the physiology pipeline uses lives here so scenarios can be retuned via
    /// configuration without recompiling. Bound from <c>Characters:Physiology</c>.
    /// </summary>
    /// <param name="RestingMetabolicRate">Resting metabolic rate (kcal/day) used as the metabolic baseline.</param>
    /// <param name="MaxSleepDebtHours">Upper bound on accumulated sleep-debt hours.</param>
    /// <param name="EnableMenstrualCycle">When <c>true</c>, female characters run the menstrual-cycle module.</param>
    /// <param name="MenstrualCycleBeginsInAge">Earliest possible age of menarche; each woman draws her own around <c>MenarcheMeanAge</c>.</param>
    /// <param name="MenarcheMeanAge">Mean age at menarche (cohort surveys: 12.5–12.7, SD ≈ 1.05).</param>
    /// <param name="MalePubertyOnsetMeanAge">Mean age at which a boy's testosterone starts to rise (genital stage 2: 10.1 in NHANES III, 11.5 in lab references); adult levels follow after <c>MalePubertyDurationYears</c>.</param>
    /// <param name="EnergyRecoveryPerSleepHour">Energy points restored per hour of sleep.</param>
    /// <param name="PainPassiveRecoveryPerHour">Pain points decayed per hour while awake and idle.</param>
    /// <param name="PainSleepRecoveryPerHour">Pain points decayed per hour of sleep.</param>
    /// <param name="BaseConceptionChancePerEncounter">Base conception probability per reproductively-relevant encounter.</param>
    /// <param name="OvulationConceptionMultiplier">Multiplier on the base chance on the day of ovulation; base × this = 0.33, the peak of Wilcox 1995 (unprotected).</param>
    /// <param name="PregnancyDiscoveryMinDays">Minimum days after conception before pregnancy can be discovered.</param>
    /// <param name="PregnancyTermDays">Gestation length in days from conception to birth.</param>
    /// <param name="EnableNutrition">When <c>true</c>, the nutrition sub-state (calories, vitamins, glucose) is tracked.</param>
    /// <param name="NutritionDecayPerHour">Per-hour decay of nutrition stores while awake.</param>
    /// <param name="CaloriesEatingGainPerHour">Calories restored per hour while eating.</param>
    /// <param name="ProteinEatingGainPerHour">Protein restored per hour while eating.</param>
    /// <param name="IronDecayPerHour">Passive per-hour iron decay when not eating iron-rich food.</param>
    /// <param name="IronEatingGainPerHour">Default per-hour iron gain while eating when the food's profile does not specify one.</param>
    /// <param name="InjuryRestRecoveryPerDay">Injury severity healed per day while resting.</param>
    /// <param name="InjuryActiveRecoveryPerDay">Injury severity healed per day while active.</param>
    /// <param name="InjuryInfectionImmuneLoadPerDay">Immune load added per day by an infected injury.</param>
    /// <param name="AllostaticLoadThresholdHunger">Hunger level above which allostatic load accumulates.</param>
    /// <param name="AllostaticLoadThresholdThirst">Thirst level above which allostatic load accumulates.</param>
    /// <param name="AllostaticLoadThresholdSleepDebt">Sleep-debt hours above which allostatic load accumulates.</param>
    /// <param name="AllostaticLoadThresholdPain">Pain level above which allostatic load accumulates.</param>
    /// <param name="AllostaticLoadThresholdImmune">Immune load above which allostatic load accumulates.</param>
    /// <param name="AllostaticLoadAccumRatePerHour">Allostatic load gained per hour while a threshold is breached.</param>
    /// <param name="AllostaticLoadDecayRatePerHour">Allostatic load shed per hour during active recovery (sleep/self-care).</param>
    /// <param name="CortisolDiurnalPeakHour">Hour of day at which the cortisol diurnal curve peaks.</param>
    /// <param name="CortisolDiurnalAmplitude">Amplitude of the cortisol diurnal oscillation.</param>
    /// <param name="CortisolAlloWeight">Weight of allostatic load on the cortisol baseline.</param>
    /// <param name="CortisolImmuneWeight">Weight of immune activation on the cortisol baseline.</param>
    /// <param name="ChronotypeOffsetHours">Stable circadian phase offset (positive = morning type, negative = night owl).</param>
    /// <param name="NaturalSleepStartHour">Hour of day the character naturally falls asleep.</param>
    /// <param name="CircadianPhaseRecoveryPerHour">Rate at which jet-lag phase disruption realigns per hour.</param>
    /// <param name="RecoveryDebtAccumAlloThreshold">Allostatic load above which recovery debt accumulates.</param>
    /// <param name="RecoveryDebtAccumRatePerHour">Recovery-debt hours gained per hour above the allostatic threshold.</param>
    /// <param name="RecoveryDebtDecayPerSleepHour">Recovery-debt hours shed per hour of sleep.</param>
    /// <param name="RecoveryDebtDecayPerSelfCareHour">Recovery-debt hours shed per hour of self-care.</param>
    /// <param name="EnableTestosteroneCycle">When <c>true</c>, male characters run the testosterone cycle.</param>
    /// <param name="TestosteronePeakHour">Hour of day the testosterone diurnal rhythm peaks.</param>
    /// <param name="TestosteroneAlloSuppression">Fraction by which allostatic load suppresses testosterone.</param>
    /// <param name="TestosteroneSleepDebtPenaltyPerHour">Testosterone reduction per hour of sleep debt.</param>
    /// <param name="SleepInertiaMaxHours">Maximum sleep-inertia duration after waking.</param>
    /// <param name="SocialPainCortisolSpike">Cortisol spike emitted on social rejection (HPA activation).</param>
    /// <param name="AcuteArousalDecayPerHour">Per-hour decay of acute SAM arousal (fast adrenaline response).</param>
    /// <param name="InjuryAcuteArousalSpike">Acute arousal spike on injury.</param>
    /// <param name="NightmareAcuteArousalSpike">Acute arousal spike on a nightmare.</param>
    /// <param name="StressSpikedAcuteArousalWeight">Weight converting a stress spike into acute arousal.</param>
    /// <param name="PhysicalFatigueAccumPerWorkHour">Physical (muscular) fatigue gained per hour of work.</param>
    /// <param name="PhysicalFatigueDecayPerSleepHour">Physical fatigue shed per hour of sleep.</param>
    /// <param name="PhysicalFatigueDecayPerIdleHour">Physical fatigue shed per hour while idle.</param>
    /// <param name="PhysicalFatigueSelfCareDecayBonus">Extra physical-fatigue decay per hour of self-care.</param>
    /// <param name="BloodGlucoseEatingGain">Blood-glucose gain from eating.</param>
    /// <param name="BloodGlucoseBaseDecayPerHour">Baseline blood-glucose decay per hour.</param>
    /// <param name="BloodGlucoseDipDecayBonus">Extra glucose decay during the post-meal rebound dip.</param>
    /// <param name="BloodGlucoseDipStartHours">Hours after a meal at which the glucose dip begins.</param>
    /// <param name="BloodGlucoseDipEndHours">Hours after a meal at which the glucose dip ends.</param>
    /// <param name="HypocortisolismAlloThreshold">Allostatic load above which the HPA axis downregulates (hypocortisolism paradox).</param>
    /// <param name="HypocortisolismDeclineRate">Rate of cortisol decline once hypocortisolism sets in.</param>
    /// <param name="SocialSupportCortisolBuffer">Cortisol reduction from sufficient social support (Eisenberger 2007).</param>
    /// <param name="SocialSupportClosenessThreshold">Closeness level required to trigger the social-support buffer.</param>
    /// <param name="SocialIsolationCortisolThreshold">Isolation duration/level above which cortisol rises (Cacioppo 2015).</param>
    /// <param name="SocialIsolationCortisolRatePerHour">Cortisol gained per hour of chronic social isolation.</param>
    /// <param name="ChronicPainAccumThreshold">Pain level above which chronic-pain days accumulate (Dantzer 2008).</param>
    /// <param name="ChronicPainDecayFactor">Decay factor applied to accumulated chronic-pain days.</param>
    /// <param name="CircadianTempAmplitude">Amplitude of the circadian body-temperature oscillation (Waterhouse 2005).</param>
    /// <param name="CircadianTempPeakHour">Hour of day at which body temperature peaks.</param>
    /// <param name="MenopauseAge">Age at which menopause occurs.</param>
    /// <param name="FertilityDeclineStartAge">Age from which conception chance falls (Dunson 2002: ages 19–26 are twice as fertile as 35–39).</param>
    /// <param name="FertilityDeclinePerYear">Fraction of full fertility lost per year past the start age; the default halves it at 37 and extrapolates linearly to zero at 47 (extrapolation, not measured).</param>
    /// <param name="AgingEnergyRecoveryPenaltyStart">Age at which energy-recovery aging penalty begins.</param>
    /// <param name="AgingEnergyRecoveryPenaltyPerYear">Energy-recovery penalty accrued per year past the start age.</param>
    /// <param name="AgingImmuneBaselineStart">Age at which the immune baseline begins to drift upward.</param>
    /// <param name="AgingImmuneBaselinePerYear">Immune baseline increase per year past the start age.</param>
    /// <param name="AgingTestosteronePenaltyStart">Age at which testosterone aging penalty begins.</param>
    /// <param name="AgingTestosteronePenaltyPerYear">Testosterone penalty accrued per year past the start age.</param>
    /// <param name="AltitudeHypoxiaThreshold">Altitude (m) above which hypoxia effects begin.</param>
    /// <param name="AltitudeAMSThreshold">Altitude (m) above which acute mountain sickness occurs.</param>
    /// <param name="AltitudeEnergyDecayBonusPerKm">Extra energy decay per km of altitude above the hypoxia threshold.</param>
    /// <param name="AltitudeAMSPainPerHour">Pain gained per hour while above the AMS threshold.</param>
    /// <param name="HairGrowthCmPerHour">Hair growth in cm per hour.</param>
    /// <param name="HairGreyingAgeStart">Age at which hair greying begins.</param>
    /// <param name="HairGreyingRatePerYear">Grey-fraction increase per year.</param>
    /// <param name="HairGreyingCortisolBoost">Extra greying per unit of chronic cortisol.</param>
    /// <param name="HairLossAgeStartMale">Age at which male androgenic hair loss begins.</param>
    /// <param name="HairLossRatePerYearMale">Hair-density loss per year for males.</param>
    /// <param name="HairLossStressThreshold">Stress level above which telogen-effluvium hair loss occurs.</param>
    /// <param name="HairLossStressRate">Hair-density loss per unit time above the stress threshold.</param>
    /// <param name="HairLossPostpartumAmount">Hair-density loss applied at postpartum onset.</param>
    /// <param name="HairDensityRecoveryPerHour">Hair-density recovery per hour.</param>
    /// <param name="WrinklingAgeStart">Age at which wrinkling begins.</param>
    /// <param name="WrinklingRatePerYear">Wrinkle-score increase per year.</param>
    /// <param name="WrinklingCortisolBoost">Extra wrinkling per unit of chronic cortisol.</param>
    /// <param name="SarcopeniaAgeStart">Age at which muscle-mass decline (sarcopenia) begins.</param>
    /// <param name="SarcopeniaRatePerYear">Muscle-mass fraction lost per year.</param>
    /// <param name="SarcopeniaMuscleMin">Lower bound on muscle-mass fraction.</param>
    /// <param name="BoneDensityDeclineAgeStart">Age at which bone-density decline begins.</param>
    /// <param name="BoneDensityDeclinePerYear">Bone-density fraction lost per year.</param>
    /// <param name="BoneDensityMenopauseMultiplier">Multiplier on bone-density decline after menopause.</param>
    /// <param name="BoneFragilityInjuryMultiplier">Injury-severity amplification from low bone density.</param>
    /// <param name="AgeSleepQualityThreshold">Age above which sleep quality declines.</param>
    /// <param name="AgeSleepQualityPenaltyPerYear">Sleep-quality penalty accrued per year past the threshold.</param>
    /// <param name="MaxLifespanYears">Hard upper bound on character lifespan in years.</param>
    /// <param name="NaturalMortalityAlloWeight">Hourly mortality risk contribution per allostatic-load point above threshold.</param>
    /// <param name="NaturalMortalityAlloSpikeMultiplier">Risk multiplier applied above the allostatic spike threshold.</param>
    /// <param name="NaturalMortalityImmuneWeight">Hourly mortality risk contribution per immune-load point above threshold.</param>
    /// <param name="NaturalMortalityImmuneSpikeMultiplier">Risk multiplier applied above the immune (sepsis) spike threshold.</param>
    /// <param name="NaturalMortalityBoneFragilityWeight">Hourly mortality risk per unit of bone fragility below threshold.</param>
    /// <param name="NaturalMortalitySarcopeniaWeight">Hourly mortality risk per unit of sarcopenia.</param>
    /// <param name="NaturalMortalityMaxRiskPerHour">Hard cap on total hourly mortality risk.</param>
    /// <param name="EnergyDriftAwakePerHour">Energy drift per hour while awake.</param>
    /// <param name="EnergyDriftSelfCarePerHour">Energy drift per hour while doing self-care.</param>
    /// <param name="HungerDriftAwakePerHour">Hunger drift per hour while awake.</param>
    /// <param name="HungerDriftSleepPerHour">Hunger drift per hour while asleep (slowed metabolism).</param>
    /// <param name="ThirstDriftAwakePerHour">Thirst drift per hour while awake.</param>
    /// <param name="ThirstDriftSleepPerHour">Thirst drift per hour while asleep.</param>
    /// <param name="ThirstDrinkingGainPerHour">Thirst reduction magnitude per hour while drinking.</param>
    /// <param name="PainSelfCareRecoveryPerHour">Pain reduced per hour of self-care.</param>
    /// <param name="ImmuneDriftAwakePerHour">Immune-load drift per hour while awake.</param>
    /// <param name="ImmuneDriftSelfCarePerHour">Immune-load drift per hour while doing self-care.</param>
    public sealed record PhysiologyConfig(
        double RestingMetabolicRate = 1600,
        double MaxSleepDebtHours = 12,
        bool EnableMenstrualCycle = true,
        int MenstrualCycleBeginsInAge = 9,
        double MenarcheMeanAge = 12.6,
        double MenarcheAgeStdDev = 1.05,
        int LactationFertilityDays = 180,
        double LactationConceptionMultiplier = 0.1,
        double MalePubertyOnsetMeanAge = 11.0,
        double MalePubertyOnsetAgeStdDev = 1.0,
        double MalePubertyDurationYears = 6.0,
        double PrepubertalTestosteroneFraction = 0.04,
        double EnergyRecoveryPerSleepHour = 10.0,
        double PainPassiveRecoveryPerHour = 0.3,
        double PainSleepRecoveryPerHour = 0.5,
        double BaseConceptionChancePerEncounter = 0.03,
        double OvulationConceptionMultiplier = 11.0,
        int PregnancyDiscoveryMinDays = 21,
        int PregnancyTermDays = 280,
        bool EnableNutrition = true,
        double NutritionDecayPerHour = 1.0,
        double CaloriesEatingGainPerHour = 40.0,
        double ProteinEatingGainPerHour = 20.0,
        /// <summary>
        /// Passive hourly iron decay when not eating iron-rich food (0..100 scale).
        /// Reflects obligatory basal iron loss (~1 mg/day in adults) mapped onto the engine's
        /// normalized scale — NOT accelerated or decelerated by sleep/wake state.
        /// </summary>
        /// <remarks>
        /// Source: Green R, Charlton R, Seftel H et al., Am J Med 1968;45(3):336-353,
        /// DOI 10.1016/0002-9343(68)90069-7 (primary study; basal loss 0.9-1.0 mg/day, ~14 ug/kg/day).
        /// </remarks>
        double IronDecayPerHour = 0.05,
        /// <summary>
        /// Default iron gain per hour while eating, used when the consumed
        /// <see cref="NutritionalProfile"/> does not specify <c>IronGain</c>.
        /// </summary>
        double IronEatingGainPerHour = 2.0,
        double InjuryRestRecoveryPerDay = 2.0,
        double InjuryActiveRecoveryPerDay = 0.5,
        double InjuryInfectionImmuneLoadPerDay = 5.0,
        double AllostaticLoadThresholdHunger = 70,
        double AllostaticLoadThresholdThirst = 70,
        double AllostaticLoadThresholdSleepDebt = 5,
        double AllostaticLoadThresholdPain = 50,
        double AllostaticLoadThresholdImmune = 60,
        double AllostaticLoadAccumRatePerHour = 0.15,
        double AllostaticLoadDecayRatePerHour = 0.35,
        /// <summary>
        /// Fraction of <see cref="AllostaticLoadDecayRatePerHour"/> applied during Idle.
        /// Science: passive rest (TV, phone, lying around) has negligible effect on allostatic
        /// load — the nervous system stays stress-adapted even without active demands.
        /// Active recovery (SelfCare) is required for meaningful reduction.
        /// Reference: McEwen 2006; reachlink.com allostatic load review 2026.
        /// Default 0.05.
        /// </summary>
        double AllostaticLoadIdleDecayFactor = 0.05,
        // Kortizol (HPA osa)
        double CortisolDiurnalPeakHour = 8.0,
        double CortisolDiurnalAmplitude = 30.0,
        double CortisolAlloWeight = 0.25,
        double CortisolImmuneWeight = 0.15,
        // Chronotype + circadian phase shift
        double ChronotypeOffsetHours = 0.0,
        double NaturalSleepStartHour = 22.0,
        double CircadianPhaseRecoveryPerHour = 0.08,
        // Recovery Debt
        double RecoveryDebtAccumAlloThreshold = 60.0,
        double RecoveryDebtAccumRatePerHour = 0.2,
        double RecoveryDebtDecayPerSleepHour = 0.15,
        double RecoveryDebtDecayPerSelfCareHour = 0.05,
        // Testosterone (male cycle)
        bool EnableTestosteroneCycle = true,
        double TestosteronePeakHour = 8.0,
        double TestosteroneAlloSuppression = 0.20,
        double TestosteroneSleepDebtPenaltyPerHour = 0.8,
        // Sleep Inertia
        double SleepInertiaMaxHours = 1.5,
        // Social pain (HPA activation on rejection)
        double SocialPainCortisolSpike = 8.0,
        // SAM system (Sympatho-Adrenomedullary — the immediate sympathetic response)
        double AcuteArousalDecayPerHour = 200.0,
        double InjuryAcuteArousalSpike = 40.0,
        double NightmareAcuteArousalSpike = 25.0,
        double StressSpikedAcuteArousalWeight = 0.3,
        // Physical fatigue (muscular — distinct from cognitive SleepDebt)
        double PhysicalFatigueAccumPerWorkHour = 5.0,
        double PhysicalFatigueDecayPerSleepHour = 25.0,
        double PhysicalFatigueDecayPerIdleHour = 5.0,
        double PhysicalFatigueSelfCareDecayBonus = 8.0,
        // Glycemic state
        double BloodGlucoseEatingGain = 50.0,
        double BloodGlucoseBaseDecayPerHour = 3.0,
        double BloodGlucoseDipDecayBonus = 8.0,
        double BloodGlucoseDipStartHours = 1.0,
        double BloodGlucoseDipEndHours = 2.0,
        // Hypocortisolism paradox (HPA downregulation under extreme AlloLoad)
        double HypocortisolismAlloThreshold = 75.0,
        double HypocortisolismDeclineRate = 0.1,
        // Social support as a cortisol buffer (Eisenberger 2007)
        double SocialSupportCortisolBuffer = 6.0,
        double SocialSupportClosenessThreshold = 50.0,
        // Chronic social isolation → cortisol (Cacioppo 2015)
        double SocialIsolationCortisolThreshold = 80.0,
        double SocialIsolationCortisolRatePerHour = 0.8,
        // Chronic pain (Dantzer 2008)
        double ChronicPainAccumThreshold = 30.0,
        double ChronicPainDecayFactor = 0.5,
        // Circadian body temperature (Waterhouse et al. 2005)
        double CircadianTempAmplitude = 0.3,
        double CircadianTempPeakHour = 17.0,
        // Age effects
        int MenopauseAge = 50,
        int FertilityDeclineStartAge = 27,
        double FertilityDeclinePerYear = 0.05,
        double AgingEnergyRecoveryPenaltyStart = 40,
        double AgingEnergyRecoveryPenaltyPerYear = 0.005,
        double AgingImmuneBaselineStart = 60,
        double AgingImmuneBaselinePerYear = 0.2,
        double AgingTestosteronePenaltyStart = 25,
        double AgingTestosteronePenaltyPerYear = 0.8,
        // Altitude — hypoxie a AMS
        double AltitudeHypoxiaThreshold = 2000.0,
        double AltitudeAMSThreshold = 4000.0,
        double AltitudeEnergyDecayBonusPerKm = 0.3,
        double AltitudeAMSPainPerHour = 2.0,
        // Physical aging — hair, wrinkles, muscle mass
        double HairGrowthCmPerHour = 0.00175,
        double HairGreyingAgeStart = 30.0,
        double HairGreyingRatePerYear = 0.02,
        double HairGreyingCortisolBoost = 0.0001,
        double HairLossAgeStartMale = 25.0,
        double HairLossRatePerYearMale = 0.005,
        double HairLossStressThreshold = 70.0,
        double HairLossStressRate = 0.0005,
        double HairLossPostpartumAmount = 0.15,
        double HairDensityRecoveryPerHour = 0.00002,
        double WrinklingAgeStart = 25.0,
        double WrinklingRatePerYear = 0.5,
        double WrinklingCortisolBoost = 0.001,
        double SarcopeniaAgeStart = 30.0,
        double SarcopeniaRatePerYear = 0.005,
        double SarcopeniaMuscleMin = 0.3,
        // Bone density + osteoporosis
        double BoneDensityDeclineAgeStart = 30.0,
        double BoneDensityDeclinePerYear = 0.005,
        double BoneDensityMenopauseMultiplier = 2.5,
        double BoneFragilityInjuryMultiplier = 0.5,
        // Sleep and age
        double AgeSleepQualityThreshold = 50.0,
        double AgeSleepQualityPenaltyPerYear = 0.008,
        // Sunlight — vitamin D restoration
        /// <summary>
        /// Passive hourly Vitamin D decay when not receiving outdoor sun exposure (0..100 scale).
        /// Deliberately set to a fraction of <see cref="IronDecayPerHour"/>, reflecting Vitamin D's
        /// much longer serum half-life relative to iron's turnover dynamics.
        /// </summary>
        /// <remarks>
        /// Half-life basis: 25(OH)D3 half-life ~15.1 days.
        /// Source: Jones KS et al., J Clin Endocrinol Metab 2014;99(9):3373-3381,
        /// DOI 10.1210/jc.2014-1714 (primary study).
        /// Ratio to IronDecayPerHour (0.05) is a design-tuning choice within the literature-supported
        /// 3-5x range, not a directly measured constant.
        /// </remarks>
        double VitaminDDecayPerHour = 0.015,
        /// <summary>
        /// Minimum <c>IrradianceFactor</c> from <see cref="CelestialContext"/> at which
        /// vitamin D is restored (below this value the radiation is insufficient for skin synthesis).
        /// </summary>
        double VitaminDSunThreshold = 0.3,
        /// <summary>
        /// Vitamin D restoration rate (0..100) per hour per unit of <c>IrradianceFactor</c>
        /// while outdoors (SurfaceKind.Public or Social).
        /// </summary>
        double VitaminDRestorationPerHourPerIrradiance = 4.0,
        /// <summary>
        /// Maximum vitamin D restoration per hour regardless of irradiance level.
        /// Guards against unrealistic values at very high <c>IrradianceFactor</c>.
        /// </summary>
        double VitaminDMaxOutdoorRestorationPerHour = 6.0,
        // ── Natural mortality ─────────────────────────────────────────────────────
        // All hourly-risk values are calibrated against a 9360-hour game year
        // (VIWorld calendar: 10 months × 36 days × 26 hours). Annual probability of
        // a contributor with hourly risk r is 1 − (1 − r)^9360.
        double MaxLifespanYears = 110.0,
        /// <summary>
        /// Age at which the Gompertz mortality curve begins to contribute.
        /// </summary>
        double NaturalMortalityGompertzStart = 35.0,
        /// <summary>
        /// Steepness of the age-mortality exponential. 0.085 ≈ risk doubling every ~8 years (human-like).
        /// </summary>
        double NaturalMortalityGompertzScale = 0.085,
        /// <summary>
        /// Hourly mortality risk at <see cref="NaturalMortalityGompertzStart"/>.
        /// 1.3e-7/h ≈ 0.12 %/yr at the start age, rising to ~1 %/yr at 60 and ~5 %/yr at 80.
        /// </summary>
        double NaturalMortalityAgeBaseline = 1.3e-7,
        /// <summary>AllostaticLoad point above which it contributes to mortality (chronic HPA burden).</summary>
        double NaturalMortalityAlloThreshold = 80.0,
        double NaturalMortalityAlloWeight = 1.0e-6,    // AllostaticLoad contribution per point above threshold
        /// <summary>AllostaticLoad point above which an acute-decompensation spike multiplier applies.</summary>
        double NaturalMortalityAlloSpikeThreshold = 90.0,
        double NaturalMortalityAlloSpikeMultiplier = 10.0,
        /// <summary>ImmuneLoad point above which it contributes to mortality (systemic infection).</summary>
        double NaturalMortalityImmuneThreshold = 75.0,
        double NaturalMortalityImmuneWeight = 4.0e-6,  // ImmuneLoad contribution per point above threshold
        /// <summary>ImmuneLoad point above which an acute-sepsis spike multiplier applies.</summary>
        double NaturalMortalityImmuneSpikeThreshold = 90.0,
        double NaturalMortalityImmuneSpikeMultiplier = 8.0,
        /// <summary>Thirst score treated as lethal by the behaviour layer (EmergencyNeeds, kept equal to <c>Behavior:LethalNeedLevel</c> by a test); the death hazard itself starts at <see cref="DehydrationLethalBodyMassPercent"/> of body mass.</summary>
        double NaturalMortalityDehydrationThreshold = 95.0,
        /// <summary>Hourly risk from terminal thirst. 0.008/h → median death ~3.5 days.</summary>
        double NaturalMortalityDehydrationRisk = 0.008,
        /// <summary>Energy level at or below which exhaustion mortality can apply.</summary>
        double NaturalMortalityExhaustionEnergyMax = 5.0,
        /// <summary>Sleep-debt hours at or above which exhaustion mortality can apply.</summary>
        double NaturalMortalityExhaustionSleepDebtMin = 9.0,
        /// <summary>Hourly risk from extreme energy depletion with sustained sleep debt.</summary>
        double NaturalMortalityExhaustionRisk = 0.001,
        /// <summary>BoneDensity (0..1) below which fragility-fracture mortality applies.</summary>
        double NaturalMortalityBoneFragilityThreshold = 0.25,
        double NaturalMortalityBoneFragilityWeight = 0.0002,
        double NaturalMortalitySarcopeniaWeight = 0.0001,
        double NaturalMortalityMaxRiskPerHour = 0.01,
        // ── Object affordance application ─────────────────────────────────────────
        /// <summary>Energy one hunger point stands for, in kcal: a day of about 2800 kcal over the 120 points hunger rises in a 26-hour day. Pick, derived from the drift rates.</summary>
        double KcalPerHungerPoint = 23.0,

        /// <summary>
        /// Maximum thirst reduction applied by a single <c>UseInPlace</c> object interaction
        /// at full satisfaction (1.0).
        /// </summary>
        double AffordanceThirstMaxDelta = 20.0, // hard cap on hourly risk

        // ── Baseline action-driven drift (abstract [0..100] scale, not physical units) ──
        // Gameplay tuning knobs, not literature-derived constants. They live in config
        // (like every other rate in this engine) so the awake/sleep/consume rates stay
        // in one place and can be tuned per-scenario without recompiling.
        double EnergyDriftAwakePerHour = -2.0,
        double EnergyDriftSelfCarePerHour = -0.5,
        double HungerDriftAwakePerHour = 6.0,
        /// <summary>Hunger drift per hour asleep: the awake rate scaled by the sleep MET against the waking MET (6 x 0.95 / 2.0 = 2.85), so hunger follows the energy spent asleep.</summary>
        double HungerDriftSleepPerHour = 2.85,
        double ThirstDriftAwakePerHour = 5.0, // 5/h: about 7-8 drinks a day at 50/h per 15-minute drink (own estimate from ~2 L/day fluid intake)
        double ThirstDriftSleepPerHour = 2.0,
        double ThirstDrinkingGainPerHour = 50.0, // magnitude; negated in ComputeDrift
        double PainSelfCareRecoveryPerHour = 10.0,
        double ImmuneDriftAwakePerHour = -0.3,
        double ImmuneDriftSelfCarePerHour = -0.5,
        // ── Borbély 2-process sleep model ──────────────────────────────────────────
        /// <summary>Process S buildup time constant (Earth hours) while awake — saturating exponential. Multiplied by <c>WorldTimeSpec.BodyClockScale</c> (day length / 24 when the body clock follows the day). Source: Daan, Beersma &amp; Borbély 1984.</summary>
        double ProcessSBuildupTimeConstantHours = 18.2,
        /// <summary>Process S decay time constant (Earth hours) while asleep; scaled like the buildup constant. Source: Daan, Beersma &amp; Borbély 1984 (from the decline of EEG slow-wave activity).</summary>
        double ProcessSDecayTimeConstantHours = 4.2,
        /// <summary>Upper asymptote (ceiling) of Process S, normalized. Default 1.0.</summary>
        double ProcessSUpperAsymptote = 1.0,
        /// <summary>Lower asymptote of Process S after a long sleep, normalized. Default 0.0.</summary>
        double ProcessSLowerAsymptote = 0.0,
        /// <summary>Highest value of the circadian sleep-onset threshold H(t) (late afternoon/evening, hardest to fall asleep). Default 0.79 = 0.67 + 0.12. Source: Daan, Beersma &amp; Borbély 1984 (H0+ ≈ 0.67, circadian amplitude a ≈ 0.12), as restated in Borbély et al. 2016 and Skeldon et al.</summary>
        double ProcessCUpperThreshold = 0.79,
        /// <summary>Lowest value of the circadian sleep-onset threshold H(t) (circadian night, easiest to fall asleep). Default 0.55 = 0.67 − 0.12. Same source.</summary>
        double ProcessCLowerThreshold = 0.55,
        /// <summary>Hour of day (24-hour clock) at which the sleep-onset threshold H(t) peaks. Default 16.0 = 12 h after the circadian minimum at 04:00 (Borbély et al. 2016 place the minimum at 04:00-06:00); the evening wake maintenance zone (Lavie 1986) lies on its falling flank.</summary>
        double ProcessCPeakHour = 16.0,
        // ── Van Dongen cognitive deficit (dose-response, separate accumulator from S) ──
        /// <summary>Behavioural cognitive deficit accrued per awake hour (base rate; modulated up when Process S is high). Source: Van Dongen et al. 2003.</summary>
        double CognitiveDeficitAccumPerHour = 0.012,
        /// <summary>Behavioural cognitive deficit recovered per hour of sleep. Calibrated so 6 h restriction grows the deficit while 8 h clears it. Source: Van Dongen et al. 2003.</summary>
        double CognitiveDeficitRecoveryPerSleepHour = 0.028,
        /// <summary>Process S level above which the awake cognitive-deficit accrual is amplified (chronic restriction). Source: Van Dongen et al. 2003.</summary>
        double CognitiveDeficitRestrictionThreshold = 0.55,
        /// <summary>Process S level above which <c>SleepDebtHours</c> accrues. <c>null</c> (default) derives it from the world's day length as the steady-state evening level of a normal waking/sleeping cycle (see <see cref="SleepRegulationCalculator.DebtFreeLevel"/>), so a normal day carries no debt on any planet; chronic restriction is tracked by the cognitive deficit.</summary>
        double? ProcessSDebtFreeLevel = null,
        /// <summary>Mean of the circadian spontaneous-waking threshold L(t) = this + a·C(t); sleep ends when Process S decays to it. Default 0.17. Source: Daan, Beersma &amp; Borbély 1984 (H0− ≈ 0.17); reproduces the ≈ 8 h normal sleep and the only ≈ +1 h of sleep after 40 h awake (Åkerstedt &amp; Gillberg 1986).</summary>
        double ProcessCWakeThresholdMean = 0.17,
        /// <summary>Metabolic equivalents of ploughing by hand (digging with a spade): 6; the Compendium of Physical Activities lists digging and spading at 4.8 (moderate) to 7.3 (vigorous), adults digging 6.3 +/- 1.2 in a Korean garden study (secondary). 1 MET is quiet seated rest; the heat model reads it directly, hunger and energy read it relative to <see cref="AwakeBaselineMet"/>.</summary>
        double PloughMet = 6.0,
        /// <summary>Sowing by hand: 4; the range found is 3.3 (planting seedlings, Compendium for older adults) to 5.0 (sowing seeds, garden study); the point is a pick.</summary>
        double SowMet = 4.0,
        /// <summary>Reaping with a sickle: 5; harvesting 3.5-5.4 in an adult garden study and 4.8 in another, weeding and hoeing 5.0 in the Compendium; a sickle is not listed, the point is a pick.</summary>
        double ReapMet = 5.0,
        /// <summary>Threshing with a flail: 6; no source found for a flail, taken as vigorous as spading (pick).</summary>
        double ThreshMet = 6.0,
        /// <summary>Mean MET of an ordinary waking day, to which the awake hunger and energy rates belong: 2; a moderately active lifestyle has a physical activity level of 1.70-1.99 (FAO/WHO/UNU 2004 classes), which with 8 h of sleep at about 0.95 MET gives about 2.0 for the waking hours.</summary>
        double AwakeBaselineMet = 2.0,
        /// <summary>Air temperature (°C) above which work and rest produce extra heat to shed. Estimate (thermoneutral zone of a clothed person, about 25).</summary>
        double HeatComfortCelsius = 25.0,
        /// <summary>Heat to shed (in units of resting production) added per °C above the comfort point: dry loss falls to zero at skin temperature, so 1 / (35 - 25) = 0.1. Derived from the heat balance with a skin temperature of 35 °C (my assumption).</summary>
        double HeatLoadPerDegreeAboveComfort = 0.1,
        /// <summary>Sweat in litres per hour per unit of heat production above rest; 0.175 keeps ploughing at 20 °C at the old thirst rate (5 points/h = 0.175 L/h). Estimate.</summary>
        double SweatLitresPerHourPerLoadUnit = 0.175,
        /// <summary>Highest sweat rate, litres per hour; the literature gives above 1 and up to 1.5-2 L/h (PHS/ISO 7933 review). Source range, value a pick.</summary>
        double SweatMaxLitresPerHour = 1.5,
        /// <summary>Litres of water one thirst point stands for; 80 points a day is about 2.5-3 L. Pick.</summary>
        double LitresPerThirstPoint = 0.035,
        /// <summary>Thirst from which dehydration begins to weaken the cooling of sweat. Estimate.</summary>
        double SweatFailThirstStart = 60.0,
        /// <summary>Thirst at which sweat no longer cools. Estimate.</summary>
        double SweatFailThirstEnd = 100.0,
        /// <summary>Time constant in hours with which stored heat follows its target. Estimate.</summary>
        double HeatLoadTimeConstantHours = 1.0,
        /// <summary>Highest stored heat in °C. Design cap.</summary>
        double HeatLoadMax = 8.0,
        /// <summary>Core temperature excess (°C over baseline, body temperature delta plus stored heat) from which heatstroke can kill; heatstroke is defined at about 40-40.5 °C core (about 3 over 37). Source, value a pick.</summary>
        double HeatstrokeOnsetC = 3.0,
        /// <summary>Core temperature excess at which the heatstroke risk is at its maximum. Estimate.</summary>
        double HeatstrokeFullC = 4.5,
        /// <summary>Heatstroke death risk per hour at full excess; exceeds the general mortality cap of 0.01. Estimate.</summary>
        double HeatstrokeMaxRiskPerHour = 0.05,
        /// <summary>Relative rise of the heatstroke risk per year of age over 50. Estimate.</summary>
        double HeatstrokeAgeRiskPerYearOver50 = 0.03,
        /// <summary>Heat production of a sleeper relative to resting awake; 0.7 met against 1.0 (ASHRAE 55 table, third-party copy; low-medium confidence). With the air term it starts sweating at about 28 °C, near the 29.5 °C top of the sleeper's thermoneutral zone (Togo 2007).</summary>
        double SleepActivityFactor = 0.7,
        /// <summary>Water lost per hour awake by a body that cannot drink and conserves: urine at its minimum plus insensible loss minus metabolic water, about 1.1 L/day (physiology texts, secondary sources).</summary>
        double WaterObligatoryLossLitresPerHour = 0.046,
        /// <summary>The same asleep. Pick.</summary>
        double WaterObligatoryLossSleepLitresPerHour = 0.04,
        /// <summary>Water deficit (L) from which the kidneys begin to conserve; 1.75 L is thirst 50, the usual moment to drink, so an ordinary day is unchanged. Pick.</summary>
        double WaterConservationStartLitres = 1.75,
        /// <summary>Water deficit (L) at which conservation is complete (loss = obligatory only); 3.3 L is thirst 95. Pick.</summary>
        double WaterConservationFullLitres = 3.3,
        /// <summary>Body mass in kg used for the share-of-body-mass thresholds; 70 until a per-character mass reaches Physiology. Pick.</summary>
        double BodyMassKg = 70.0,
        /// <summary>Water deficit as percent of body mass at which death becomes possible; about 10 percent is life threatening (Adolph 1947, from a secondary quotation), 5 percent is the work limit for 95 percent of workers. Replaces the thirst-95 hazard onset.</summary>
        double DehydrationLethalBodyMassPercent = 10.0,
        /// <summary>Body-mass loss in percent at which thirst begins and a person starts to drink: about 2 percent, the osmotic threshold of a roughly 2 percent rise in plasma osmolality (about 6 mmol/kg), from reviews (secondary). At 70 kg and 0.035 L per point it is thirst 40, which <c>BehaviorConfig.DrinkStartThirst</c> equals (a test keeps them equal).</summary>
        double ThirstOnsetBodyMassPercent = 2.0,
        /// <summary>Litres per hour the stomach passes on to the body (and so into the blood): gastric emptying of water reaches about 15-20 mL/min, about 1 L/h (Gatorade Sports Science Institute review of gastric emptying, secondary). What is drunk relieves thirst at once but lowers the deficit only as fast as this.</summary>
        double WaterGastricEmptyingLitresPerHour = 1.0,
        /// <summary>Energy density of body fat in kcal/kg: 39.5 MJ/kg (Hall 2008, Int J Obes 32:573, doi:10.1038/sj.ijo.0803720).</summary>
        double FatEnergyKcalPerKg = 9441.0,
        /// <summary>Energy density of a fat-free mass change in kcal/kg: 7.6 MJ/kg (Hall 2008), not that of lean tissue as a whole.</summary>
        double LeanChangeEnergyKcalPerKg = 1816.0,
        /// <summary>Forbes constant in kg: fat-free mass changes by this over fat mass for each unit of fat lost (FFM = 10.4 ln FM + 14.2, fitted in women of similar stature; Hall 2007, Br J Nutr 97:1059). Used for both sexes, a pick.</summary>
        double ForbesConstantKg = 10.4,
        /// <summary>Fat mass in kg below which fat is no longer burned and a deficit comes from fat-free mass alone. Pick.</summary>
        double MinFatKg = 1.0,
        /// <summary>Fat-free mass in kg below which the model no longer lets it fall. Pick.</summary>
        double MinLeanKg = 10.0,
        /// <summary>Energy cost of sleep in MET (resting rate = 1); a little under rest. Pick.</summary>
        double SleepEnergyFactor = 0.95,
        /// <summary>Largest fall of the expenditure beyond what the lost mass explains, reached when all fat is gone: direction after Dulloo and Jacquet 1998 (Am J Clin Nutr 68:599), magnitude fitted to the Minnesota resting energy expenditure (1608 to 994 kcal/day, Hargrove 2008, doi:10.1186/1476-5918-7-16; one study of lean young men).</summary>
        double StarvationBmrAdaptationMax = 0.45,
        /// <summary>Largest cut of the energy cost above rest (MET minus 1) when all fat is gone; the Minnesota activity ratio fell from 2.17 to 1.52 under mandated activity (Hargrove 2008, doi:10.1186/1476-5918-7-16) and spontaneous activity fell 45 percent in Biosphere 2 (Weyer 2000, doi:10.1093/ajcn/72.4.946); a conservative pick between these and the mild falls of CALERIE.</summary>
        double StarvationActivityReductionMax = 0.5,
        /// <summary>Length of exclusive nursing in world days; pick (complementary foods start at about 6 months in the historical samples of Dupras 2001, doi:10.1002/ajpa.1075, and Tsutaya 2014, doi:10.1002/ajpa.22454).</summary>
        double NursingDays = 180.0,
        /// <summary>Energy of the milk a mother gives per 24 real hours, in kcal: 2.02 MJ per day at 3 months of exclusive breastfeeding (Butte, Wong and Hopkinson 2001, doi:10.1093/jn/131.1.53); the same value is used from birth to the end of nursing (simplification).</summary>
        double MilkKcalPerDay = 483.0,
        /// <summary>Millilitres of milk per kcal of it: 818 g/day taken at 3 months (Dewey 1991, PMID 2034486) over 483 kcal/day (Butte 2001); two cohorts, so a pick, and all of the milk counts as water (about 13 percent too much, harmless while intake far exceeds loss).</summary>
        double MilkMlPerKcal = 1.69,
        /// <summary>Total energy a child needs per 24 real hours at <see cref="ToddlerEnergyDays"/>, kcal: 4.15 MJ per day at 24 months (Butte 2000, doi:10.1093/ajcn/72.6.1558, PMID 11101486); the need rises linearly from the milk of nursing, a pick, and stays there to the end of the protected age (the growth model is not built).</summary>
        double ToddlerEnergyKcalPerDay = 992.0,
        /// <summary>Age in world days at which a child needs <see cref="ToddlerEnergyKcalPerDay"/>; 24 months of Butte 2000 as 730 days.</summary>
        double ToddlerEnergyDays = 730.0,
        /// <summary>Energy of the milk a toddler still takes per 24 real hours at <see cref="ToddlerMilkAnchorDays"/>, kcal: 328 of 1029 kcal per day at a mean of 13.9 months in rural Kenya (Onyango 2002, PMID 12075365); one cohort.</summary>
        double ToddlerMilkKcalAtAnchor = 328.0,
        /// <summary>Age in world days of <see cref="ToddlerMilkKcalAtAnchor"/>: 13.9 months of Onyango 2002 as 423 days; the milk falls linearly from nursing to here and stays there until the child's weaning age (pick: no source for a still-breastfed child after 23 months; Dewey and Brown 2003 give 346 kcal/day at 12 to 23 months).</summary>
        double ToddlerMilkAnchorDays = 423.0,
        /// <summary>Mean weaning age in months: breastfeeding lasts 29.0 +/- 10.0 months over 113 pre-industrial populations (Sellen 2001, doi:10.1093/jn/131.10.2707); each child draws its own age once.</summary>
        double WeaningMeanMonths = 29.0,
        /// <summary>Standard deviation of the weaning age in months (Sellen 2001, doi:10.1093/jn/131.10.2707).</summary>
        double WeaningSdMonths = 10.0,
        /// <summary>Earliest weaning age in months; clamp of the drawn age (pick).</summary>
        double WeaningMinMonths = 12.0,
        /// <summary>Latest weaning age in months; clamp of the drawn age (pick).</summary>
        double WeaningMaxMonths = 48.0,
        /// <summary>Days over which the milk falls linearly to zero after the weaning age (pick).</summary>
        double WeaningTaperDays = 30.0,
        /// <summary>Standard deviation of the per-child spurt velocity gamma of the SITAR growth model (model form Cole, Donaldson and Ben-Shlomo 2010, doi:10.1093/ije/dyq115; the value is a pick, the paper gives no population SD for this model); the child's gamma is drawn once from N(0, SD) and clamped to two SD.</summary>
        double SpurtVelocitySd = 0.10,
        /// <summary>Age in world years about which the age axis of a girl is stretched or compressed by her spurt velocity; pick, near the mean age at peak height velocity of 12.1 years (Granados 2015, doi:10.4274/jcrpe.2007).</summary>
        double SpurtCentreGirlsYears = 12.0,
        /// <summary>Age in world years about which the age axis of a boy is stretched or compressed by his spurt velocity; pick, near the mean age at peak height velocity of 13.7 years (Granados 2015, doi:10.4274/jcrpe.2007).</summary>
        double SpurtCentreBoysYears = 14.0,
        /// <summary>Height z-score lost per world year in which all of the energy a child asks for is missing, in the first <see cref="GrowthDeficitWindowYears"/>; pick (no source gives the effect size), set so that a constant 25 percent unmet energy over 2 years costs 1.0 z; the window follows Victora 2010, doi:10.1542/peds.2009-1519.</summary>
        double GrowthDeficitZPerUnmetYear = 2.0,
        /// <summary>Age in world years up to which an unmet energy request slows linear growth (length-for-age z falls from birth to 24 months and not after; Victora 2010, doi:10.1542/peds.2009-1519).</summary>
        double GrowthDeficitWindowYears = 2.0,
        /// <summary>Share of the accumulated growth deficit that stays in the child's height z for good; pick, 1.0 means no catch-up (Victora 2010 finds no recovery after 24 months), 0 switches the effect off.</summary>
        double GrowthDeficitPersistence = 1.0,
        /// <summary>Thirst (0 to 100) from which a toddler asks its caregiver for water; pick.</summary>
        double ToddlerAsksForWaterThirst = 10.0,
        /// <summary>Age in years up to which a child is fully cared for (variant A, abstract food and water from its caregiver; no reserve, no hunger, no starvation death) and after which it is run through the adult energy reserve; a pick, to be replaced by a falling share once children act for themselves.</summary>
        double ChildDependencyYears = 12.0,
        /// <summary>Length of the neonatal period in world days.</summary>
        double InfantNeonatalDays = 28.0,
        /// <summary>Share of live births that die in the neonatal period: 51.1 per 1000 among the Tsimane (Gurven 2012, doi:10.1016/j.socscimed.2012.09.030); the rest of the first-year deaths follow from <see cref="InfantFirstYearDeathFraction"/>.</summary>
        double InfantNeonatalDeathFraction = 0.051,
        /// <summary>Share of live births that die before the first birthday: about 27 percent for the environment of evolutionary adaptation (hunter-gatherers 26.8, historical populations 26.9; Volk and Atkinson 2013, doi:10.1016/j.evolhumbehav.2012.11.007; owner decision 2026-12-19). The post-neonatal hazard is solved from it and the neonatal share.</summary>
        double InfantFirstYearDeathFraction = 0.27,
        /// <summary>Share of live births that die before <see cref="ChildMortalityEndYears"/>: about 47.5 percent (hunter-gatherers 48.8, historical populations 46.2; Volk and Atkinson 2013, doi:10.1016/j.evolhumbehav.2012.11.007; owner decision 2026-12-19).</summary>
        double ChildDeathFractionToEnd = 0.475,
        /// <summary>Age in world years at which the baseline child mortality ends and the generic natural mortality takes over; the age of the pooled 47.5 percent (Volk and Atkinson 2013).</summary>
        double ChildMortalityEndYears = 15.0,
        /// <summary>Age in world years up to which the hazard of 1 to 15 years is the higher level; pick (the data give only the cumulative share, the hazard falls with age).</summary>
        double ChildMortalityEarlyYears = 5.0,
        /// <summary>Ratio of the hazard from 1 year to <see cref="ChildMortalityEarlyYears"/> to the hazard after it; pick (the two levels are solved from the cumulative target).</summary>
        double ChildMortalityEarlyHazardRatio = 2.0,
        /// <summary>Mortality rate ratio of an infant whose mother has died, applied while it should be nursed: 4.16 in rural Guinea-Bissau (Masmas 2004, PMID 14989448; 2.32 in town); the excess falls mostly on children under 2 years.</summary>
        double OrphanedInfantMortalityRatio = 4.16,
        /// <summary>Age in world years at which the orphan ratio has fallen to 1; pick: the ratio falls linearly from its nursing value, the effect of a mother's death being strongest in early childhood while other kin take over care after about 2 years (Sear and Mace 2008, doi:10.1016/j.evolhumbehav.2007.10.001).</summary>
        double OrphanedMortalityEndYears = 5.0,
        /// <summary>Extra energy a pregnant woman needs per 24 real hours in the second trimester (energy expenditure plus deposition), kcal: 350 for normal-BMI women (Butte, Wong, Treuth et al. 2004, doi:10.1093/ajcn/79.6.1078; the first trimester is negligible); the reserve pays it less the fat she deposits (<c>GestationalBody.FatGainKg</c>).</summary>
        double PregnancySecondTrimesterKcalPerDay = 350.0,
        /// <summary>Extra energy a pregnant woman needs per 24 real hours in the third trimester, kcal: 500 for normal-BMI women (Butte 2004, doi:10.1093/ajcn/79.6.1078).</summary>
        double PregnancyThirdTrimesterKcalPerDay = 500.0,
        /// <summary>Height in cm used when the context does not give one. Pick.</summary>
        double ReferenceHeightCm = 170.0,
        /// <summary>Body-fat fraction used when the context does not give one. Pick.</summary>
        double ReferenceBodyFatFraction = 0.20,
        /// <summary>Energy the gut absorbs per hour from what has been eaten, kcal; a mixed meal empties over a few hours. Pick.</summary>
        double EnergyAbsorptionKcalPerHour = 400.0,
        /// <summary>Energy in the stomach and gut (eaten, not yet absorbed) above which fullness holds the hunger score where it is, so no more is eaten; about a litre and a half of mixed food. Pick.</summary>
        double StomachCapacityKcal = 1500.0,
        /// <summary>Energy of a portion of food whose catalog entry gives no kcal per 100 g, until it is sourced. Pick.</summary>
        double UnsourcedPortionKcal = 400.0,
        /// <summary>BMI at which starvation is lethal in men (Henry 1990, about 13, from secondary summaries).</summary>
        double StarvationLethalBmiMale = 13.0,
        /// <summary>BMI at which starvation is lethal in women (Henry 1990, about 11, from secondary summaries).</summary>
        double StarvationLethalBmiFemale = 11.0,
        /// <summary>BMI units above the lethal BMI at which the starvation risk starts to rise. Pick.</summary>
        double StarvationOnsetBmiMargin = 3.0,
        /// <summary>Hourly death risk at the lethal BMI; a man fasting from a normal body reaches it after about two months. Pick.</summary>
        double StarvationMaxRiskPerHour = 0.002,
        /// <summary>BMI below which a body keeps a hunger floor (the WHO underweight limit, 18.5).</summary>
        double HungerFloorBmi = 18.5,
        /// <summary>Hunger score kept at the lethal BMI, rising linearly from zero at <see cref="HungerFloorBmi"/>; below the sleep block and the emergency level. Pick.</summary>
        double HungerFloorMax = 50.0,
        /// <summary>Extra hunger, in kcal per day, for each kg of fat below the reference (Polidori et al. 2016, doi:10.1002/oby.21653: about 100 kcal/day per kg of weight lost; applied to fat and mirrored for a surplus, both picks).</summary>
        double AppetiteFeedbackKcalPerDayPerKg = 100.0,
        /// <summary>Time constant in world years of the defended fat rising towards a higher actual fat; shorter than the fall because the upper defence is weak (dual intervention point, Speakman 2018, doi:10.1242/jeb.167254). Pick.</summary>
        double SetPointRiseYears = 2.0,
        /// <summary>Time constant in world years of the defended fat falling towards a lower actual fat; longer because the lower defence is strong (Speakman 2018; Fothergill 2016, doi:10.1002/oby.21538, regain after loss). Pick.</summary>
        double SetPointFallYears = 4.0,
        /// <summary>Skeletal muscle as a share of the fat-free mass of a young adult man at BMI 25: 0.487 from the Kiel MRI reference body (Müller et al. 2022, doi:10.3390/nu14071526, Table 1, ratio computed here). Links sarcopenia to the fat-free store.</summary>
        double MuscleShareOfLeanMale = 0.49,
        /// <summary>The same share for a young adult woman at BMI 25: 0.452 (Müller et al. 2022).</summary>
        double MuscleShareOfLeanFemale = 0.45)
    {
        /// <summary>
        /// This configuration for a body of the given mass; <see cref="BodyMassKg"/> is the reference mass the litre settings were written for. Water amounts that are a share of the body
        /// (a thirst point, the obligatory loss, the levels where the kidneys conserve, the lethal deficit) scale with the mass, so a thirst score means the same share of the body for everyone;
        /// sweat scales with the body surface, about the mass to the power 2/3 (geometry), which makes a light person sweat more per point of thirst. Call it on the base configuration only.
        /// </summary>
        public PhysiologyConfig ForBody(double bodyMassKg)
        {
            var scale = bodyMassKg / BodyMassKg;
            if (!(scale > 0.0) || Math.Abs(scale - 1.0) < 1e-9)
                return this;

            var surface = Math.Pow(scale, 2.0 / 3.0);
            return this with
            {
                BodyMassKg = bodyMassKg,
                LitresPerThirstPoint = LitresPerThirstPoint * scale,
                WaterObligatoryLossLitresPerHour = WaterObligatoryLossLitresPerHour * scale,
                WaterObligatoryLossSleepLitresPerHour = WaterObligatoryLossSleepLitresPerHour * scale,
                WaterConservationStartLitres = WaterConservationStartLitres * scale,
                WaterConservationFullLitres = WaterConservationFullLitres * scale,
                SweatLitresPerHourPerLoadUnit = SweatLitresPerHourPerLoadUnit * surface,
                SweatMaxLitresPerHour = SweatMaxLitresPerHour * surface,
            };
        }

        /// <summary>Parameterless constructor — all fields use their defaults.</summary>
        public PhysiologyConfig() : this(
            // ── Core metabolism ───────────────────────────────────────────────────────
            RestingMetabolicRate: 1600,
            MaxSleepDebtHours: 12,
            EnableMenstrualCycle: true,
            MenstrualCycleBeginsInAge: 9,
            MenarcheMeanAge: 12.6,
            MenarcheAgeStdDev: 1.05,
            LactationFertilityDays: 180,
            LactationConceptionMultiplier: 0.1,
            MalePubertyOnsetMeanAge: 11.0,
            MalePubertyOnsetAgeStdDev: 1.0,
            MalePubertyDurationYears: 6.0,
            PrepubertalTestosteroneFraction: 0.04,
            EnergyRecoveryPerSleepHour: 10.0,
            PainPassiveRecoveryPerHour: 0.3,
            PainSleepRecoveryPerHour: 0.5,
            // ── Conception & pregnancy ────────────────────────────────────────────────
            BaseConceptionChancePerEncounter: 0.03,
            OvulationConceptionMultiplier: 11.0,
            PregnancyDiscoveryMinDays: 21,
            PregnancyTermDays: 280,
            // ── Nutrition ─────────────────────────────────────────────────────────────
            EnableNutrition: true,
            NutritionDecayPerHour: 1.0,
            CaloriesEatingGainPerHour: 40.0,
            ProteinEatingGainPerHour: 20.0,
            IronDecayPerHour: 0.05,
            IronEatingGainPerHour: 2.0,
            // ── Injury ────────────────────────────────────────────────────────────────
            InjuryRestRecoveryPerDay: 2.0,
            InjuryActiveRecoveryPerDay: 0.5,
            InjuryInfectionImmuneLoadPerDay: 5.0,
            // ── Allostatic load ───────────────────────────────────────────────────────
            AllostaticLoadThresholdHunger: 70,
            AllostaticLoadThresholdThirst: 70,
            AllostaticLoadThresholdSleepDebt: 5,    // derived debt reaches 5 h only after ~27 h awake (an all-nighter is not enough)
            AllostaticLoadThresholdPain: 50,
            AllostaticLoadThresholdImmune: 60,
            AllostaticLoadAccumRatePerHour: 0.15, // CHANGED: 0.5 → 0.15 (slower accumulation)
            AllostaticLoadDecayRatePerHour: 0.35, // CHANGED: 0.1 → 0.35 (meaningful recovery)
            AllostaticLoadIdleDecayFactor: 0.05, // NEW: passive rest has negligible recovery (McEwen 2006)
                                                 // ── Cortisol (HPA axis) ───────────────────────────────────────────────────
            CortisolDiurnalPeakHour: 8.0,
            CortisolDiurnalAmplitude: 30.0,
            CortisolAlloWeight: 0.25,
            CortisolImmuneWeight: 0.15,
            HypocortisolismAlloThreshold: 75.0,
            HypocortisolismDeclineRate: 0.1,
            SocialSupportCortisolBuffer: 6.0,
            SocialSupportClosenessThreshold: 50.0,
            SocialIsolationCortisolThreshold: 80.0,
            SocialIsolationCortisolRatePerHour: 0.8,
            // ── Circadian rhythm ─────────────────────────────────────────────────────
            ChronotypeOffsetHours: 0.0,
            NaturalSleepStartHour: 22.0,
            CircadianPhaseRecoveryPerHour: 0.08,
            CircadianTempAmplitude: 0.3,
            CircadianTempPeakHour: 17.0,
            // ── Recovery debt ─────────────────────────────────────────────────────────
            RecoveryDebtAccumAlloThreshold: 60.0,
            RecoveryDebtAccumRatePerHour: 0.2,
            RecoveryDebtDecayPerSleepHour: 0.15,
            RecoveryDebtDecayPerSelfCareHour: 0.05,
            // ── Testosterone ──────────────────────────────────────────────────────────
            EnableTestosteroneCycle: true,
            TestosteronePeakHour: 8.0,
            TestosteroneAlloSuppression: 0.20,
            TestosteroneSleepDebtPenaltyPerHour: 0.8,
            // ── Sleep inertia & arousal ───────────────────────────────────────────────
            SleepInertiaMaxHours: 1.5,
            SocialPainCortisolSpike: 8.0,
            AcuteArousalDecayPerHour: 200.0,
            InjuryAcuteArousalSpike: 40.0,
            NightmareAcuteArousalSpike: 25.0,
            StressSpikedAcuteArousalWeight: 0.3,
            // ── Physical fatigue ──────────────────────────────────────────────────────
            PhysicalFatigueAccumPerWorkHour: 5.0,
            PhysicalFatigueDecayPerSleepHour: 25.0,
            PhysicalFatigueDecayPerIdleHour: 5.0,
            PhysicalFatigueSelfCareDecayBonus: 8.0,
            // ── Blood glucose ─────────────────────────────────────────────────────────
            BloodGlucoseEatingGain: 50.0,
            BloodGlucoseBaseDecayPerHour: 3.0,
            BloodGlucoseDipDecayBonus: 8.0,
            BloodGlucoseDipStartHours: 1.0,
            BloodGlucoseDipEndHours: 2.0,
            // ── Chronic pain ──────────────────────────────────────────────────────────
            ChronicPainAccumThreshold: 30.0,
            ChronicPainDecayFactor: 0.5,
            // ── Age effects ───────────────────────────────────────────────────────────
            MenopauseAge: 50,
            FertilityDeclineStartAge: 27,
            FertilityDeclinePerYear: 0.05,
            AgingEnergyRecoveryPenaltyStart: 40,
            AgingEnergyRecoveryPenaltyPerYear: 0.005,
            AgingImmuneBaselineStart: 60,
            AgingImmuneBaselinePerYear: 0.2,
            AgingTestosteronePenaltyStart: 25,
            AgingTestosteronePenaltyPerYear: 0.8,
            // ── Altitude ──────────────────────────────────────────────────────────────
            AltitudeHypoxiaThreshold: 2000.0,
            AltitudeAMSThreshold: 4000.0,
            AltitudeEnergyDecayBonusPerKm: 0.3,
            AltitudeAMSPainPerHour: 2.0,
            // ── Physical aging — hair ─────────────────────────────────────────────────
            HairGrowthCmPerHour: 0.00175,
            HairGreyingAgeStart: 30.0,
            HairGreyingRatePerYear: 0.02,
            HairGreyingCortisolBoost: 0.0001,
            HairLossAgeStartMale: 25.0,
            HairLossRatePerYearMale: 0.005,
            HairLossStressThreshold: 70.0,
            HairLossStressRate: 0.0005,
            HairLossPostpartumAmount: 0.15,
            HairDensityRecoveryPerHour: 0.00002,
            // ── Physical aging — skin & muscle ────────────────────────────────────────
            WrinklingAgeStart: 25.0,
            WrinklingRatePerYear: 0.5,
            WrinklingCortisolBoost: 0.001,
            SarcopeniaAgeStart: 30.0,
            SarcopeniaRatePerYear: 0.005,
            SarcopeniaMuscleMin: 0.3,
            // ── Physical aging — bone ─────────────────────────────────────────────────
            BoneDensityDeclineAgeStart: 30.0,
            BoneDensityDeclinePerYear: 0.005,
            BoneDensityMenopauseMultiplier: 2.5,
            BoneFragilityInjuryMultiplier: 0.5,
            // ── Sleep quality & aging ─────────────────────────────────────────────────
            AgeSleepQualityThreshold: 50.0,
            AgeSleepQualityPenaltyPerYear: 0.008,
            // ── Vitamin D ─────────────────────────────────────────────────────────────
            VitaminDDecayPerHour: 0.015,
            VitaminDSunThreshold: 0.3,
            VitaminDRestorationPerHourPerIrradiance: 4.0,
            VitaminDMaxOutdoorRestorationPerHour: 6.0,
            // ── Natural mortality ─────────────────────────────────────────────────────
            MaxLifespanYears: 110.0,
            NaturalMortalityGompertzStart: 35.0,
            NaturalMortalityGompertzScale: 0.085,
            NaturalMortalityAgeBaseline: 1.3e-7,
            NaturalMortalityAlloThreshold: 80.0,
            NaturalMortalityAlloWeight: 1.0e-6,
            NaturalMortalityAlloSpikeThreshold: 90.0,
            NaturalMortalityAlloSpikeMultiplier: 10.0,
            NaturalMortalityImmuneThreshold: 75.0,
            NaturalMortalityImmuneWeight: 4.0e-6,
            NaturalMortalityImmuneSpikeThreshold: 90.0,
            NaturalMortalityImmuneSpikeMultiplier: 8.0,
            NaturalMortalityDehydrationThreshold: 95.0,
            NaturalMortalityDehydrationRisk: 0.008,
            NaturalMortalityExhaustionEnergyMax: 5.0,
            NaturalMortalityExhaustionSleepDebtMin: 9.0,
            NaturalMortalityExhaustionRisk: 0.001,
            NaturalMortalityBoneFragilityThreshold: 0.25,
            NaturalMortalityBoneFragilityWeight: 0.0002,
            NaturalMortalitySarcopeniaWeight: 0.0001,
            NaturalMortalityMaxRiskPerHour: 0.01,
            // ── Object affordance ─────────────────────────────────────────────────────
            KcalPerHungerPoint: 23.0,
            AffordanceThirstMaxDelta: 20.0
        )
        { }
    }

    /// <summary>
    /// Immutable per-tick physiological state of a character: core homeostatic levels plus
    /// the HPA-axis, circadian, aging and reproductive sub-states. Persisted in the
    /// <see cref="Characters.Core.EnginesSnapshot"/> and advanced each tick by the physiology engine.
    /// </summary>
    /// <param name="Energy">Available energy, 0..100.</param>
    /// <param name="SleepDebtHours">Accumulated sleep debt in hours (≥ 0).</param>
    /// <param name="Hunger">Hunger level, 0..100 (higher = hungrier).</param>
    /// <param name="Thirst">Thirst level, 0..100 (higher = thirstier).</param>
    /// <param name="Pain">Pain level, 0..100.</param>
    /// <param name="ImmuneLoad">Immune activation / illness burden, 0..100.</param>
    /// <param name="BodyTempDelta">Body-temperature deviation from baseline in °C.</param>
    /// <param name="Cycle">Menstrual-cycle sub-state, or <c>null</c> for characters without a cycle.</param>
    /// <param name="Pregnancy">Active pregnancy sub-state, or <c>null</c>.</param>
    /// <param name="Nutrition">Nutrition sub-state (calories, vitamins, glucose), or <c>null</c>.</param>
    /// <param name="Injury">Active injury sub-state, or <c>null</c>.</param>
    /// <param name="Postpartum">Postpartum recovery sub-state, or <c>null</c>.</param>
    public sealed record PhysiologyState(
        double Energy,          // 0..100
        double SleepDebtHours,  // >= 0
        double Hunger,          // 0..100
        double Thirst,          // 0..100
        double Pain,            // 0..100
        double ImmuneLoad,      // 0..100
        double BodyTempDelta,   // °C deviation
        MenstrualCycleState? Cycle,
        PregnancyState? Pregnancy = null,
        NutritionState? Nutrition = null,
        InjuryState? Injury = null,
        PostpartumState? Postpartum = null,
        /// <summary>
        /// Cumulative allostatic load — a proxy for the HPA axis. Rises under chronic neglect
        /// of needs (hunger, thirst, sleep debt, pain, immune activation). Falls only during
        /// sleep or self-care. A chronically elevated value reflects HPA-axis hyperactivation
        /// and predicts health risks (McEwen, 2000). 0..100.
        /// </summary>
        double AllostaticLoad = 0,
        /// <summary>
        /// Cortisol level — an explicit output of the HPA axis. Follows a diurnal curve
        /// peaking ~1 h after waking (the Cortisol Awakening Response). Chronically elevated
        /// by allostatic load and immune activation. In turn raises stress and arousal
        /// in Psychology. 0..100; resting normal ≈ 50.
        /// </summary>
        double CortisolLevel = 50,
        /// <summary>
        /// Total effective shift of the circadian rhythm from the mean (hours). Combines
        /// the stable chronotype (<see cref="PhysiologyConfig.ChronotypeOffsetHours"/>) and
        /// the current jet-lag disruption. Positive = rhythm shifted later (night owl), negative = earlier (morning lark).
        /// Psychology reads this value and shifts the Gaussian arousal peaks. Range −6..+6.
        /// </summary>
        double CircadianPhaseShiftHours = 0,
        /// <summary>
        /// A physical recovery deficit beyond plain sleep debt. Rises under
        /// allostatic overload (AllostaticLoad &gt; threshold), falls with sleep and
        /// self-care. Reduces the efficiency of energy recovery on SleepEnded. 0..72 h.
        /// </summary>
        double RecoveryDebtHours = 0,
        /// <summary>
        /// State of the male testosterone cycle; <c>null</c> for female characters.
        /// Models the diurnal rhythm (peaking in the morning) and suppression via HPA-HPG cross-talk
        /// under chronic stress and sleep debt.
        /// </summary>
        TestosteroneState? Testosterone = null,
        /// <summary>
        /// Remaining hours of sleep inertia after waking. Adenosine is not cleared immediately —
        /// for the first 1–2 h after SleepEnded, cognitive performance and arousal are reduced (the Borbély model).
        /// Decreases linearly in Tick(); set after each SleepEnded. 0..2.
        /// </summary>
        double SleepInertiaHours = 0,
        /// <summary>
        /// Acute SAM activation — the Sympatho-Adrenomedullary response (adrenaline/noradrenaline).
        /// Lasts 5–15 minutes (decay ~200/h). Spikes on physical threat, shock, or a nightmare.
        /// Distinct from HPA/cortisol (minutes vs. hours). 0..100.
        /// </summary>
        double AcuteArousalLevel = 0,
        /// <summary>
        /// Physical muscular fatigue — distinct from cognitive fatigue (SleepDebt) and overall energy.
        /// Accumulates during physical work (Work), falls with sleep and rest.
        /// At a moderate level (20–70) = a stress buffer (endorphins). Above 70 = Valence↓. 0..100.
        /// </summary>
        double PhysicalFatigueLevel = 0,
        /// <summary>
        /// Cumulative number of days with pain above the threshold (<see cref="PhysiologyConfig.ChronicPainAccumThreshold"/>).
        /// Chronic pain (&gt;7 days) changes the psychological profile: depressive symptoms,
        /// a persistent Valence↓, and erosion of MoodBaseline (Dantzer 2008; Eisenberger 2012).
        /// </summary>
        double ChronicPainDays = 0,
        /// <summary>
        /// Current contraceptive protection. Set by the <see cref="ContraceptionChanged"/> event.
        /// At &gt;= Moderate: ovulation is suppressed and PMDD severity is reduced.
        /// </summary>
        ContraceptionLevel CurrentContraception = ContraceptionLevel.Unspecified,
        /// <summary>
        /// Dynamic physical-aging state (hair, wrinkles, muscle mass).
        /// <c>null</c> = the aging system has not yet been initialized; initialization happens on the first Tick().
        /// </summary>
        PhysicalAgingState? Aging = null,
        /// <summary>
        /// Vital status of the character.
        /// Set to <see cref="StatusType.Dead"/> by <see cref="DefaultPhysiologyEngine"/>
        /// when a natural death occurs. Persisted in the snapshot so that
        /// <see cref="SimulationScene"/> can restore the dead-character set after save/load.
        /// </summary>
        StatusType Status = StatusType.Alive,
        /// <summary>
        /// Borbély Process S — homeostatic sleep pressure [0..1]. Rises (saturating exponential)
        /// while awake with time constant <see cref="PhysiologyConfig.ProcessSBuildupTimeConstantHours"/>
        /// and decays while asleep with <see cref="PhysiologyConfig.ProcessSDecayTimeConstantHours"/>.
        /// Sleep starts when S reaches the circadian threshold H(t) and ends when it decays to L(t); see
        /// <see cref="SleepPropensity"/> and <see cref="WakeMargin"/>. <c>null</c> until first initialised (seeded
        /// from <see cref="SleepDebtHours"/> on the first tick); afterwards <see cref="SleepDebtHours"/> is derived from S.
        /// Source: Borbély (1982); Daan, Beersma &amp; Borbély (1984, time constants from EEG slow-wave activity).
        /// </summary>
        double? ProcessS = null,
        /// <summary>
        /// Van Dongen behavioural cognitive-performance deficit [0..~1]. Unlike <see cref="ProcessS"/>
        /// it does NOT saturate: under chronic sleep restriction it keeps accumulating (PVT-style
        /// lapses), modelling the homeostatic/behavioural dissociation that the old flat sinusoid
        /// could not produce. Recovers during sleep. <c>null</c> until first initialised.
        /// Source: Van Dongen et al. (2003, <i>Sleep</i> 26(2)).
        /// </summary>
        double? CognitiveDeficit = null,
        /// <summary>
        /// Two-process sleep propensity: Process S minus the circadian sleep-onset threshold H(t) at the current time of day.
        /// About zero at the habitual bedtime (where S meets H), negative while the circadian gate blocks sleep, positive once
        /// sleep can start; the same as an additive S + C interaction (Achermann &amp; Borbély 1994). <c>null</c> until the first
        /// tick; read by Behavior's <c>NeedRest</c> so that characters go to bed in the evening. Source: Daan, Beersma &amp; Borbély (1984).
        /// </summary>
        double? SleepPropensity = null,
        /// <summary>
        /// Process S minus the circadian spontaneous-waking threshold L(t). While asleep, the character wakes on its own once this
        /// drops to zero or below, so the circadian phase (not a fixed duration) ends sleep. <c>null</c> until the first tick.
        /// Source: Daan, Beersma &amp; Borbély (1984).
        /// </summary>
        double? WakeMargin = null,
        /// <summary>Hours of the current world day already counted toward the next cycle-day advance (kept so a save/load does not lose them). </summary>
        double DayAccumulatorHours = 0.0,
        /// <summary>Hours toward the next injury-healing day. </summary>
        double InjuryAccumulatorHours = 0.0,
        /// <summary>Hours toward the next postpartum day. </summary>
        double PostpartumAccumulatorHours = 0.0,
        /// <summary>Heat stored by work and warm air, °C above the body's own temperature (see <see cref="HeatMath"/>).</summary>
        double HeatLoad = 0.0,
        /// <summary>Body water deficit in litres; Thirst is its view (deficit / litres per point, capped at 100). When it does not match the Thirst score (someone else changed the score) the score wins.</summary>
        double WaterDeficitL = 0.0,
        /// <summary>Water drunk that has not yet left the stomach, in litres. The thirst score is the deficit less this (the mouth and stomach relieve thirst at once); the deficit itself falls only as the stomach empties.</summary>
        double GutWaterL = 0.0,
        /// <summary>Fat and fat-free mass in kg; <c>null</c> until the first tick, when it is set from the character's body (see <see cref="EnergyMath"/>).</summary>
        EnergyReserveState? EnergyReserve = null,
        /// <summary>Energy eaten but not yet absorbed, in kcal; it enters the energy balance at the configured absorption rate.</summary>
        double GutKcal = 0.0,
        /// <summary>Energy eaten since the start, in kcal (a running total for the logs; the difference of two readings is the intake of the span).</summary>
        double EatenKcalTotal = 0.0,
        /// <summary>Energy the gut has passed to the body since the start, in kcal.</summary>
        double AbsorbedKcalTotal = 0.0,
        /// <summary>Energy the body has spent since the start, in kcal (basal rate, activity and adaptation).</summary>
        double SpentKcalTotal = 0.0,
        /// <summary>Part of the spent energy that is the resting rate (1 MET) since the start, in kcal; what is left of <see cref="SpentKcalTotal"/> is the cost of activity above rest, less the saving of sleep.</summary>
        double RestingKcalTotal = 0.0,
        /// <summary>The infant's mother has died while it should still be nursed; raises its mortality by <see cref="PhysiologyConfig.OrphanedInfantMortalityRatio"/>.</summary>
        bool OrphanedInfant = false,
        /// <summary>When this mother last gave milk; the lactation flag lapses a day after it.</summary>
        WDateTime? LastNursedAt = null,
        /// <summary>Years this character's puberty comes later (positive) or earlier (negative) than the mean (menarche or male onset age minus its mean); shifts the growth spurt, see <see cref="Generation.GrowthReference.MaturationAge"/>.</summary>
        double PubertyTimingYears = 0.0,
        /// <summary>Age in world days at which this child's milk starts to fall to zero; drawn once at construction (see <see cref="PhysiologyConfig.WeaningMeanMonths"/>), the default is the mean of 29 months (Sellen 2001).</summary>
        double WeaningAgeDays = 29.0 * 30.4375,
        /// <summary>This child's SITAR spurt velocity gamma, drawn once at construction (see <see cref="PhysiologyConfig.SpurtVelocitySd"/>); positive means a sharper and shorter spurt, 0 the median curve.</summary>
        double SpurtVelocity = 0.0,
        /// <summary>Height z-score lost to unmet energy in the first two years (see <see cref="PhysiologyConfig.GrowthDeficitZPerUnmetYear"/>); never falls, stops growing after the window.</summary>
        double GrowthDeficitZ = 0.0,
        /// <summary>Energy the child asked for since the last settlement, in kcal (the open request of the growth deficit account).</summary>
        double GrowthRequestedKcal = 0.0,
        /// <summary>Energy delivered to the child against the open request, in kcal.</summary>
        double GrowthFedKcal = 0.0,
        /// <summary>World years the open request covers.</summary>
        double GrowthRequestYears = 0.0);

    /// <summary>
    /// The physiology engine — first stage of the per-character tick pipeline. Advances
    /// homeostatic levels, the HPA axis, circadian rhythm, reproductive cycles and aging.
    /// </summary>
    public interface IPhysiologyEngine : IEngine<PhysiologyState, PhysiologyConfig>
    {
        /// <summary>
        /// Restores serialized state and revalidates age-dependent subsystems
        /// (menstrual cycle, testosterone) against the current game time.
        /// Preferred over <see cref="IEngine{TState,TConfig}.RestoreState"/> when
        /// the character was generated in a different simulation context.
        /// </summary>
        /// <param name="state">The state to restore.</param>
        /// <param name="today">Current game time used to recompute age from birth date.</param>
        void RestoreState(PhysiologyState state, WDateOnly today);
    }

    // --- Menstrual module ---

    /// <summary>Phase of the menstrual cycle.</summary>
    public enum CyclePhase
    {
        /// <summary>Menstruation (bleeding) phase.</summary>
        Menses,

        /// <summary>Follicular phase — between menses and ovulation.</summary>
        Follicular,

        /// <summary>Ovulation window — peak fertility.</summary>
        Ovulation,

        /// <summary>Luteal phase — between ovulation and the next menses; PMS occurs late here.</summary>
        Luteal,

        /// <summary>Cycle paused (e.g. pregnancy or contraception).</summary>
        Paused
    }

    /// <summary>
    /// Tuning constants for the menstrual-cycle module. Cycle lengths and variability are
    /// calibrated against Bull et al. 2019 and Najmabadi et al. 2020 (luteal phase);
    /// stress/sleep parameters govern HPA-mediated anovulation.
    /// </summary>
    /// <param name="MensesMeanDays">Mean duration of menstruation in days.</param>
    /// <param name="PmsRisk">Probability (0..1) a character is PMS/PMDD-prone.</param>
    /// <param name="EnableOvulationWindowEvents">When <c>true</c>, ovulation-window events are emitted.</param>
    /// <param name="EnableSymptoms">When <c>true</c>, cyclic symptoms (pain, bloat, tenderness) are simulated.</param>
    /// <param name="MinCycleLengthDays">Lower bound on sampled cycle length.</param>
    /// <param name="MaxCycleLengthDays">Upper bound on sampled cycle length.</param>
    /// <param name="PainBaseMultiplier">Base multiplier on cyclic pain symptoms.</param>
    /// <param name="BloatBaseMultiplier">Base multiplier on cyclic bloat symptoms.</param>
    /// <param name="BreastTenderMultiplier">Base multiplier on cyclic breast-tenderness symptoms.</param>
    public sealed record MenstrualCycleConfig(
        /// <summary>
        /// Bull et al. 2019 (npj Digital Medicine 2:83; 612,613 ovulatory cycles, 124,648 users):
        /// mean cycle length 29.3 days. Default kept at 30 as a round population-level number.
        /// </summary>
        int MeanCycleLengthDays = 30,
        /// <summary>
        /// Engine-level tuning for *total* cycle-length spread (covers the realistic 21-36 day
        /// range via MinCycleLengthDays/MaxCycleLengthDays). Bull et al. 2019 itself reports only
        /// the luteal-phase spread directly (95% CI 7-17 days, SD ≈ 2.4) — see LutealMeanDays.
        /// </summary>
        double VariabilityDaysStdDev = 6.7,
        int MensesMeanDays = 5,
        double PmsRisk = 0.35,
        bool EnableOvulationWindowEvents = true,
        bool EnableSymptoms = true,
        /// <summary>
        /// Mean luteal-phase length. Two independent pooled cohort analyses converge here:
        /// Najmabadi et al. (2020, Paediatric and Perinatal Epidemiology 34(3):318-327; 581 women,
        /// 3,324 cycles): 11.7 days (SD 2.8). Bull et al. (2019, npj Digital Medicine 2:83;
        /// 612,613 cycles): 12.4 days (95% CI 7-17, SD ≈ 2.4). Default 12 sits between both —
        /// NOT the textbook fixed 14 days.
        /// From this the engine computes the dynamic ovulation day per cycle: ovulDay = length − LutealMeanDays.
        /// </summary>
        int LutealMeanDays = 12,
        int MinCycleLengthDays = 21,
        int MaxCycleLengthDays = 36,
        double PainBaseMultiplier = 1.0,
        double BloatBaseMultiplier = 1.0,
        double BreastTenderMultiplier = 1.0,
        /// <summary>
        /// Psychology stress level above which the HPA axis begins suppressing GnRH.
        /// Based on: Fenster et al. (1999); Schliep et al. (2015) — work stress and anovulation.
        /// Default 72 maps roughly to "chronic high stress" in the GET 0–100 scale.
        /// </summary>
        double AnovulatoryStressThreshold = 72.0,

        /// <summary>
        /// Sleep debt (hours) that contributes to HPA suppression load.
        /// Above this value, sleep debt adds to the suppression accumulator.
        /// Mechanism: sleep deprivation elevates cortisol, suppressing LH pulse frequency.
        /// </summary>
        double AnovulatorySleepDebtThresholdHours = 5.0,

        /// <summary>
        /// Number of consecutive game-days above suppression load threshold
        /// required before the current cycle is marked anovulatory.
        /// Prevents single-tick stress spikes from immediately suppressing ovulation.
        /// </summary>
        double AnovulatoryOnsetDays = 5.0,

        /// <summary>
        /// Number of consecutive game-days below suppression threshold
        /// required to clear anovulatory suppression.
        /// HPA axis recovery is slower than onset (asymmetric, like allostatic load).
        /// </summary>
        double AnovulatoryRecoveryDays = 3.0,
        /// <summary>Target bloat level (0..100) at the menstrual peak.</summary>
        double MensesBloatPeak = 55.0,
        /// <summary>Additional bloat target (0..100) ramping through the late luteal (PMS) phase.</summary>
        double LutealBloatPeak = 30.0,
        /// <summary>Target breast-tenderness level (0..100) during menstruation.</summary>
        double MensesBreastTenderPeak = 35.0,
        /// <summary>Target breast-tenderness level (0..100) at the late-luteal peak.</summary>
        double LutealBreastTenderPeak = 55.0,
        /// <summary>
        /// Per-day relaxation rate (0..1) at which cyclic symptoms (bloat, breast tenderness)
        /// track their phase target. Guarantees symptoms oscillate with the cycle and decay
        /// back toward zero in the follicular phase instead of accumulating monotonically.
        /// </summary>
        double SymptomTrackingRatePerDay = 0.6)
    {
        /// <summary>Parameterless constructor — all fields use their defaults.</summary>
        public MenstrualCycleConfig() : this(30, 6.7, 5, 0.35, true, true, 12, 21, 36, 1.0, 1.0, 1.0, 72, 5, 5, 3) { }
    }

    /// <summary>Runtime state of a character's menstrual cycle for the current tick.</summary>
    /// <param name="Phase">Current cycle phase.</param>
    /// <param name="DayInCycle">1-based day index within the current cycle.</param>
    /// <param name="OvulationWindow">True while the character is in the fertile ovulation window.</param>
    /// <param name="SymptomPain">Cyclic pain symptom level, 0..100.</param>
    /// <param name="SymptomBreastTender">Cyclic breast-tenderness level, 0..100.</param>
    /// <param name="SymptomBloat">Cyclic bloat level, 0..100.</param>
    /// <param name="LibidoMod">Libido multiplier for the current phase (≈ 0.5..1.5).</param>
    /// <param name="LastMensesStart">Date the most recent menstruation began.</param>
    public sealed record MenstrualCycleState(
        CyclePhase Phase,
        int DayInCycle,
        bool OvulationWindow,
        double SymptomPain,         // 0..100
        double SymptomBreastTender, // 0..100
        double SymptomBloat,        // 0..100
        double LibidoMod,           // multiplikátor 0.5..1.5
        WDateOnly LastMensesStart,
        /// <summary>
        /// Active PMDD episode — occurs in the late luteal phase for characters with PmsRisk &gt; 0.3.
        /// Causes more severe emotional lability and higher Stress in Psychology.
        /// </summary>
        bool PmddActive = false,
        /// <summary>
        /// The actual length of the current cycle (sampled from a normal distribution on each reset to day 1).
        /// Used to compute the dynamic ovulation day: ovulDay = CurrentCycleLength − LutealMeanDays.
        /// Default = MeanCycleLengthDays at initialization.
        /// </summary>
        int CurrentCycleLength = 30,
        /// <summary>
        /// Accumulated consecutive game-days under suppressive stress/sleep-debt load.
        /// Counts up when load is above threshold, decays when load clears.
        /// When this exceeds <see cref="MenstrualCycleConfig.AnovulatoryOnsetDays"/>,
        /// <see cref="AnovulatoryCycleActive"/> is set to true.
        /// </summary>
        double StressSuppressionAccDays = 0.0,

        /// <summary>
        /// True when the current cycle will not produce an ovulation window.
        /// Set when suppression accumulator crosses the onset threshold.
        /// Cleared when the recovery accumulator crosses the recovery threshold.
        /// </summary>
        bool AnovulatoryCycleActive = false,

        /// <summary>
        /// Estradiol proxy [0..100]. Low during menses, rises through the follicular phase to a
        /// periovulatory surge (~day 13–15), with a smaller mid-luteal bump, then declines pre-menses.
        /// Positively modulates desire (<see cref="LibidoMod"/>). Source: estradiol+ → touha
        /// (within-subject β ≈ 0.10–0.25, Roney &amp; Simmons; replicated).
        /// </summary>
        double Estradiol = 20.0,

        /// <summary>
        /// Progesterone proxy [0..100]. Near-zero before ovulation, rises sharply to a mid-luteal
        /// peak (~day 20–24), then falls before menses. Negatively modulates desire and underlies
        /// late-luteal symptoms / PMDD. Source: progesteron− → touha (β ≈ −0.10..−0.20; replicated).
        /// </summary>
        double Progesterone = 10.0,

        /// <summary>True when this cycle is anovulatory because the axis is still maturing after menarche (rolled once per cycle).</summary>
        bool ImmatureAnovulatoryCycle = false);

    /// <summary>State of the character's ongoing pregnancy.</summary>
    /// <param name="OtherParent">Identity of the other parent.</param>
    /// <param name="ConceivedOn">Date of conception.</param>
    /// <param name="EstimatedDueDate">Estimated due date.</param>
    /// <param name="Discovered">Whether the pregnancy has been discovered by the character.</param>
    /// <param name="DiscoveredOn">Date the pregnancy was discovered, or <c>null</c>.</param>
    /// <param name="DaysPregnant">Days since conception as of the last tick; the body view reads the stage from it.</param>
    /// <param name="FatDepositOwedKcal">Fat the body is due to lay down and has not yet, in kcal; a meal's surplus pays it into the reserve as fat alone.</param>
    public sealed record PregnancyState(
        HumanId OtherParent,
        WDateOnly ConceivedOn,
        WDateOnly EstimatedDueDate,
        bool Discovered = false,
        WDateOnly? DiscoveredOn = null,
        int DaysPregnant = 0,
        double FatDepositOwedKcal = 0.0);

    /// <summary>Nutrition sub-state — dietary stores and blood glucose, each on a 0..100 scale.</summary>
    /// <param name="Calories">Energy availability from food, 0..100.</param>
    /// <param name="VitaminD">Vitamin D level from sun/diet exposure, 0..100.</param>
    /// <param name="Iron">Iron level, 0..100 (critical for post-menses recovery).</param>
    /// <param name="Protein">Protein level for muscle and tissue recovery, 0..100.</param>
    public sealed record NutritionState(
        double Calories = 80,           // 0..100; energy availability from food
        double VitaminD = 80,           // 0..100; sun/diet exposure
        double Iron = 80,               // 0..100; critical for female recovery post-menses
        double Protein = 80,            // 0..100; muscle and tissue recovery
        /// <summary>
        /// Blood-sugar level. Rises when eating, with a rebound dip 1–2 h after a meal.
        /// Below 35 = hypoglycemia: irritability, poor concentration, CogLoad↑. 0..100.
        /// </summary>
        double BloodGlucoseLevel = 80,
        /// <summary>Hours since the last meal; reset on Eat; controls the glycemic-dip window.</summary>
        double PostMealHours = 0);

    /// <summary>
    /// Per-object nutritional gains applied each hour while the character
    /// is performing an <c>Eat</c> or <c>Drink</c> action with this object.
    /// Values are in the same [0..100] scale as <see cref="NutritionState"/>.
    /// When a nutrient is not specified, its gain is zero (object does not provide it).
    /// </summary>
    public sealed record NutritionalProfile(
        /// <summary>Calories restored per hour. Default config value used when null.</summary>
        double? CalorieGain = null,
        /// <summary>Protein restored per hour.</summary>
        double? ProteinGain = null,
        /// <summary>Iron restored per hour.</summary>
        double? IronGain = null,
        /// <summary>Vitamin D restored per hour.</summary>
        double? VitaminDGain = null,
        /// <summary>Thirst reduced per hour (for drink objects).</summary>
        double? HydrationGain = null,
        /// <summary>
        /// Fraction of <see cref="IronGain"/> that is heme iron (0..1). Heme iron absorption is not
        /// enhanced by vitamin C. Defaults to 0 (fully non-heme) when unspecified — safe default for
        /// plant-derived foods, which make up most of the current seed catalog.
        /// </summary>
        /// <remarks>
        /// Source: Monsen ER, J Am Diet Assoc 1988;88(7):786-790, PMID 3290310 — heme iron is ~40% of
        /// total iron in meat/fish/poultry tissue.
        /// </remarks>
        double? HemeIronFraction = null,
        /// <summary>
        /// Vitamin C content of this food item, in milligrams per serving. Used to compute the
        /// single-meal non-heme iron absorption multiplier. Null/0 = no enhancement.
        /// </summary>
        double? VitaminCMilligrams = null,
        /// <summary>Food energy in kcal per 100 g of the object (USDA FoodData Central values where the catalog cites them); <c>null</c> when not sourced.</summary>
        double? KcalPer100g = null);

    /// <summary>Category of a physical injury.</summary>
    public enum InjuryType
    {
        /// <summary>Soft-tissue sprain.</summary>
        Sprain,

        /// <summary>Infection (raises immune load over time).</summary>
        Infection,

        /// <summary>Open wound.</summary>
        Wound
    }

    /// <summary>Active injury sub-state.</summary>
    /// <param name="Severity">Current injury severity, 0..100.</param>
    /// <param name="DaysSinceOnset">Days elapsed since the injury occurred.</param>
    /// <param name="Type">Injury category.</param>
    public sealed record InjuryState(
        double Severity,        // 0..100; current injury severity
        int DaysSinceOnset,     // days since injury occurred
        InjuryType Type);

    /// <summary>Stage of postpartum recovery.</summary>
    public enum PostpartumPhase
    {
        /// <summary>Immediately after birth.</summary>
        Immediate,

        /// <summary>First week postpartum.</summary>
        FirstWeek,

        /// <summary>Through the six-week recovery period.</summary>
        SixWeeks,

        /// <summary>Full recovery reached.</summary>
        FullRecovery
    }

    /// <summary>Postpartum recovery sub-state.</summary>
    /// <param name="DaysSinceBirth">Days elapsed since birth.</param>
    /// <param name="Phase">Current postpartum phase.</param>
    public sealed record PostpartumState(
        int DaysSinceBirth,
        PostpartumPhase Phase,
        /// <summary>
        /// Active postpartum hormonal crash (a drop in estrogen/progesterone within 24–48 h).
        /// Causes emotional lability and slowed MoodBaseline recovery in Psychology.
        /// Automatically deactivated after 7 days.
        /// </summary>
        bool HormonalCrashActive = true,
        /// <summary>
        /// Ongoing breastfeeding — prolongs the prolactin-mediated suppression of libido.
        /// Nastaveno eventem <see cref="BreastfeedingChanged"/>.
        /// While actively breastfeeding, LibidoMod is reduced by a further ~30%.
        /// </summary>
        bool IsBreastfeeding = false);

    /// <summary>
    /// State of the male testosterone cycle. Models the diurnal rhythm (peaking in the morning
    /// hours) and suppression under chronic stress (HPA-HPG axis cross-talk) and sleep
    /// debt. Initialized only for <see cref="SexBiology.Male"/>.
    /// </summary>
    /// <param name="Level">Testosterone level, 0..100 (60 ≈ average adult male).</param>
    public sealed record TestosteroneState(
        double Level = 60);  // 0..100; 60 = průměrný dospělý muž

    /// <summary>
    /// Dynamic physical-aging state — stores the character's runtime physical changes.
    /// Part of <see cref="Characters.Core.EnginesSnapshot"/>; updated on every Tick().
    /// Unlike the static trait <see cref="Characters.Traits.PhysicalAppearance"/> (genetics),
    /// this record tracks changes caused by age, hormones, stress and external events.
    /// </summary>
    public sealed record PhysicalAgingState(
        /// <summary>Character age in game years. Updated by DefaultPhysiologyEngine.Tick() from _birthDate.</summary>
        int AgeYears = 0,
        /// <summary>Current hair length (cm). Grows ~0.00175 cm/h. Set to a new value by the HairCut event.</summary>
        double HairLengthCm = 5.0,
        /// <summary>Fraction of grey hair (0..1). Grows with age (from ~30 years) and chronic cortisol.</summary>
        double GreyFraction = 0.0,
        /// <summary>Hair density/fullness (0..1). Falls with androgenic alopecia, stress-induced telogen effluvium, and postpartum.</summary>
        double HairDensity = 1.0,
        /// <summary>Wrinkle score (0..100). Grows with age after 25 and accelerates with chronic cortisol.</summary>
        double WrinkleScore = 0.0,
        /// <summary>Muscle-mass fraction (0..1). Falls with sarcopenia after age 30; min = SarcopeniaMuscleMin.</summary>
        double MuscleMassFraction = 1.0,
        /// <summary>
        /// Bone-tissue density (0..1). Falls gradually from age 30; dramatically after menopause (no estrogen).
        /// Low density → amplifies injury severity (osteoporosis → fractures).
        /// </summary>
        double BoneDensity = 1.0);

    // Events

    /// <summary>Event — menstruation began.</summary>
    public sealed record MensesStarted(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>Event — menstruation ended.</summary>
    public sealed record MensesEnded(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>Event — the fertile ovulation window opened.</summary>
    public sealed record OvulationWindowOpened(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>Event — the cycle advanced to a new day/phase.</summary>
    public sealed record CycleDayAdvanced(WDateTime OccurredAt, HumanId Human, int DayInCycle, CyclePhase Phase) : IDomainEvent;

    /// <summary>
    /// Emitted when chronic stress or sleep debt suppresses ovulation for the current cycle.
    /// Subscribers (NarrativeFormatter, Psychology) can react to prolonged stress as a
    /// physiological consequence. The character does not consciously know this is happening.
    /// </summary>
    public sealed record CycleSuppressionStarted(
        WDateTime OccurredAt,
        HumanId Human,
        /// <summary>Stress level at suppression onset.</summary>
        double StressAtOnset) : IDomainEvent;

    /// <summary>
    /// Emitted when HPA suppression resolves and normal ovulation can resume next cycle.
    /// </summary>
    public sealed record CycleSuppressionLifted(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>Event — the character became pregnant after a reproductively relevant encounter.</summary>
    public sealed record PregnancyStarted(WDateTime OccurredAt, HumanId Human, HumanId OtherParent, WDateOnly EstimatedDueDate) : IDomainEvent;
    /// <summary>Event — the pregnancy is discoverable / discovered by the character.</summary>
    public sealed record PregnancyDiscovered(WDateTime OccurredAt, HumanId Human, HumanId OtherParent) : IDomainEvent;
    /// <summary>Event — the pregnancy reached birth; does not create a new character.</summary>
    public sealed record ChildBorn(WDateTime OccurredAt, HumanId ParentA, HumanId ParentB) : IDomainEvent;
    /// <summary>Event — the character sustained an injury.</summary>
    public sealed record InjuryReceived(WDateTime OccurredAt, HumanId Human, double Severity, InjuryType Type) : IDomainEvent;
    /// <summary>Event — the injury healed.</summary>
    public sealed record InjuryHealed(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>Event — the character entered a new postpartum phase.</summary>
    public sealed record PostpartumPhaseChanged(WDateTime OccurredAt, HumanId Human, PostpartumPhase Phase) : IDomainEvent;
    /// <summary>Event — the character changed contraception.</summary>
    public sealed record ContraceptionChanged(WDateTime OccurredAt, HumanId Human, ContraceptionLevel Level) : IDomainEvent;
    /// <summary>Event — the character cut their hair to the given length.</summary>
    public sealed record HairCut(WDateTime OccurredAt, HumanId Human, double NewLengthCm) : IDomainEvent;
    /// <summary>Event — the character dyed their hair (narrative; resets greyness for display).</summary>
    public sealed record HairDyed(WDateTime OccurredAt, HumanId Human) : IDomainEvent;
    /// <summary>
    /// Event — the character started or stopped breastfeeding.
    /// Breastfeeding prolongs the prolactin-mediated suppression of libido by about 30% for its duration.
    /// </summary>
    public sealed record BreastfeedingChanged(WDateTime OccurredAt, HumanId Human, bool IsBreastfeeding) : IDomainEvent;

    /// <summary>
    /// Derived physiological vital signs — pure functions of the existing states.
    /// Not part of the simulation loop; computed on demand for narrative and UI.
    /// </summary>
    public sealed record PhysiologicalVitals(
        int HeartRateBpm,           // 40..200 bpm
        int SystolicBP,             // 90..200 mmHg
        int DiastolicBP,            // 60..120 mmHg
        double RespiratoryRate)     // 10..30 dechů/min
    {
        /// <summary>Computes the vital signs from the existing physio+psycho state.</summary>
        public static PhysiologicalVitals Compute(PhysiologyState ph, PsychologyState ps)
        {
            var arousal = ps.Arousal;
            var stress = ps.Stress / 100.0;
            var cortisol = ph.CortisolLevel / 100.0;
            var acuteSAM = ph.AcuteArousalLevel / 100.0;
            var physFatigue = ph.PhysicalFatigueLevel / 100.0;

            // Heart rate: resting 60 bpm + modulation by arousal/SAM/physical load/fever
            // Cardiovascular aging: arterial stiffness → BP ↑ ~0.5 mmHg/year after 30
            var ageBPBonus = ph.Aging is { AgeYears: > 30 } agingBP ? (agingBP.AgeYears - 30) * 0.5 : 0.0;

            var hr = 60 + arousal * 50 + acuteSAM * 60 + physFatigue * 30 + stress * 15;
            if (ph.BodyTempDelta > 1.0) hr += ph.BodyTempDelta * 10;

            // Blood pressure: resting 120/80 + stress/cortisol/SAM + age
            var systolic = 120 + stress * 30 + cortisol * 15 + acuteSAM * 25 + ageBPBonus;
            var diastolic = 80 + stress * 15 + cortisol * 8 + acuteSAM * 12 + ageBPBonus * 0.4;

            // Respiratory rate: resting 14 + arousal/SAM/stress
            var rr = 14 + arousal * 8 + acuteSAM * 10 + stress * 4;

            return new PhysiologicalVitals(
                HeartRateBpm: (int)System.Math.Clamp(hr, 40, 200),
                SystolicBP: (int)System.Math.Clamp(systolic, 90, 200),
                DiastolicBP: (int)System.Math.Clamp(diastolic, 60, 120),
                RespiratoryRate: System.Math.Clamp(rr, 10, 30));
        }
    }
}
