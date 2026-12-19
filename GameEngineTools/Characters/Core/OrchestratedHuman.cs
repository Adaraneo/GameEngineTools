// OrchestratedHuman.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Core
{
    using System.Collections.Concurrent;
    using GameEngineTools.Characters.Engines.Behavior;
    using GameEngineTools.Characters.Engines.Goals;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Interests;
    using GameEngineTools.Characters.Engines.LifeStage;
    using GameEngineTools.Characters.Engines.Memory;
    using GameEngineTools.Characters.Engines.Objects;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Psychology;
    using GameEngineTools.Characters.Engines.Relationships;
    using GameEngineTools.Characters.Engines.Schedule;
    using GameEngineTools.Characters.Engines.SelfConcept;
    using GameEngineTools.Characters.Engines.SemanticMemory;
    using GameEngineTools.Characters.Engines.Social;
    using GameEngineTools.Characters.Engines.Values;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.Logging;
    using GameEngineTools.World.Core.Astro;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Orchestrates a single character through the simulation pipeline.
    /// Enforces the fixed engine order: Physiology → Psychology → Behavior → Interactions → Relationships → Memory.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Two-phase tick model:</b>
    /// <list type="bullet">
    ///   <item><b>Phase A (Handle)</b> — scheduled actions and inbox events are delivered against the previous snapshot.</item>
    ///   <item><b>Phase B (Tick)</b> — each engine advances its state; events accumulate and are published after all engines complete.</item>
    ///   <item><b>Phase C (SelfDeliver)</b> — the character reacts to its own Phase B events (memory, relationships, …).</item>
    /// </list>
    /// </para>
    /// </remarks>
    public sealed class OrchestratedHuman : IHuman
    {
        #region Private fields

        private readonly List<IDomainEvent> _lastOutboxAccumulator = new();

        // Appearance — blueprint is immutable; projected appearance is recomputed each snapshot refresh
        private readonly GeneticBlueprint _geneticBlueprint;

        private PhysicalAppearance _projectedAppearance;

        // Services
        private readonly IEventBus _bus;

        private readonly IScheduler _scheduler;
        private readonly IRandomSource _random;
        private readonly ILogger _log;

        // Engines
        private readonly IPhysiologyEngine _physio;

        private readonly IPsychologyEngine _psych;
        private readonly IBehaviorEngine _behavior;
        private readonly IInteractionEngine _interact;
        private readonly IRelationshipsEngine _relations;
        private readonly IMemoryEngine _memory;
        private readonly ISemanticMemoryEngine _semanticMemory;
        private readonly IGoalEngine _goal;
        private readonly IDailyScheduleEngine _schedule;
        private readonly IValuesEngine _values;
        private readonly ISelfConceptEngine _selfConcept;
        private readonly IInterestEngine _interests;
        private readonly ISocialComparisonEngine? _socialComparison;
        private readonly Engines.Bereavement.IBereavementEngine? _bereavement;
        private readonly Engines.Economy.IEconomyEngine? _economy;
        private readonly IObjectInteractionEngine? _objectInteraction;
        private readonly Engines.Behavior.NeedAppraisal.INeedAppraisalEngine? _needAppraisal;

        // Inbox of externally delivered events (processed at the start of the next tick — Phase A)
        private readonly ConcurrentQueue<IDomainEvent> _inbox = new();

        // Context shared across a single tick; Snapshot inside is always the previous completed state
        private readonly HumanContext _ctx;

        // Optional cadence decoupling for behaviour-level reasoning.
        // When zero, behavior runs every incoming Tick(dt).
        private readonly Hosting.IBehaviorCadencePolicy? _behaviorCadencePolicy;

        /// <summary>
        /// Tracks which body/mind channels are currently occupied and until when.
        /// Volatile runtime state — not persisted in EnginesSnapshot.
        /// </summary>
        private readonly ActiveActionSlots _slots = new();

        private WTimeSpan _behaviorAccumulated;

        // The state a reset returns to; the factory captures it at creation, a host recaptures it once the world is set up.
        private EnginesSnapshot _initialSnapshot;
        private Identity _initialIdentity;

        // Last observed life stage; used to emit LifeStageTransitionOccurred on change.
        // Volatile runtime state (derivable from age) — not persisted in EnginesSnapshot.
        private StadiumType? _lastStadium;

        #endregion Private fields

        #region Constructor

        /// <summary>
        /// Initialises the orchestrated character with all required services and engines.
        /// </summary>
        /// <param name="id">Unique character identifier.</param>
        /// <param name="identity">Name and birth date.</param>
        /// <param name="biology">Biological sex.</param>
        /// <param name="personality">Personality traits.</param>
        /// <param name="geneticBlueprint">Immutable genetic blueprint — physical appearance is projected from this at runtime.</param>
        /// <param name="attractionProfile">
        /// Personal attraction preferences, or <c>null</c> for legacy characters loaded from
        /// saves created before this field existed.
        /// </param>
        /// <param name="bus">Event bus for cross-character communication.</param>
        /// <param name="scheduler">Scheduler for deferred actions.</param>
        /// <param name="random">Per-character RNG source.</param>
        /// <param name="logger">Per-character logger.</param>
        /// <param name="physio">Physiology engine instance.</param>
        /// <param name="psych">Psychology engine instance.</param>
        /// <param name="behavior">Behavior engine instance.</param>
        /// <param name="interact">Interaction engine instance.</param>
        /// <param name="relations">Relationships engine instance.</param>
        /// <param name="memory">Memory engine instance.</param>
        /// <param name="semanticMemory">Semantic memory engine instance.</param>
        /// <param name="goal">Goal engine instance.</param>
        /// <param name="schedule">Daily schedule engine instance.</param>
        /// <param name="values">Values drift engine instance.</param>
        /// <param name="selfConcept">Self-concept engine instance.</param>
        /// <param name="interests">Interest (RIASEC) drift engine instance.</param>
        /// <param name="objectInteraction">Optional object interaction engine. Wired between Interactions and Relationships in Phase B.</param>
        /// <param name="initialSnapshot">Initial engine snapshot (provided by the factory).</param>
        public OrchestratedHuman(
            HumanId id,
            Identity identity,
            SexBiology biology,
            Personality personality,
            GeneticBlueprint geneticBlueprint,
            AttractionProfile? attractionProfile,
            // services
            IEventBus bus,
            IScheduler scheduler,
            IRandomSource random,
            ILogger logger,
            // engines
            IPhysiologyEngine physio,
            IPsychologyEngine psych,
            IBehaviorEngine behavior,
            IInteractionEngine interact,
            IRelationshipsEngine relations,
            IMemoryEngine memory,
            ISemanticMemoryEngine semanticMemory,
            IGoalEngine goal,
            IDailyScheduleEngine schedule,
            IValuesEngine values,
            ISelfConceptEngine selfConcept,
            IInterestEngine interests,
            // initial snapshot (from factory)
            EnginesSnapshot initialSnapshot,
            // optional behavior cadence override
            Hosting.IBehaviorCadencePolicy? behaviorCadencePolicy = null,
            // optional object interaction engine
            IObjectInteractionEngine? objectInteraction = null,
            // optional social comparison engine (believability layer)
            ISocialComparisonEngine? socialComparison = null,
            // optional SDT need-appraisal layer (read-only derivation over goals/relationships/focus)
            Engines.Behavior.NeedAppraisal.INeedAppraisalEngine? needAppraisal = null,
            // optional bereavement engine (believability layer — grief trajectories, DPM oscillation)
            Engines.Bereavement.IBereavementEngine? bereavement = null,
            // optional economy engine (food-economy Tier 2 — wealth, wages, buy/sell)
            Engines.Economy.IEconomyEngine? economy = null)
        {
            Id = id;
            Identity = identity;
            Biology = biology;
            Personality = personality;
            PsychologyProfile = PsychologicalProfile.FromPersonality(personality);
            _geneticBlueprint = geneticBlueprint;
            AttractionProfile = attractionProfile;

            _bus = bus;
            _scheduler = scheduler;
            _random = random;
            _log = logger;

            _physio = physio;
            _psych = psych;
            _behavior = behavior;
            _interact = interact;
            _relations = relations;
            _memory = memory;
            _semanticMemory = semanticMemory;
            _goal = goal;
            _schedule = schedule;
            _values = values;
            _selfConcept = selfConcept;
            _interests = interests;
            _socialComparison = socialComparison;
            _objectInteraction = objectInteraction;
            _needAppraisal = needAppraisal;
            _bereavement = bereavement;
            _economy = economy;

            Snapshot = initialSnapshot;
            _initialSnapshot = initialSnapshot;
            _initialIdentity = identity;
            _behaviorCadencePolicy = behaviorCadencePolicy;
            _behaviorAccumulated = WTimeSpan.Zero;

            _ctx = new HumanContext
            {
                Id = Id,
                Identity = Identity,
                Biology = Biology,
                Personality = Personality,
                PsychologyProfile = PsychologyProfile,
                AttractionProfile = AttractionProfile,
                EventBus = _bus,
                Scheduler = _scheduler,
                Random = _random,
                Logger = _log,
                Snapshot = Snapshot
            };

            RefreshAppearance();
        }

        #endregion Constructor

        #region Public properties — identity

        /// <inheritdoc/>
        public HumanId Id { get; }

        /// <inheritdoc/>
        public Identity Identity { get; private set; }

        /// <inheritdoc/>
        public SexBiology Biology { get; }

        /// <inheritdoc/>
        public Personality Personality { get; }

        /// <inheritdoc/>
        public PsychologicalProfile PsychologyProfile { get; }

        /// <inheritdoc/>
        public PhysicalAppearance PhysicalAppearance => _projectedAppearance;

        /// <inheritdoc/>
        public GeneticBlueprint GeneticBlueprint => _geneticBlueprint;

        /// <inheritdoc/>
        public AttractionProfile? AttractionProfile { get; }

        #endregion Public properties — identity

        #region Public properties — runtime state

        /// <inheritdoc/>
        public EnginesSnapshot Snapshot { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyList<IDomainEvent> LastOutbox => _lastOutboxAccumulator;

        /// <inheritdoc/>
        public int Age
        {
            get
            {
                var today = WDateTime.Now.Date;
                var birth = Identity.BirthDate;
                var age = today.Year - birth.Year;

                if (today.Month < birth.Month ||
                   (today.Month == birth.Month && today.Day < birth.Day))
                {
                    age--;
                }

                return age;
            }
        }

        /// <summary>Age in world years with the fraction of the current year, from the day count of the calendar year.</summary>
        private double ExactAgeYears()
        {
            var today = WDateTime.Now.Date;
            var birth = Identity.BirthDate;
            var days = today.DayIndex - birth.DayIndex;
            return days < 0 ? 0.0 : days / (double)WWorld.Spec.Calendar.DaysInYear(today.Year);
        }

        /// <inheritdoc/>
        public StadiumType Stadium => StadiumResolver.Resolve(Math.Max(0, Age));

        #endregion Public properties — runtime state

        #region Cadence helpers

        private WTimeSpan ConsumeBehaviorDelta(WTimeSpan dt)
        {
            if (dt <= WTimeSpan.Zero)
            {
                return WTimeSpan.Zero;
            }

            var decisionStep = _behaviorCadencePolicy?.GetDecisionStep(this) ?? WTimeSpan.Zero;

            if (decisionStep <= WTimeSpan.Zero)
            {
                return dt;
            }

            _behaviorAccumulated += dt;
            if (_behaviorAccumulated < decisionStep)
            {
                return WTimeSpan.Zero;
            }

            var behaviorDt = _behaviorAccumulated;
            _behaviorAccumulated = WTimeSpan.Zero;
            return behaviorDt;
        }

        #endregion Cadence helpers

        #region IHuman — public API

        /// <inheritdoc/>
        public void ReceiveEvent(IDomainEvent @event)
        {
            _inbox.Enqueue(@event);
        }

        /// <inheritdoc/>
        public void Tick(WDateTime now, WTimeSpan dt)
        {
            if (now.Date < _ctx.Identity.BirthDate)
            {
                return;
            }

            _lastOutboxAccumulator.Clear();

            // Death is terminal and persisted in the snapshot (PhysiologyState.Status).
            // A dead character runs no engines and produces no events — it is effectively
            // removed from the simulation while remaining in the roster for lookups.
            if (Snapshot.Physiology.Status == StatusType.Dead)
            {
                return;
            }

            // Release slots whose committed action duration has elapsed before processing new actions.
            _slots.ExpireAll(now);

            // Phase A: deliver scheduled actions and all queued inbox events
            // against the previous (last completed) snapshot.
            PhaseA_HandleScheduled(now);
            PhaseA_HandleInbox();

            // Phase B: advance engines. Physiology / psychology / memory always progress with world time,
            // while behaviour-level reasoning can optionally run on a coarser cadence.
            // Pipeline order: Physiology → Psychology → Behavior → Interact → Relations → Memory.
            var outbox = new EventCollector();
            var behaviorDt = ConsumeBehaviorDelta(dt);

            // Detect a life-stage boundary crossing and emit the transition for engines to react to
            // (Phase C self-delivery). No scripted crisis — just a probabilistic reappraisal trigger.
            DetectLifeStageTransition(now, outbox);

            // Physiology and psychology must advance first — behavior reads their current state.
            // This enforces the documented pipeline order: Physiology → Psychology → Behavior.
            _physio.Tick(now, dt, _ctx, outbox);
            _psych.Tick(now, dt, _ctx, outbox);

            // Mid-tick snapshot: behavior now reads the current tick's physiological and
            // psychological state rather than the state from the previous tick.
            RefreshSnapshot();

            if (behaviorDt > WTimeSpan.Zero)
            {
                // Expose current slot occupancy to the behavior engine so it can gate secondary selection.
                _ctx.OccupiedSlots = _slots.OccupiedMask;
                _behavior.Tick(now, behaviorDt, _ctx, outbox);
            }

            _interact.Tick(now, dt, _ctx, outbox);
            _objectInteraction?.Tick(now, dt, _ctx, outbox);
            _relations.Tick(now, dt, _ctx, outbox);
            _memory.Tick(now, dt, _ctx, outbox);
            _semanticMemory.Tick(now, dt, _ctx, outbox);
            _goal.Tick(now, dt, _ctx, outbox);
            _schedule.Tick(now, dt, _ctx, outbox);
            _values.Tick(now, dt, _ctx, outbox);
            _selfConcept.Tick(now, dt, _ctx, outbox);
            _interests.Tick(now, dt, _ctx, outbox);
            _socialComparison?.Tick(now, dt, _ctx, outbox);
            _bereavement?.Tick(now, dt, _ctx, outbox);
            _economy?.Tick(now, dt, _ctx, outbox);

            // Refresh so the SDT need-appraisal layer reads THIS tick's goal/relationship state
            // (it derives from the committed snapshot, not live engine fields).
            RefreshSnapshot();
            _needAppraisal?.Tick(now, dt, _ctx);

            // Final snapshot after all Phase B engines complete (now including the need appraisal).
            RefreshSnapshot();

            // Phase C: self-deliver — character reacts to its own Phase B events
            var toPublish = new EventCollector();
            SelfDeliver(outbox, toPublish);
            // Self-delivery can still mutate engine state (for example interaction outcomes feeding relationships).
            RefreshSnapshot();

            // Publish events produced during Phase B (other characters receive them next tick)
            PublishOutbox(toPublish);

            LogState();
        }

        /// <inheritdoc/>
        public void RestoreSnapshot(EnginesSnapshot snapshot, WDateOnly today = default)
        {
            Snapshot = snapshot;
            _ctx.Snapshot = snapshot;

            if (today != default)
            {
                _physio.RestoreState(snapshot.Physiology, today);
            }
            else
            {
                _physio.RestoreState(snapshot.Physiology);
            }

            _psych.RestoreState(snapshot.Psychology);
            _behavior.RestoreState(snapshot.Behavior);
            _interact.RestoreState(snapshot.InteractionSurface);
            _relations.RestoreState(snapshot.Relationships);
            _memory.RestoreState(snapshot.Memory);
            _semanticMemory.RestoreState(snapshot.SemanticMemory ?? SemanticMemoryState.Empty);
            _goal.RestoreState(snapshot.Goals ?? GoalState.Empty);
            _schedule.RestoreState(snapshot.Schedule ?? DailyScheduleState.Empty);
            if (snapshot.Values is not null)
            {
                _values.RestoreState(snapshot.Values);
            }
            if (snapshot.SelfConcept is not null)
            {
                _selfConcept.RestoreState(snapshot.SelfConcept);
            }
            if (snapshot.Interests is not null)
            {
                _interests.RestoreState(snapshot.Interests);
            }
            if (snapshot.SocialComparison is not null)
            {
                _socialComparison?.RestoreState(snapshot.SocialComparison);
            }
            if (snapshot.Bereavement is not null)
            {
                _bereavement?.RestoreState(snapshot.Bereavement);
            }
            if (snapshot.Economy is not null)
            {
                _economy?.RestoreState(snapshot.Economy);
            }
        }

        /// <inheritdoc/>
        public void FlushInbox()
        {
            if (_inbox.IsEmpty)
            {
                return;
            }

            var outbox = new EventCollector();
            while (_inbox.TryDequeue(out var ev))
            {
                SafeHandle(ev, outbox);
            }

            // Rebuild snapshot so Snapshot.Relationships reflects the seeded edges.
            RefreshSnapshot();
        }

        #endregion IHuman — public API

        #region Phase A — Handle

        private void PhaseA_HandleScheduled(WDateTime now)
        {
            var due = _scheduler.Due(now);
            if (due is null)
            {
                return;
            }

            var outbox = new EventCollector();
            foreach (var (_, action) in due)
            {
                try
                {
                    action(_ctx, outbox);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "[{Human}] ScheduledAction threw.", Id.Value);
                }
            }

            Deliver(outbox);
        }

        private void PhaseA_HandleInbox()
        {
            if (_inbox.IsEmpty)
            {
                return;
            }

            var outbox = new EventCollector();
            while (_inbox.TryDequeue(out var ev))
            {
                SafeHandle(ev, outbox);
            }

            Deliver(outbox);
        }

        #endregion Phase A — Handle

        #region Phase C — SelfDeliver

        private void SelfDeliver(IEventCollector collector, IEventCollector toPublish)
        {
            const int maxPasses = 8;
            var pass = 0;
            var localOutbox = new EventCollector();

            while (pass++ < maxPasses)
            {
                var events = collector.Drain();
                if (events.Count == 0)
                {
                    break;
                }

                foreach (var ev in events)
                {
                    toPublish.Add(ev);
                    SafeHandle(ev, localOutbox);
                }

                var secondary = localOutbox.Drain();
                foreach (var ev in secondary)
                {
                    collector.Add(ev);
                }
            }
        }

        #endregion Phase C — SelfDeliver

        #region Private helpers

        private void SafeHandle(IDomainEvent ev, IEventCollector outbox)
        {
            try { _physio.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Physiology.Handle failed.", Id.Value); }
            try { _psych.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Psychology.Handle failed.", Id.Value); }
            try { _behavior.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Behavior.Handle failed.", Id.Value); }
            try { _interact.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Interactions.Handle failed.", Id.Value); }
            try { _relations.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Relationships.Handle failed.", Id.Value); }
            try { _memory.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Memory.Handle failed.", Id.Value); }
            try { _semanticMemory.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] SemanticMemory.Handle failed.", Id.Value); }
            if (_objectInteraction is not null) try { _objectInteraction.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] ObjectInteraction.Handle failed.", Id.Value); }
            try { _goal.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Goal.Handle failed.", Id.Value); }
            try { _schedule.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Schedule.Handle failed.", Id.Value); }
            try { _values.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Values.Handle failed.", Id.Value); }
            try { _selfConcept.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] SelfConcept.Handle failed.", Id.Value); }
            try { _interests.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Interests.Handle failed.", Id.Value); }
            try { _socialComparison?.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] SocialComparison.Handle failed.", Id.Value); }
            try { _bereavement?.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Bereavement.Handle failed.", Id.Value); }
            try { _economy?.Handle(ev, _ctx, outbox); } catch (Exception ex) { _log.LogError(ex, "[{Human}] Economy.Handle failed.", Id.Value); }

            // Acquire action slots when this character commits an action.
            // AcquireOrReplace: if the channel is already occupied, the new action wins —
            // BehaviorEngine ran full arbitration and its decision is authoritative.
            if (ev is ActionCommitted committed && committed.Human == Id)
            {
                var mask = ActionSlotMaskResolver.Get(committed.ActionName, committed.ObjectInteraction);
                _slots.AcquireOrReplace(committed.ActionName, mask, committed.OccurredAt, committed.Duration);
            }
        }

        private void Deliver(IEventCollector collector)
        {
            const int maxPasses = 8;
            var pass = 0;
            var toPublish = new EventCollector();

            while (pass++ < maxPasses)
            {
                var events = collector.Drain();
                if (events.Count == 0)
                {
                    break;
                }

                foreach (var ev in events)
                {
                    toPublish.Add(ev);
                    SafeHandle(ev, collector);
                }
            }

            if (pass > maxPasses && collector.Drain().Count > 0)
            {
                _log.LogWarning("[{Human}] Deliver: maxPasses={Max} reached, events discarded!", Id.Value, maxPasses);
            }

            PublishOutbox(toPublish);
        }

        private void PublishOutbox(IEventCollector collector)
        {
            var events = collector.Drain();
            _lastOutboxAccumulator.AddRange(events);

            foreach (var ev in events)
            {
                try
                {
                    _bus.Publish(ev);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "[{Human}] EventBus.Publish failed for {EventType}.", Id.Value, ev.GetType().Name);
                }
            }
        }

        /// <summary>
        /// Rebuilds the externally visible snapshot from the current live engine states.
        /// Called after both Phase B and Phase C so consumers see the final state of the tick.
        /// </summary>
        private void RefreshAppearance()
        {
            var exactAge = ExactAgeYears();
            var growth = Generation.GrowthProfile.Of(Snapshot.Physiology, Biology, _physio.Config);
            _projectedAppearance = Generation.AppearanceProjector.Project(_geneticBlueprint, exactAge, growth);
            double? growthBmi = null;
            if (exactAge < Generation.GrowthReference.AdultAgeYears && Snapshot.Physiology.EnergyReserve is null)
            {
                // The child keeps the BMI percentile of its build (read against the adult table) once the first two years have settled it.
                var constitutionZ = Generation.GrowthReference.BmiZ(Biology, Generation.GrowthReference.AdultAgeYears, Traits.AppearanceProjector.ConstitutionBmi(_projectedAppearance, Biology));
                growthBmi = Generation.GrowthReference.Bmi(Biology, Math.Max(0.0, Generation.GrowthReference.MaturationAge(exactAge, growth.TimingYears, growth.Velocity, growth.SpurtCentreYears)), constitutionZ * Generation.GrowthReference.PercentileShare(exactAge));
            }

            var view = Traits.AppearanceProjector.Compute(_projectedAppearance, Snapshot.Physiology, Biology, Snapshot.Physiology.Aging, growthBmi, exactAge);
            _ctx.BodyMassKg = view.WeightKg - view.PregnancyMassKg;
            _ctx.HeightCm = _projectedAppearance.Body.Proportions.HeightCm;
            _ctx.BodyFatFraction = view.BodyFatPct / 100.0;
        }

        private void DetectLifeStageTransition(WDateTime now, IEventCollector outbox)
        {
            var ageYears = AgeYearsAt(now);
            var stadium = StadiumResolver.Resolve(Math.Max(0, ageYears));

            if (_lastStadium is { } prev && prev != stadium)
            {
                outbox.Add(new LifeStageTransitionOccurred(now, Id, prev, stadium));

                using (_log.BeginCharacterScope(Id.Value, nameof(OrchestratedHuman)))
                {
                    _log.LifeStageTransition(Id.Value.ToString(), prev.ToString(), stadium.ToString());
                }
            }

            _lastStadium = stadium;
        }

        private int AgeYearsAt(WDateTime now)
        {
            var today = now.Date;
            var birth = Identity.BirthDate;
            var age = today.Year - birth.Year;
            if (today.Month < birth.Month || (today.Month == birth.Month && today.Day < birth.Day))
            {
                age--;
            }
            return age;
        }

        private void RefreshSnapshot()
        {
            RefreshAppearance();
            var prev = Snapshot;
            Snapshot = new EnginesSnapshot(
                _physio.State,
                _psych.State,
                _behavior.State,
                _interact.State,
                _relations.State,
                _memory.State,
                _semanticMemory.State,
                AmbientTemperature: prev.AmbientTemperature,
                AltitudeMeters: prev.AltitudeMeters,
                Celestial: prev.Celestial,
                Goals: _goal.State,
                Schedule: _schedule.State,
                Values: _values.State,
                SelfConcept: _selfConcept.State,
                Interests: _interests.State,
                SocialComparison: _socialComparison?.State,
                NeedAppraisal: _needAppraisal?.State,
                SocietalStatus: prev.SocietalStatus,
                HierarchyStability: prev.HierarchyStability,
                Bereavement: _bereavement?.State,
                Economy: _economy?.State);

            _ctx.Snapshot = Snapshot;
        }

        /// <inheritdoc/>
        public void SetAmbientContext(double ambientTempC, CelestialContext? celestial)
        {
            Snapshot = Snapshot with
            {
                AmbientTemperature = ambientTempC,
                Celestial = celestial,
            };
            _ctx.Snapshot = Snapshot;
        }

        /// <inheritdoc/>
        public void SetSocietalStatus(Engines.Status.SocietalStatus status, double hierarchyStability)
        {
            Snapshot = Snapshot with
            {
                SocietalStatus = status,
                HierarchyStability = hierarchyStability,
            };
            _ctx.Snapshot = Snapshot;
        }

        /// <inheritdoc/>
        public void CaptureInitialState()
        {
            _initialSnapshot = Snapshot;
            _initialIdentity = Identity;
        }

        /// <inheritdoc/>
        public void ResetToInitialState(WDateTime now)
        {
            Identity = _initialIdentity;
            _ctx.Identity = Identity;

            _scheduler.Clear();
            while (_inbox.TryDequeue(out _)) { }
            _lastOutboxAccumulator.Clear();
            _slots.Clear();
            _behaviorAccumulated = WTimeSpan.Zero;
            _lastStadium = null;

            RestoreSnapshot(_initialSnapshot, now.Date);

            // The scheduler was emptied, so the routine is registered again from the restored occupation.
            if (_initialSnapshot.Schedule is { } routine)
            {
                _schedule.SeedFromOccupation(routine.Occupation, Personality, now, _scheduler, Id);
            }

            RefreshAppearance();
        }

        /// <inheritdoc/>
        public void SetHomeLocation(string? locationId)
        {
            Identity = Identity with { HomeLocationId = locationId };
            _ctx.Identity = Identity;
        }

        /// <inheritdoc/>
        public void ChangeOccupation(string? newOccupationId)
        {
            _schedule.SeedFromOccupation(
                newOccupationId,
                Personality,
                WDateTime.Now,
                _scheduler,
                Id);
        }

        /// <inheritdoc/>
        public void SetLastName(IHuman partner)
        {
            if (_ctx.Snapshot.Relationships.Edges is not null)
            {
                _ctx.Snapshot.Relationships.Deconstruct(out var edges);
                if (edges.Count == 0)
                {
                    return;
                }
                var partnerId = edges.First(edge => edge.Value.KinRole == KinRole.Partner && edge.Key == partner.Id);
                if (partnerId.Key != partner.Id)
                {
                    return;
                }
                Identity = Identity with { LastName = partner.Identity.LastName };
                _ctx.Identity = Identity;
            }
        }

        private void LogState()
        {
            var s = Snapshot;

            // Snapshots must be logged inside a character scope so that PersonId
            // is set on the log entry. Without it the log reader cannot attribute
            // these events to the correct character (they land in Characters.jsonl
            // with PersonId=null and are filtered out by the reader).
            using (_log.BeginCharacterScope(Id.Value, nameof(OrchestratedHuman)))
            {
                _log.PhysiologySnapshot(
                    Id.Value.ToString(),
                    s.Physiology.Energy, s.Physiology.Hunger, s.Physiology.Thirst,
                    s.Physiology.Pain, s.Physiology.SleepDebtHours,
                    s.Physiology.BodyTempDelta, s.Physiology.ImmuneLoad,
                    s.Physiology.AllostaticLoad, s.Physiology.CortisolLevel,
                    s.Physiology.Testosterone?.Level ?? 0,
                    s.Physiology.Nutrition?.Calories ?? 80, s.Physiology.Nutrition?.VitaminD ?? 80,
                    s.Physiology.Nutrition?.Iron ?? 80, s.Physiology.Nutrition?.Protein ?? 80,
                    s.Physiology.Nutrition?.BloodGlucoseLevel ?? 80,
                    s.Physiology.Aging?.GreyFraction ?? 0, s.Physiology.Aging?.WrinkleScore ?? 0,
                    s.Physiology.Aging?.HairDensity ?? 1, s.Physiology.Aging?.MuscleMassFraction ?? 1,
                    s.Physiology.Aging?.BoneDensity ?? 1,
                    s.Physiology.EnergyReserve?.FatKg ?? 0, s.Physiology.EnergyReserve?.LeanKg ?? 0,
                    s.Physiology.EnergyReserve is { } reserve ? EnergyMath.Bmi(reserve, _ctx.HeightCm) : 0,
                    s.Physiology.GutKcal, s.Physiology.EatenKcalTotal, s.Physiology.AbsorbedKcalTotal, s.Physiology.SpentKcalTotal, s.Physiology.RestingKcalTotal,
                    s.Physiology.EnergyReserve?.FatReferenceKg ?? 0,
                    EnergyMath.StarvationRiskPerHour(s.Physiology.EnergyReserve, _ctx.HeightCm > 0.0 ? _ctx.HeightCm : _physio.Config.ReferenceHeightCm, Biology == SexBiology.Female, _physio.Config),
                    s.Physiology.Aging?.AgeYears ?? 0);

                // Only log the cycle while it is active — logging Phase:Paused every tick for
                // males/menopausal/pregnant characters is pure noise (and would draw spurious
                // libido/symptom lines during pauses).
                if (s.Physiology.Cycle is { Phase: not CyclePhase.Paused } c)
                {
                    _log.PhysiologyCycle(Id.Value.ToString(), c.Phase.ToString(), c.DayInCycle,
                        c.LibidoMod, c.OvulationWindow, c.SymptomPain, c.SymptomBloat,
                        c.SymptomBreastTender, c.PmddActive);

                    _log.HormoneSnapshot(Id.Value.ToString(), c.Estradiol, c.Progesterone);
                }

                var mot = s.Psychology.Motivations;
                _log.PsychologySnapshot(
                    Id.Value.ToString(),
                    s.Psychology.DominantEmotion.ToString(),
                    s.Psychology.Valence, s.Psychology.Arousal, s.Psychology.Dominance,
                    s.Psychology.Stress, s.Psychology.CognitiveLoad,
                    s.Psychology.MoodBaseline,
                    mot?.NeedSocial ?? 50, mot?.NeedIntimacy ?? 50, mot?.NeedAchievement ?? 50,
                    mot?.NeedCare ?? 50, mot?.NeedSafety ?? 50, mot?.SicknessWithdraw ?? false);

                var plan = s.Behavior.CurrentPlan;
                var intent = s.Behavior.ActiveIntent;
                _log.BehaviorSnapshot(
                    Id.Value.ToString(),
                    plan?.Name ?? "—",
                    s.Behavior.NeedRest, s.Behavior.NeedFood, s.Behavior.NeedWater,
                    s.Behavior.NeedBelonging, s.Behavior.NeedCompetence, s.Behavior.NeedIntimacy,
                    intent?.Kind.ToString() ?? "None", intent?.Strength ?? 0, intent?.Commitment ?? 0);

                if (plan is not null)
                {
                    _log.BehaviorPlan(
                        Id.Value.ToString(),
                        plan.Name, plan.Start.ToString(), plan.ExpectedDuration.ToString(), plan.Utility);
                }

                // Self-concept (esteem, ideal/perceived discrepancy, perceived vs ideal Big Five).
                // Slow, stable scalars — a believability identity time series.
                if (s.SelfConcept is { } sc)
                {
                    _log.SelfConceptSnapshot(
                        Id.Value.ToString(),
                        sc.SelfEsteem, sc.SelfDiscrepancy,
                        sc.PerceivedOpenness, sc.PerceivedConscientiousness, sc.PerceivedExtraversion,
                        sc.PerceivedAgreeableness, sc.PerceivedNeuroticism,
                        sc.IdealExtraversion, sc.IdealAgreeableness, sc.IdealConscientiousness);
                }

                // RIASEC interest profile — current vs baseline drift; logged per-tick.
                if (s.Interests is { } intr)
                {
                    var cur = intr.Current;
                    var bas = intr.Baseline;
                    _log.InterestsSnapshot(
                        Id.Value.ToString(),
                        cur.Realistic, cur.Investigative, cur.Artistic,
                        cur.Social, cur.Enterprising, cur.Conventional,
                        bas.Realistic, bas.Investigative, bas.Artistic,
                        bas.Social, bas.Enterprising, bas.Conventional);
                }

                // Schwartz Basic Human Values — current vs baseline drift; logged per-tick.
                if (s.Values is { } vals)
                {
                    var curV = vals.Current;
                    var basV = vals.Baseline;
                    _log.ValuesSnapshot(
                        Id.Value.ToString(),
                        curV.Benevolence, curV.Universalism, curV.SelfDirection, curV.Stimulation, curV.Hedonism,
                        curV.Achievement, curV.Power, curV.Security, curV.Conformity, curV.Tradition,
                        basV.Benevolence, basV.Universalism, basV.SelfDirection, basV.Stimulation, basV.Hedonism,
                        basV.Achievement, basV.Power, basV.Security, basV.Conformity, basV.Tradition);
                }

                // Dark Core (D-factor) — snapshot per-tick when the profile is present.
                // Characters generated before Stage 3 have a null DarkCore; skip them.
                if (Personality.DarkCore is { } dc)
                {
                    _log.DarkCoreSnapshot(
                        Id.Value.ToString(),
                        dc.DarkCore, dc.JustifyingBeliefs);
                }

                // SDT basic-need appraisal (Stage 4 Subsystem E) — Competence/Relatedness/Autonomy
                // satisfaction & frustration plus the global balance. Characters created before this
                // feature have a null NeedAppraisal; skip them.
                if (s.NeedAppraisal is { } na)
                {
                    _log.NeedAppraisalSnapshot(
                        Id.Value.ToString(),
                        na.Competence.Satisfaction, na.Competence.Frustration,
                        na.Relatedness.Satisfaction, na.Relatedness.Frustration,
                        na.Autonomy.Satisfaction, na.Autonomy.Frustration,
                        na.GlobalBalance);
                }
            }
        }

        #endregion Private helpers

        #region Object overrides

        /// <inheritdoc/>
        public override bool Equals(object? obj)
            => obj is IHuman other && Id == other.Id;

        /// <inheritdoc/>
        public override int GetHashCode()
            => Id.GetHashCode();

        /// <inheritdoc/>
        public override string ToString()
        {
            var fname = Identity.FirstName.Original;
            if (this.Biology == SexBiology.Female)
            {
                return string.Join(" ", fname, this.Identity.LastName.Female);
            }

            return string.Join(" ", fname, this.Identity.LastName.Male);
        }

        /// <summary>
        /// Compares by the age.
        /// </summary>
        /// <param name="other"></param>
        /// <returns></returns>
        public int CompareTo(IHuman? other)
        {
            if (other is null)
            {
                return 0;
            }

            return this.Age.CompareTo(other.Age);
        }

        #endregion Object overrides
    }
}
