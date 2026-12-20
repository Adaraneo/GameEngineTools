// IBehavior.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Behavior
{
    using Characters.Core;
    using GameEngineTools.Characters.Engines.Behavior.Intent;
    using GameEngineTools.World.Utils.Time;

    #region Configuration and state

    /// <summary>
    /// Runtime tuning parameters for the orchestrated behavior system.
    /// </summary>
    public sealed record BehaviorConfig(
        double InertiaWeight = 0.25,
        double NoveltyPenalty = 0.1,
        double PlanningHorizonHours = 2,
        double BaseSleepHours = 8,
        double MinSleepHours = 4,
        double MaxSleepHours = 12,
        double SleepCooldownHours = 16,
        bool UseIntentManagement = true,
        double IntentSwitchMargin = 10,
        double IntentBaseBias = 8,
        double IntentCommitmentBiasStep = 1,
        double IntentTimeoutHours = 2,
        double EmergencyIntentOverrideThreshold = 75,
        /// <summary>Need level at which the body starts to die of hunger or thirst; 95, the same as the Physiology mortality thresholds (a test keeps them equal).</summary>
        double LethalNeedLevel = 95.0,
        /// <summary>Hunger rise per awake hour used to rank two critical needs; 6, the Physiology awake drift (a test keeps them equal).</summary>
        double HungerRisePerHour = 6.0,
        /// <summary>Thirst rise per awake hour used to rank two critical needs; 5, the Physiology awake drift (a test keeps them equal).</summary>
        double ThirstRisePerHour = 5.0,
        double HabitLearningRate = 0.08,
        double HabitDecayPerDay = 0.015,
        double HabitMaxUtilityMultiplier = 0.18,
        double HabitMaxFlatBias = 4.0,
        int MaxHabitTraces = 64,
        /// <summary>
        /// Maximum utility reduction applied to Work/Create when Noise=1.0 (Glass &amp; Singer 1972).
        /// At Noise=0.55 penalty is 0; at Noise=1.0 penalty equals this value.
        /// </summary>
        double NoiseCognitivePenaltyMax = 0.45,
        /// <summary>
        /// ReachOut utility bonus per point of PerceivedPrestige above 50.
        /// High-prestige targets attract voluntary social approach (Redhead et al. 2019).
        /// </summary>
        double PrestigeReachOutBonusPerPoint = 0.06,
        /// <summary>
        /// ReachOut utility penalty per point of PerceivedDominance above 70 when Closeness &lt; 30.
        /// Dominant strangers trigger avoidance; close dominant figures do not (Cheng et al. 2013).
        /// </summary>
        double DominanceAvoidancePenaltyPerPoint = 0.08,
    /// <summary>
    /// Maximum habit utility multiplier applied to locomotion actions (<c>MoveTo:*</c>).
    /// Intentionally lower than <see cref="HabitMaxUtilityMultiplier"/> because locomotion
    /// is an instrumental action — it does not directly satisfy the social need, only positions
    /// the character to do so. Capping it prevents the habit system from locking a character
    /// into perpetual movement without ever reaching the terminal interaction (ReachOut).
    /// </summary>
    /// <remarks>
    /// Design rationale: if <c>MoveTo:Social</c> accumulates a full-strength habit
    /// (multiplier=0.18, flatBias=4.0), its utility can grow past <c>ReachOut</c>'s
    /// theoretical ceiling and permanently block social interaction. A locomotion cap
    /// of ~0.06 keeps movement habits meaningful without crowding out their goal.
    /// </remarks>
    double LocomotionHabitMultiplierCap = 0.06,

    /// <summary>
    /// Maximum flat habit bias added to locomotion actions (<c>MoveTo:*</c>).
    /// See <see cref="LocomotionHabitMultiplierCap"/>.
    /// </summary>
    double LocomotionHabitFlatBiasCap = 1.0,

    // ── Loss aversion (Prospect Theory) ───────────────────────────────────────
    // Status-quo bias is NOT fully reducible to loss aversion (Gal & Rucker 2018):
    // InertiaWeight (above) models the *inaction* component; the λ parameters below model
    // the *loss-weighting* component. The two are independently togglable.

    /// <summary>
    /// Loss-aversion coefficient λ for general (non-risky) action domains: a perceived loss relative
    /// to the status-quo reference point is weighted λ× an equal-magnitude gain. Source: Brown et al.
    /// 2024 (<i>JEL</i> 62(2)) general default [1.82–2.10]. Default 1.96.
    /// </summary>
    double LossAversionLambda = 1.96,

    /// <summary>
    /// Loss-aversion coefficient λ for risky-choice (uncertain-outcome) domains such as social
    /// approach with rejection risk. Lower than the general default. Source: Walasek et al. 2024
    /// (<i>J. Econ. Psych.</i> 103) pure risky monetary choice [1.10–1.53]. Default 1.31.
    /// </summary>
    double LossAversionLambdaRiskyChoice = 1.31,

    /// <summary>
    /// Modest scaling of λ by Neuroticism: λ_eff = λ × (1 + (N − 0.5) × this). Individual differences
    /// explain much of the heterogeneity in loss aversion. Hypothesis-grade link. Default 0.4.
    /// </summary>
    double LossAversionNeuroticismScale = 0.4,

    // ── Dark-core behavioral modulation ───────────────────────────────────────
    // D-factor (Moshagen et al. 2018) scales antagonistic utility and penalises prosocial actions.
    // Calibrated against: D↔self-reported aggression r≈.65–.67 (Moshagen et al. 2020);
    //                     D↔low empathy r≈−.31 to −.37 (Moshagen et al. 2020).

    /// <summary>
    /// Flat utility bonus added to antagonistic actions (e.g. <c>Fight</c>) per unit DarkCore axis [0..1].
    /// At DarkCore=1.0 the bonus equals this value; at DarkCore=0 the bonus is zero.
    /// Calibration anchor: D↔self-reported aggression r≈.65–.67 (Moshagen et al. 2020).
    /// </summary>
    double DarkCoreAntagonismUtilityWeight = 12.0,

    /// <summary>
    /// Flat utility penalty applied to prosocial actions (e.g. <c>ReachOut</c>, <c>InviteIntimacy</c>)
    /// per unit DarkCore axis [0..1]. At DarkCore=1.0 the penalty equals this value.
    /// Calibration anchor: D↔low empathy r≈−.31 to −.37 (Moshagen et al. 2020).
    /// </summary>
    double DarkCoreProsocialPenaltyWeight = 8.0,

    // ── Temporal discounting (Green & Myerson 2004 hyperboloid) ────────────────
    // Source: Green & Myerson 2004, Psychological Bulletin 130(5):769–792.
    // Hyperboloid V = A/(1+kD)^s is the default; quasi-hyperbolic (Laibson 1997) is an opt-in
    // alternate mode for commitment-device scenarios. Applied AFTER loss aversion (value transform
    // first, then discount — Loewenstein & Prelec 1992). See Modifiers.DiscountedValueModifier.

    /// <summary>
    /// Enables the <see cref="Modifiers.DiscountedValueModifier"/>. Default <c>true</c>; set to
    /// <c>false</c> as a global kill switch (e.g. for tests that predate the modifier).
    /// </summary>
    bool TemporalDiscountingEnabled = true,

    /// <summary>
    /// Hyperboloid exponent s. Green &amp; Myerson (2004) report s reliably &lt; 1.0 (illustrative
    /// average ≈ 0.7). Configurable — there is no single empirical consensus value. Default 0.7.
    /// </summary>
    double DiscountHyperboloidExponent = 0.7,

    /// <summary>
    /// Population mean of the per-agent per-day discount rate k. Individual k is drawn from a
    /// lognormal distribution around this mean at character creation
    /// (<see cref="Traits.TemporalDiscountProfile"/>). A designer-tunable default, not an empirical
    /// constant — Frederick, Loewenstein &amp; O'Donoghue (2002) document order-of-magnitude variation.
    /// Default 0.05.
    /// </summary>
    double DiscountRateKMean = 0.05,

    /// <summary>
    /// Lognormal SD (in log-space) of the per-agent k distribution. Default 0.6 — wide, reflecting
    /// the documented heterogeneity (FLO 2002).
    /// </summary>
    double DiscountRateKLogSigma = 0.6,

    /// <summary>
    /// Present-bias β, applied only when <see cref="UseQuasiHyperbolicMode"/> is <c>true</c>.
    /// β = 1.0 means no present bias (default). For the monetary domain use ≈0.94 (Cheung, Tymula &amp;
    /// Wang 2025); for non-monetary/consumption ≈0.75. Default 1.0 — monetary present bias is contested.
    /// </summary>
    double PresentBiasBeta = 1.0,

    /// <summary>
    /// Switches <see cref="Modifiers.DiscountedValueModifier"/> from the default hyperboloid form to
    /// Laibson's (1997) quasi-hyperbolic β-δ form. Use only for commitment-device / time-inconsistency
    /// scenarios. Default <c>false</c>.
    /// </summary>
    bool UseQuasiHyperbolicMode = false,

    // ── Regulatory focus (Higgins 1997) ───────────────────────────────────────
    // Promotion/Prevention (Traits.RegulatoryFocusProfile) modulate behavior in two ways:
    // (1) effective loss-aversion λ inside LossAversionModifier (the primary, higher-confidence path),
    // and (2) an optional, feature-flagged regulatory-fit bonus (Modifiers.RegulatoryFitModifier).

    /// <summary>
    /// Scales how strongly RegulatoryFocus modulates effective λ around the Brown, Imai, Vieider &amp;
    /// Camerer (2024) baseline (1.96). Prevention pushes λ up, Promotion pulls it down:
    /// <c>λ ×= 1 + (Prevention − Promotion) × this</c>. Default 0.3 — modest modulation, not a second
    /// independent multiplier. Source: Idson, Liberman &amp; Higgins (2000); Halamish et al. (2008,
    /// <i>J. Econ. Psych.</i>).
    /// </summary>
    double RegulatoryFocusLambdaModulation = 0.3,

    /// <summary>
    /// Enables the low-confidence regulatory-fit bonus (<see cref="Modifiers.RegulatoryFitModifier"/>).
    /// Default <c>false</c> — disable until a post-2025 replication establishes the effect more firmly
    /// (Janson, Siebert &amp; Dickhäuser 2022 found most predicted fit effects non-significant).
    /// </summary>
    bool RegulatoryFitEnabled = false,

    /// <summary>
    /// Magnitude of the eager/vigilant strategy-fit bonus, anchored to r≈.10 (Motyka et al. 2014).
    /// Default 3.0 — small relative to the typical 0–100 utility scale.
    /// </summary>
    double RegulatoryFitBonusMagnitude = 3.0,

    // ── Incentive salience: wanting gain (Berridge & Robinson 2016) ────────────
    // Cue-gated multiplicative salience gain κ on already-transformed utility (post loss aversion,
    // post discounting). Liking (hedonic impact) is realised separately at consumption time and is
    // deliberately NOT fed into κ. See Modifiers.WantingGainModifier.

    /// <summary>
    /// Enables <see cref="Modifiers.WantingGainModifier"/>. Default <c>false</c> — human translational
    /// evidence for incentive salience is thinner than for loss aversion or discounting; ship disabled
    /// until cue-gating logic and calibration are validated. Source: Berridge &amp; Robinson (2016);
    /// Robinson &amp; Berridge (2025).
    /// </summary>
    bool WantingGainEnabled = false,

    /// <summary>
    /// Maximum κ boost (<c>κ = 1 + WantingSensitivity × this</c>) at WantingSensitivity = 1.0.
    /// Designer-tunable — no consensus human quantitative value exists. Default 0.5.
    /// </summary>
    double WantingGainMaxBoost = 0.5,

    // ── FFFS fast escape (Gray & McNaughton 2000; McNaughton & Corr 2004) ──────
    // Fast, proximity-triggered defensive escape — distinct from the slow deliberative avoidance
    // (LossAversion λ + Prevention). Fires only on a present hazard object, NOT on chronic stress.
    // See Modifiers.FFFSEscapeModifier. (BAS/BIS deliberately NOT implemented — redundancy audit.)

    /// <summary>
    /// Enables <see cref="Modifiers.FFFSEscapeModifier"/>. Default <c>false</c> until proximal-threat
    /// signals are routinely present in the world model. Source: McNaughton &amp; Corr (2004).
    /// </summary>
    bool FFFSEnabled = false,

    /// <summary>
    /// Magnitude of the escape-urgency boost/suppression at full threat × full sensitivity
    /// (<c>urgency = threat × Sensitivity × this</c>). Designer-tunable — no established human
    /// quantitative parameter exists. Default 15.0.
    /// </summary>
    double FFFSEscapeMagnitude = 15.0,

    /// <summary>
    /// World days after a sexual encounter during which neither partner invites again. Own estimate (not a literature value),
    /// set so that couples land near the ≈1 act/week of Twenge 2017 together with the readiness probability.
    /// </summary>
    double SexualRefractoryDays = 3.0,

    // ── How long eating and drinking take (docs/research/drinking-eating-rates.md) ──
    /// <summary>Thirst at which a drink ends: people stop drinking at about 25 of 100 (Capitan-Jimenez and Aragon-Vargas 2022, Nutrients 14:4188, thirst at cessation 25 +/- 18 mm).</summary>
    double DrinkTargetThirst = 25.0,
    /// <summary>Thirst points per hour a drink removes when the object gives no value of its own; equal to <c>PhysiologyConfig.ThirstDrinkingGainPerHour</c> (a test keeps them equal). The same study: thirst 96 to 25 in 46.7 min is about 91 points/h.</summary>
    double DrinkRatePerHour = 50.0,
    /// <summary>Shortest drink in minutes. Pick.</summary>
    double DrinkMinMinutes = 2.0,
    /// <summary>Longest drink in minutes; the same study found 46.7 +/- 5 min until drinking stopped after 3.6 percent body-mass loss, so one hour covers it.</summary>
    double DrinkMaxMinutes = 60.0,
    /// <summary>Hunger at which a meal ends. Pick.</summary>
    double EatTargetHunger = 20.0,
    /// <summary>Hunger points per hour a meal removes, used only to plan how long a meal takes (the relief itself is the energy eaten over <c>PhysiologyConfig.KcalPerHungerPoint</c>). Pick: a meal at hunger 40 ends in about 18 min, as the 11-20 min of self-reported lunches (YouGov US 2025, n=1106); timed lunches are eaten at 35-49 g/min (Woodward et al., PMC7146333).</summary>
    double EatRatePerHour = 65.0,
    /// <summary>Shortest meal in minutes. Pick.</summary>
    double EatMinMinutes = 5.0,
    /// <summary>Longest meal in minutes; 21-30 min is the longest class of self-reported dinners (YouGov 2025).</summary>
    double EatMaxMinutes = 30.0,
    /// <summary>Thirst from which a person starts to drink; below it there is no drink to choose, so a drink ends at its target instead of turning into a chain of sips. Equal to the thirst onset of about 2 percent body-mass loss, <c>PhysiologyConfig.ThirstOnsetBodyMassPercent</c> x body mass / litres per point = 40 (a test keeps them equal); the thirst before exercise was 36 of 100 in Capitan-Jimenez and Aragon-Vargas 2022.</summary>
    double DrinkStartThirst = 40.0,
    /// <summary>Hunger from which a person starts to eat; same reasoning, about 3 meals a day with a meal ending at hunger 20. Pick.</summary>
    double EatStartHunger = 40.0,
    /// <summary>Age in years at which the Baby stage ends and the Child stage begins; the behavior gate uses it (a design pick, the older value of <c>StadiumThresholds.Default</c>).</summary>
    int ChildStageMinYears = 3,
    /// <summary>Age in years at which the Child stage ends and the Teenager stage begins (a design pick, the older value of <c>StadiumThresholds.Default</c>).</summary>
    int TeenagerStageMinYears = 12,
    /// <summary>Comma-separated actions whose utility is zeroed for a Child (a soft block: the candidate stays, it only loses arbitration); a design pick, adult production, trade and fighting.</summary>
    string ChildSoftBlockedActions = "Produce,Process,Buy,Sell,Barter,Fight,Build,Plough,Sow,Reap,Thresh,UseObject:Work")
    {
        /// <summary>Parameterless constructor — all fields use their defaults.</summary>
        public BehaviorConfig() : this(0.25, 0.1, 2, 8, 4, 12, 16, true, 10, 8, 1, 2, 75) { }
    }

    /// <summary>
    /// Persistent per-character behavior state carried from tick to tick.
    /// </summary>
    public sealed record BehaviorState(
        double NeedRest,
        double NeedFood,
        double NeedWater,
        double NeedBelonging,
        double NeedCompetence,
        double NeedIntimacy,
        PlannedAction? CurrentPlan,
        IReadOnlyDictionary<string, double>? Cooldowns = null,
        bool WaitingForSleepConfirmation = false,
        int SleepDeclineCount = 0,
        WDateTime? SleepGraceExpiresAt = null,
        ActiveIntent? ActiveIntent = null,
        IReadOnlyDictionary<string, BehaviorHabitTrace>? HabitTraces = null,
        /// <summary>State of the running sleep session, kept so that a save/load mid-sleep resumes it; <c>null</c> while awake.</summary>
        GameEngineTools.Characters.Engines.Sleep.SleepSessionState? ActiveSleep = null,
        string? PerceivedAt = null,
        WDateTime? PerceivedAtTime = null,
        /// <summary>A search for a tool that found none: no new search before this time.</summary>
        WDateTime? ToolSearchRetryAt = null,
        /// <summary>A walk back to a shed too far to afford: no new try before this time.</summary>
        WDateTime? ToolReturnRetryAt = null);

    #endregion Configuration and state

    #region Engine contract

    /// <summary>
    /// Public behavior engine contract.
    /// </summary>
    public interface IBehaviorEngine : IEngine<BehaviorState, BehaviorConfig>
    { }

    #endregion Engine contract

    #region Plans and events

    /// <summary>
    /// Represents the currently committed action and its expected runtime.
    /// </summary>
    public sealed record PlannedAction(
        string Name,
        WDateTime Start,
        WTimeSpan ExpectedDuration,
        double Utility,
        HumanId? TargetHuman = null,
        /// <summary>
        /// Populated when <see cref="Name"/> is <c>Eat</c> or <c>Drink</c> —
        /// identifies which world object is being consumed. Used by
        /// <see cref="DefaultPhysiologyEngine"/> to apply per-object nutritional gains.
        /// </summary>
        ObjectInteractionData? ObjectInteraction = null);

    /// <summary>
    /// Emitted when the engine proposes a winning action for the current tick.
    /// </summary>
    public sealed record ActionProposed(WDateTime OccurredAt, HumanId Human, string ActionName, double Utility, HumanId? TargetHuman = null, string? IntendedActionName = null, string? ConflictReason = null) : IDomainEvent;

    /// <summary>
    /// Emitted when the orchestrator commits an action to the behavior state.
    /// <see cref="ObjectInteraction"/> is populated when <see cref="ActionName"/> == <see cref="ActionNames.InteractWithObject"/>.
    /// </summary>
    public sealed record ActionCommitted(WDateTime OccurredAt, HumanId Human, string ActionName, WTimeSpan Duration, HumanId? TargetHuman = null, string? IntendedActionName = null, string? ConflictReason = null, ObjectInteractionData? ObjectInteraction = null, string? TaskId = null, IReadOnlyList<string>? TargetTypeIds = null) : IDomainEvent;

    #endregion Plans and events
}
