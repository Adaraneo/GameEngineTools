// DefaultBehaviorEngine.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Behavior
{
    using System;
    using System.Collections.Generic;
    using Arbitration;
    using Characters.Core;
    using GameEngineTools.Characters.Engines.Behavior.Intent;
    using GameEngineTools.Characters.Engines.Behavior.Modifiers;
    using GameEngineTools.Characters.Engines.Behavior.Needs;
    using GameEngineTools.Characters.Engines.Behavior.Sleep;
    using GameEngineTools.Characters.Engines.Goals;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Schedule;
    using GameEngineTools.Characters.Engines.Sleep;
    using GameEngineTools.Logging;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Objects.Production;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using static ActionNames;

    /// <summary>
    /// Public behavior engine entry point that orchestrates the internal multi-engine behavior pipeline.
    /// </summary>
    internal sealed class DefaultBehaviorEngine : IBehaviorEngine
    {
        #region Private fields

        /// <summary>
        /// Minimum utility a secondary candidate must have to be committed.
        /// Prevents trivially low-priority candidates (Idle ≈ 5) from being emitted.
        /// </summary>
        private const double MinSecondaryUtility = 10.0;

        // World hours after which a character looks around the same place again (a design pick).
        private const double PerceptionRefreshHours = 6.0;

        private readonly ILogger _log;
        private readonly IReadOnlyList<IBehaviorNeedEngine> _needEngines;
        private readonly List<IBehaviorModifierEngine> _modifierEngines;
        private readonly ISleepCoordinator _sleepCoordinator;
        private readonly IIntentManagementEngine _intentManagementEngine;
        private readonly IActionArbitrationEngine _arbitrationEngine;
        private readonly ICharacterDevelopmentPolicy _developmentPolicy;
        private readonly IHabitApplicabilityModulator _habitApplicabilityModulator;

        /// <summary>
        /// Optional provider of world objects at the character's current location.
        /// Populated at construction time; <c>null</c> means no object-affordance modulation.
        /// </summary>
        private readonly IMutableWorldObjectProvider? _objectProvider;

        /// <summary>
        /// Constraint gate that runs after all modifier engines and removes or suppresses
        /// candidates whose required world objects are absent from the current location.
        /// Always active — does not depend on any optional provider.
        /// </summary>
        private readonly ObjectAffordanceGatingEngine _objectAffordanceGatingEngine;
        private readonly HashSet<string> _childSoftBlocked;

        #endregion Private fields

        #region Public properties

        public BehaviorState State { get; private set; }

        public BehaviorConfig Config { get; }

        #endregion Public properties

        #region Construction

        public DefaultBehaviorEngine(
            IOptions<BehaviorConfig> cfg,
            IOptions<SleepConfig> sleepCfg,
            ILoggerFactory loggerFactory,
            World.Work.WorkCatalog workCatalog,
            ICharacterDevelopmentPolicy? developmentPolicy = null,
            IHabitApplicabilityModulator? habitApplicabilityModulator = null,
            /// <summary>
            /// Optional world object provider.
            /// When supplied, <see cref="WorldObjectAffordanceEngine"/> is added to the
            /// modifier pipeline and nudges candidate utility based on objects in the
            /// character's current location.
            /// </summary>
            IMutableWorldObjectProvider? objectProvider = null,
            IOptions<DailyScheduleConfig>? scheduleCfg = null,
            IOptions<Goals.GoalConfig>? goalCfg = null,
            IOptions<Economy.EconomyConfig>? economyCfg = null,
            IOptions<World.Objects.Crops.CropConfig>? cropCfg = null)
        {
            Config = cfg.Value;
            _log = loggerFactory.CreateLogger<DefaultBehaviorEngine>();
            State = new BehaviorState(40, 30, 25, 50, 50, 35, null, new Dictionary<string, double>());
            _needEngines = new IBehaviorNeedEngine[] { new PhysiologicalNeedsEngine(), new SocialNeedsEngine(), new CompetenceNeedsEngine(), new AutonomyExplorationNeedsEngine(), new ContingencySearchEngine(workCatalog, economyCfg?.Value), new FieldWorkNeedEngine(workCatalog, cropCfg?.Value), new ToolCarryNeedEngine(workCatalog), new ToolReturnNeedEngine(), new BereavementBehaviorBridge() };
            _modifierEngines = new List<IBehaviorModifierEngine> { new TraitBiasEngine(), new PsychologicalConflictBiasEngine(), new InvestmentModelBiasEngine(), new AffectiveStateEngine(), new CircadianArousalEngine(), new HabitRoutineEngine(), new LearnedHabitEngine(loggerFactory.CreateLogger<LearnedHabitEngine>()), new MemoryInfluenceEngine(), new EnvironmentalAffordanceEngine(), new WorldObjectAffordanceEngine(), new ObjectInteractionBehaviorModifier(objectProvider), new GoalBehaviorModifier(loggerFactory.CreateLogger<GoalBehaviorModifier>(), goalCfg?.Value.MaxFlatBiasPerGoal ?? 12.0, goalCfg?.Value.ShieldingCommitmentThreshold ?? 0.5, goalCfg?.Value.ShieldingMaxInhibition ?? 8.0, goalCfg?.Value.ShieldingStressDampening ?? 0.6), new DailyScheduleBehaviorModifier(loggerFactory.CreateLogger<DailyScheduleBehaviorModifier>(), scheduleCfg?.Value),
                new Modifiers.ValuesBehaviorModifier(loggerFactory.CreateLogger<Modifiers.ValuesBehaviorModifier>()),
                new Modifiers.InterestBehaviorModifier(),
                new Modifiers.DarkCoreModifier(loggerFactory.CreateLogger<Modifiers.DarkCoreModifier>()),
                new Modifiers.LossAversionModifier(),       // reads RegulatoryFocus internally for λ modulation
                new Modifiers.DiscountedValueModifier(),     // sequentially AFTER loss aversion (value transform → discount)
                new Modifiers.WantingGainModifier(),         // cue-gated multiplicative κ on already-transformed utility (OFF by default)
                new Modifiers.RegulatoryFitModifier(),       // optional, OFF by default — small eager/vigilant fit bonus
                new Modifiers.FFFSEscapeModifier() };        // fast proximal-threat escape, OFF by default; last so it dominates when it fires
            _objectAffordanceGatingEngine = new ObjectAffordanceGatingEngine(workCatalog, economyCfg?.Value);
                        _intentManagementEngine = new DefaultIntentManagementEngine(loggerFactory.CreateLogger<DefaultIntentManagementEngine>());
            _arbitrationEngine = new DefaultActionArbitrationEngine(loggerFactory.CreateLogger<DefaultActionArbitrationEngine>());
            _developmentPolicy = developmentPolicy ?? new DefaultCharacterDevelopmentPolicy();
            _sleepCoordinator = new DefaultSleepCoordinator(sleepCfg.Value, Config, loggerFactory, _developmentPolicy);
            _childSoftBlocked = new HashSet<string>(Config.ChildSoftBlockedActions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            _habitApplicabilityModulator = habitApplicabilityModulator ?? NoOpHabitApplicabilityModulator.Instance;
            _objectProvider = objectProvider;
        }

        #endregion Construction

        /// <summary>Appends a modifier to the chain; lets tests inject a candidate after the first stage gate.</summary>
        internal void AddModifier(IBehaviorModifierEngine modifier)
        {
            _modifierEngines.Add(modifier);
        }

        #region IEngine

        public void Tick(WDateTime now, WTimeSpan dt, IHumanContext ctx, IEventCollector outbox)
        {
            // Build the tick-local behavior context before delegating to sub-engines.
            var updatedCooldowns = BehaviorMath.UpdateCooldowns(State.Cooldowns, Math.Max(0, dt.TotalHours));
            var stateWithHabits = State with { HabitTraces = BehaviorHabitLearning.Decay(State.HabitTraces, dt, Config, ctx, _log) };
            var previousNeeds = stateWithHabits;
            var stateWithNeeds = BehaviorMath.ComputeNeedState(ctx, updatedCooldowns, stateWithHabits) with { Cooldowns = updatedCooldowns };

            // Log need threshold crossings (thresholds: 70 and 85)
            {
                var needThresholds = new[] { 70.0, 85.0 };
                void CheckNeed(string name, double before, double after)
                {
                    foreach (var t in needThresholds)
                    {
                        if (before < t && after >= t)
                        {
                            using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultBehaviorEngine)))
                            {
                                _log.NeedThresholdCrossed(ctx.Id.Value.ToString(), name, t, before, after);
                            }
                        }
                    }
                }
                CheckNeed("Rest", previousNeeds.NeedRest, stateWithNeeds.NeedRest);
                CheckNeed("Food", previousNeeds.NeedFood, stateWithNeeds.NeedFood);
                CheckNeed("Water", previousNeeds.NeedWater, stateWithNeeds.NeedWater);
                CheckNeed("Belonging", previousNeeds.NeedBelonging, stateWithNeeds.NeedBelonging);
                CheckNeed("Intimacy", previousNeeds.NeedIntimacy, stateWithNeeds.NeedIntimacy);
            }

            State = stateWithNeeds;

            IReadOnlyList<WorldObject>? availableObjects = null;
            IReadOnlyList<WorldObject>? heldObjects = null;
            if (_objectProvider is not null)
            {
                var locationId = ctx.Snapshot.InteractionSurface.Location;
                if (!string.IsNullOrEmpty(locationId))
                {
                    availableObjects = _objectProvider
                        .GetObjectsAt(locationId)
                        .Where(o => o.IsAvailable)
                        .ToList();
                }
                else
                {
                    availableObjects = new List<WorldObject>();
                }

                // Pantry/inventory for food-economy Tier 1 (eat-from-hand, recipe inputs).
                heldObjects = _objectProvider.GetHeldBy(ctx.Id).ToList();
            }

            // Looking around: on arriving somewhere, and again after a while, the tools and workstations in sight are noted for the memory.
            if (availableObjects is not null && ctx.Snapshot.InteractionSurface.Location is { Length: > 0 } place
                && (place != stateWithNeeds.PerceivedAt || stateWithNeeds.PerceivedAtTime is not { } lookedAt || (now - lookedAt).TotalHours >= PerceptionRefreshHours))
            {
                var seen = availableObjects
                    .Where(o => o.Category == WorldObjectCategory.Tool || ProductionSites.HasProduction(o))
                    .Select(o => new Characters.Engines.Memory.PerceivedObject(o.Id, o.TypeId, o.Category))
                    .ToList();
                outbox.Add(new Characters.Engines.Memory.ObjectsPerceived(now, ctx.Id, place, seen));
                stateWithNeeds = stateWithNeeds with { PerceivedAt = place, PerceivedAtTime = now };
                State = stateWithNeeds;
            }

            var context = new BehaviorContext(now, dt, ctx, outbox, stateWithNeeds, Config, updatedCooldowns, new Dictionary<string, Characters.Engines.Memory.DecisionWorkingSet>(), _habitApplicabilityModulator, availableObjects, heldObjects, ctx.Snapshot.Economy?.Wealth ?? 0.0, ctx.Snapshot.Economy?.LaborHours ?? 0.0);

            // Sleep can consume the entire tick because it owns a runtime session and prompt flow.
            var sleep = _sleepCoordinator.Tick(context);
            State = sleep.NewState;
            if (sleep.ConsumedTick) return;

            context = context with { State = State };
            var candidates = new List<BehaviorCandidate>();
            foreach (var engine in _needEngines) candidates.AddRange(engine.Evaluate(context).Candidates);
            ApplyDevelopmentGate(context, candidates);
            foreach (var modifier in _modifierEngines) modifier.Modify(context, candidates);

            // Modifiers can add candidates of their own (affordances, schedule), so the stage gate runs again after them.
            ApplyDevelopmentGate(context, candidates);

            _objectAffordanceGatingEngine.Modify(context, candidates);

            // Intent management stabilizes direction across ticks but still leaves final choice to arbitration.
            if (Config.UseIntentManagement)
            {
                State = _intentManagementEngine.UpdateIntent(context, candidates);
                context = context with { State = State };
                _intentManagementEngine.ApplyBias(context, candidates);
            }

            var result = _arbitrationEngine.Arbitrate(context, candidates);
            State = result.NewState;
            if (result.KeepRunningPlan || result.SelectedCandidate is null) return;

            // Commitment only tracks whether the final committed action supported the current intent.
            if (State.ActiveIntent is { } active)
            {
                var commitmentDelta = BehaviorIntentMapper.Matches(active, result.SelectedCandidate.Name) ? 1 : -1;
                State = State with
                {
                    ActiveIntent = active with
                    {
                        UpdatedAt = now,
                        Commitment = DefaultIntentManagementEngine.ClampCommitment(active.Commitment + commitmentDelta),
                        Strength = result.SelectedCandidate.Utility
                    }
                };
            }

            outbox.Add(new ActionProposed(now, ctx.Id, result.SelectedCandidate.Name, result.SelectedCandidate.Utility, result.SelectedCandidate.SocialTargeting?.TargetHuman, result.IntendedCandidate?.Name, result.ConflictReason));
            outbox.Add(new ActionCommitted(now, ctx.Id, result.SelectedCandidate.Name, result.SelectedCandidate.Duration, result.SelectedCandidate.SocialTargeting?.TargetHuman, result.IntendedCandidate?.Name, result.ConflictReason, result.SelectedCandidate.ObjectInteraction, result.SelectedCandidate.TaskId, result.SelectedCandidate.TargetTypeIds));
            EmitInteractionProposalIfNeeded(now, ctx, outbox, result.SelectedCandidate);
            SetCooldownsForCommittedAction(ctx.Id, result.SelectedCandidate.Name);
            using (_log.BeginCharacterScope(
                ctx.Id.Value,
                nameof(DefaultBehaviorEngine),
                relatedPersonId: result.SelectedCandidate.SocialTargeting?.TargetHuman.Value,
                tickKey: now.WorldTicks.ToString()))
            {
                _log.BehaviorActionChosen(ctx.Id.Value.ToString(), result.SelectedCandidate.Name, result.SelectedCandidate.Utility, result.SelectedCandidate.Duration.ToString());

                // Log object interaction detail when committing InteractWithObject actions
                if (result.SelectedCandidate.ObjectInteraction is { } oi)
                    _log.ObjectInteractionCommitted(ctx.Id.Value.ToString(), oi.ObjectId, oi.Kind.ToString(), oi.LocationId, result.SelectedCandidate.Utility);

                // Log explicit move actions so the location tracker can follow movement
                if (result.SelectedCandidate.Name.StartsWith("MoveTo:", StringComparison.OrdinalIgnoreCase))
                {
                    var currentLocation = ctx.Snapshot.InteractionSurface?.Location ?? string.Empty;
                    _log.MoveActionCommitted(ctx.Id.Value.ToString(), result.SelectedCandidate.Name, currentLocation, result.SelectedCandidate.Utility);
                }
            }

            // Secondary action — commit in parallel when a non-conflicting candidate is available.
            var secondary = SelectSecondaryAction(candidates, result.SelectedCandidate, ctx.OccupiedSlots);
            if (secondary is not null)
            {
                outbox.Add(new ActionCommitted(
                    now, ctx.Id,
                    secondary.Name, secondary.Duration,
                    secondary.SocialTargeting?.TargetHuman,
                    null, null,
                    secondary.ObjectInteraction,
                    secondary.TaskId,
                    secondary.TargetTypeIds));

                using (_log.BeginCharacterScope(ctx.Id.Value, nameof(DefaultBehaviorEngine),
                       tickKey: now.WorldTicks.ToString()))
                {
                    _log.BehaviorActionChosen(ctx.Id.Value.ToString(),
                        secondary.Name, secondary.Utility, secondary.Duration.ToString());

                    if (secondary.ObjectInteraction is { } soi)
                        _log.ObjectInteractionCommitted(ctx.Id.Value.ToString(),
                            soi.ObjectId, soi.Kind.ToString(), soi.LocationId, secondary.Utility);
                }
            }
        }

        public void Handle(IDomainEvent @event, IHumanContext ctx, IEventCollector outbox)
        {
            if (@event is ActionCommitted committed)
            {
                State = BehaviorHabitLearning.LearnFromCommitment(State, committed, ctx, Config, _log);
            }

            if (@event is SexualEncounterOutcome { Accepted: true } encounter && (encounter.From == ctx.Id || encounter.To == ctx.Id))
            {
                var dict = new Dictionary<string, double>(State.Cooldowns ?? new Dictionary<string, double>())
                {
                    [InviteIntimacy] = Config.SexualRefractoryDays * WWorld.Spec.HoursPerDay
                };
                State = State with { Cooldowns = dict };
            }

            if (@event is GameEngineTools.Characters.Engines.Objects.ToolSearchFailed failed && failed.Seeker == ctx.Id)
            {
                State = State with { ToolSearchRetryAt = failed.RetryAt };
            }

            if (@event is GameEngineTools.Characters.Engines.Objects.ToolReturnDeferred deferred && deferred.Borrower == ctx.Id)
            {
                State = State with { ToolReturnRetryAt = deferred.RetryAt };
            }

            State = _sleepCoordinator.Handle(@event, ctx, outbox, State);
        }

        public void RestoreState(BehaviorState state)
        { State = state; _sleepCoordinator.RestoreState(state); }

        #endregion IEngine

        #region Cooldowns

        private void SetCooldownsForCommittedAction(HumanId owner, string chosen)
        {
            var hours = chosen switch { InviteIntimacy => 6, ReachOut => 4, _ => double.NaN };
            if (double.IsNaN(hours)) return;
            var dict = new Dictionary<string, double>(State.Cooldowns ?? new Dictionary<string, double>());
            dict[chosen] = hours;
            State = State with { Cooldowns = dict };
            _log.BehaviorCooldownSet(owner.Value.ToString(), chosen, hours);
        }

        /// <summary>
        /// Speaker-side planner (stateless, pure): even engine-emitted proposals carry a fully-planned
        /// <see cref="SpeechAct"/> (real predicate lemma, register, directness) instead of an empty stub,
        /// so the speaker's own outbox act matches what observers can realise/preview.
        /// </summary>
        private static readonly GameEngineTools.Dialogue.Planning.ISpeechActPlanner SpeechActPlanner =
            new GameEngineTools.Dialogue.Planning.DefaultSpeechActPlanner();

        private static void EmitInteractionProposalIfNeeded(WDateTime now, IHumanContext ctx, IEventCollector outbox, BehaviorCandidate candidate)
        {
            if (candidate.SocialTargeting is not { } targeting)
            {
                return;
            }

            if (candidate.Name is not (ReachOut or InviteIntimacy))
            {
                return;
            }

            // Plan the full act from the speaker's live state (name lemmas are unknown at engine level
            // and stay empty — REG is a GM concern; the predicate/register/directness are what matter).
            var edge = ctx.Snapshot.Relationships.Edges.GetValueOrDefault(targeting.TargetHuman);
            var request = new GameEngineTools.Dialogue.Planning.SpeechActRequest(
                Intent: targeting.RelationalActKind,
                Speaker: EntityRef.ForHuman(ctx.Id),
                Addressee: EntityRef.ForHuman(targeting.TargetHuman),
                OccurredAt: now,
                Closeness: edge?.Closeness ?? 0.0,
                Familiarity: edge?.Familiarity ?? 0.0,
                Agreeableness: ctx.Personality.BigFive.Agreeableness,
                Style: ctx.Personality.Communication,
                Power: ctx.Snapshot.Psychology.Dominance);

            var content = new InteractionContent(SpeechActPlanner.Plan(request));
            outbox.Add(new InteractionProposed(now, ctx.Id, targeting.TargetHuman, content, ctx.Biology));
        }

        private void ApplyDevelopmentGate(BehaviorContext context, List<BehaviorCandidate> candidates)
        {
            var stadium = _developmentPolicy.ResolveStadium(context.HumanContext, context.Now);
            candidates.RemoveAll(candidate => !_developmentPolicy.AllowsAction(stadium, candidate.Name));

            if (stadium == StadiumType.Child)
            {
                ZeroBlockedUtility(candidates, _childSoftBlocked);
            }
        }

        /// <summary>Soft block: a blocked candidate stays visible for intent tracking but its utility is zero, so it cannot win arbitration.</summary>
        internal static void ZeroBlockedUtility(List<BehaviorCandidate> candidates, ISet<string> blocked)
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                if (blocked.Contains(candidates[i].Name))
                {
                    candidates[i] = candidates[i] with { Utility = 0.0 };
                }
            }
        }

        /// <summary>
        /// Returns the highest-utility candidate that can run in parallel with <paramref name="primary"/>.
        /// </summary>
        /// <remarks>
        /// Excluded candidates:
        /// <list type="bullet">
        ///   <item>The primary candidate itself.</item>
        ///   <item>Candidates with <see cref="SocialTargetingData"/> — they require the full
        ///   interaction-proposal pipeline and cannot be committed without it.</item>
        ///   <item>Candidates whose <see cref="BehaviorCandidate.SlotMask"/> is
        ///   <see cref="ActionSlotMask.None"/> — passive ambient actions do not need an explicit
        ///   secondary commit; their effects are modelled through the affordance modifier.</item>
        ///   <item>Candidates whose slot mask conflicts with <paramref name="primary"/> or
        ///   with <paramref name="alreadyOccupied"/> from prior ticks.</item>
        ///   <item>Candidates below <see cref="MinSecondaryUtility"/>.</item>
        /// </list>
        /// </remarks>
        internal static BehaviorCandidate? SelectSecondaryAction(
            List<BehaviorCandidate> candidates,
            BehaviorCandidate primary,
            ActionSlotMask alreadyOccupied)
        {
            var combined = alreadyOccupied | primary.SlotMask;
            return candidates
                .Where(c => !ReferenceEquals(c, primary))
                .Where(c => c.SocialTargeting is null)
                .Where(c => c.SlotMask != ActionSlotMask.None)
                .Where(c => (c.SlotMask & combined) == ActionSlotMask.None)
                .Where(c => c.Utility >= MinSecondaryUtility)
                .OrderByDescending(c => c.Utility)
                .FirstOrDefault();
        }

        #endregion Cooldowns
    }
}
