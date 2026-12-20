// DefaultSceneOrchestrator.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.World.Simulation
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Attraction;
    using GameEngineTools.Characters.Engines.Behavior;
    using GameEngineTools.Characters.Engines.Bereavement;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Memory;
    using GameEngineTools.Characters.Engines.Objects;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Relationships;
    using GameEngineTools.Characters.Engines.Reputation;
    using GameEngineTools.Characters.Engines.SemanticMemory;
    using GameEngineTools.Characters.Engines.Status;
    using GameEngineTools.Characters.Hosting;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.Logging;
    using GameEngineTools.World.Location;
    using GameEngineTools.World.Movement;
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Utils.Time;
    using GameEngineTools.World.Work;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using static GameEngineTools.Characters.Engines.ActionNames;

    /// <summary>
    /// Default social orchestration layer for <c>SimulationScene.OnTick</c>.
    /// Encapsulates first-impression firing, NPC movement routing, reach-out routing,
    /// and organic micro-positive generation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this class exists:</b><br/>
    /// Without this class, every consumer of GET (Unity, GameSandbox, test harnesses)
    /// would have to re-implement — and re-optimise — the same social orchestration
    /// logic. <see cref="DefaultSceneOrchestrator"/> provides a ready-made, correctly
    /// optimised implementation that can be used as-is or replaced entirely.
    /// </para>
    /// <para>
    /// <b>Usage:</b>
    /// <code>
    /// var orchestrator = new DefaultSceneOrchestrator(...);
    ///
    /// var scene = new SimulationScene(clock, new SimulationSceneOptions
    /// {
    ///     OnTick = orchestrator.OnTick
    /// }, lodRuntime);
    /// </code>
    /// </para>
    /// <para>
    /// <b>What this class does NOT handle:</b>
    /// <list type="bullet">
    ///   <item>Family bond creation on birth — use <c>FamilyOrchestrator</c> or handle in your GameManager.</item>
    ///   <item>Scenario scripting (e.g. "move player to castle on day 16") — belongs in your OnTick extension.</item>
    ///   <item>Diary / narrative export — belongs in the consuming application.</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>LOD behaviour:</b><br/>
    /// The orchestrator reads <see cref="ICognitiveResolutionLevelRuntime"/> each tick.
    /// <c>DynamicReachOutRouting</c> and <c>OrganicMicroPositives</c> are skipped for
    /// <see cref="CognitiveResolutionLevel.Background"/> characters — they lack the
    /// cognitive capacity modelled by <c>Coarse</c> perception. First impressions and
    /// movement routing run for all characters regardless of LOD.
    /// </para>
    /// <para>
    /// <b>Performance:</b><br/>
    /// <see cref="FireFirstImpressions"/> uses an internal saturation cache
    /// (<c>_fullyMetLocations</c>) to skip the O(k²) perception scan for locations
    /// where every co-located pair has already met. Call <see cref="InvalidateLocation"/>
    /// whenever you place a new character into a location outside the orchestrator
    /// (e.g. when handling a <c>ChildBorn</c> event).
    /// </para>
    /// <para>
    /// <b>DI registration:</b><br/>
    /// Register as <c>Transient</c> — one instance per scene. Each instance owns its
    /// own saturation cache and reusable buffers.
    /// </para>
    /// </remarks>
    public sealed class DefaultSceneOrchestrator
    {
        #region Private fields

        private readonly IAttractionCalculator _attractionCalculator;
        private readonly ILocationService _locationService;
        private readonly IPerceptionFidelityPolicy _perceptionPolicy;
        private readonly CharacterPerceptionOptions _perceptionOptions;
        private readonly ICognitiveResolutionLevelRuntime _lodRuntime;
        private readonly WorldMap _worldMap;
        private readonly IMovementSpeedProvider _speedProvider;
        private readonly Random _rng;
        private readonly ILogger<DefaultSceneOrchestrator> _log;

        /// <summary>
        /// Tracks location ids where every perceivable pair of co-located characters
        /// has already formed a first impression. Skipping the O(k²) scan for these
        /// locations is the primary performance optimisation for large background scenes.
        /// Invalidated by <see cref="InvalidateLocation"/> and internally by
        /// <see cref="RouteMoveTo"/> on every character arrival.
        /// </summary>
        private readonly HashSet<string> _fullyMetLocations = new(StringComparer.Ordinal);

        /// <summary>
        /// Reusable buffer for the LOD-gated social character subset.
        /// Pre-allocated once; cleared and refilled on every <see cref="OnTick"/> call
        /// to avoid per-substep heap allocations.
        /// </summary>
        private readonly List<IHuman> _socialCharsBuffer = new();

        /// <summary>
        /// Optional world object provider used to locate food and drink objects
        /// across the scene when routing <c>MoveTo:Food</c> and <c>MoveTo:Drink</c> actions.
        /// <c>null</c> disables object-category movement routing.
        /// </summary>
        private readonly IWorldObjectProvider _objectProvider;

        /// <summary>Tunable scalar parameters for this orchestrator instance.</summary>
        private readonly SceneOrchestratorOptions _options;

        /// <summary>
        /// Optional scene-level community reputation aggregate. When non-null, the orchestrator
        /// folds witnessed <see cref="ThirdPartyActionObserved"/> acts into it each tick and seeds
        /// a newcomer's first impression with the locale's standing reputation of the target.
        /// <c>null</c> disables community reputation entirely (per-observer edges are unaffected).
        /// </summary>
        private readonly CommunityReputationLedger? _reputationLedger;

        /// <summary>
        /// Optional scene-level social-status aggregate. When non-null, the orchestrator folds the
        /// per-observer <c>PerceivedDominance</c>/<c>PerceivedPrestige</c> edges into an emergent
        /// per-agent <see cref="GameEngineTools.Characters.Engines.Status.SocietalStatus"/> each tick,
        /// pushes it into every character (status×stability stress in Psychology), and biases reach-out
        /// target selection by deference. <c>null</c> disables the social-hierarchy subsystem.
        /// </summary>
        private readonly Characters.Engines.Status.StatusLedger? _statusLedger;

        /// <summary>Characters seen dead (a <see cref="CharacterDied"/> in their outbox); excluded from every social/movement step.</summary>
        private readonly HashSet<HumanId> _dead = new();

        /// <summary>Reused list of the living characters for one <see cref="OnTick"/>.</summary>
        private readonly List<IHuman> _livingBuffer = new();

        /// <summary>The time of each infant's last routed milk request, so a request is routed once.</summary>
        private readonly Dictionary<HumanId, WDateTime> _nursedAt = new();

        /// <summary>The running care day of each toddler, logged as one summary line when the world day changes.</summary>
        private readonly Dictionary<HumanId, ToddlerCareDay> _toddlerCareDay = new();

        /// <summary>What each toddler has been given in total.</summary>
        private readonly Dictionary<HumanId, ToddlerCareTotals> _toddlerCare = new();

        /// <summary>Infants without a living mother; nobody keeps them in place, so they may walk to water themselves.</summary>
        private readonly HashSet<HumanId> _orphanedInfants = new();

        /// <summary>Deaths already routed to mourners — prevents re-delivering bereavement every tick.</summary>
        private readonly HashSet<HumanId> _bereavementRouted = new();

        /// <summary>
        /// Optional mutable world-object provider used for physical burial: a corpse is spawned at the
        /// place of death and converted into a grave once interred. <c>null</c> disables physical burial
        /// (the abstract funeral mechanic still runs).
        /// </summary>
        private readonly Objects.IMutableWorldObjectProvider? _mutableObjects;

        /// <summary>Deaths whose corpse has already been spawned — avoids duplicate corpses.</summary>
        private readonly HashSet<HumanId> _corpseSpawned = new();

        /// <summary>
        /// Optional Relationships configuration, read for the transference subsystem's thresholds
        /// and sex-weighting (Topic C: <see cref="RelationshipsConfig.SignificantOtherCommitmentThreshold"/>,
        /// <see cref="RelationshipsConfig.TransferenceActivationThreshold"/>, etc.). <c>null</c> disables
        /// transference entirely (default — preserves legacy behavior); significant-other imprint
        /// capture still requires this to compute resemblance weighting.
        /// </summary>
        private readonly RelationshipsConfig? _relationshipsConfig;

        /// <summary>
        /// Speaker-side dialogue planner: turns a chosen relational act into a fully-specified
        /// <see cref="SpeechAct"/> (register, directness, speaker/addressee) for the reach-out path.
        /// Defaults to a <see cref="Dialogue.Planning.DefaultSpeechActPlanner"/> when not injected.
        /// </summary>
        private readonly Dialogue.Planning.ISpeechActPlanner _speechActPlanner;

        /// <summary>
        /// Tracks ongoing conversations so a reach-out toward someone mid-exchange becomes a
        /// turn-taking response (adjacency pair) rather than a fresh topic (dialogue model B).
        /// </summary>
        private readonly Dialogue.Conversation.ConversationCoordinator _conversation;

        // Only names things in the words of a request (player-facing text); null leaves a request unnamed.
        private readonly WorkCatalog? _workCatalog;

        /// <summary>Unmet need (0–100: care / hunger / thirst) at/above which a reach-out becomes a request (first heuristic).</summary>
        private const double RequestNeedThreshold = 55.0;

        /// <summary>
        /// Renders the words a character says, for <see cref="CoreLog.SpeechActUttered"/> and the
        /// observer UI. Player-facing only — the text never re-enters simulation state.
        /// </summary>
        /// <remarks>
        /// Built lazily and shared: the realizer is stateless, and standing up GM's grammar services is
        /// worth doing once rather than per utterance.
        /// </remarks>
        private static readonly Lazy<Dialogue.Realization.ISpeechActRealizer> LazyActRealizer = new(() =>
        {
            var grammar = Grammar.Czech.CzechGrammarServiceFactory
                .AddCzechGrammarServices(new ServiceCollection())
                .BuildServiceProvider();

            return new Dialogue.Realization.CzechSpeechActRealizer(
                grammar.GetRequiredService<Grammar.Czech.Services.CzechSentenceBuilder>(),
                grammar.GetRequiredService<Grammar.Czech.Services.CzechWordFormComposer>());
        });

        /// <summary>
        /// Characters currently travelling between locations, keyed by id. Populated only when
        /// <see cref="SceneOrchestratorOptions.EnableTravelTime"/> is enabled: a <c>MoveTo:*</c>
        /// records the destination and arrival time here instead of relocating instantly, and the
        /// character is committed to that trip (further <c>MoveTo</c> actions are ignored) until
        /// <see cref="RouteMoveTo"/> sees <c>now &gt;= ArriveAt</c> and places them.
        /// </summary>
        private readonly Dictionary<HumanId, TransitState> _inTransit = new();

        /// <summary>A pending arrival: where the traveller is headed and when they get there.</summary>
        private readonly record struct ToddlerCareDay(long DayIndex, HumanId Caregiver = default, bool ByMother = false, int Requests = 0, double MilkKcal = 0.0, double FoodKcal = 0.0, double WaterL = 0.0);

        private readonly record struct TransitState(string Origin, string Destination, WDateTime DepartAt, WDateTime ArriveAt);

        /// <summary>A resolved move destination together with the distance to travel to it.</summary>
        private readonly record struct MoveTarget(string LocationId, double DistanceMeters);

        #endregion Private fields

        #region Constructor

        /// <summary>
        /// Creates a new <see cref="DefaultSceneOrchestrator"/>.
        /// All dependencies are mandatory — the orchestrator does not provide fallbacks.
        /// </summary>
        /// <param name="attractionCalculator">Shared attraction calculator singleton.</param>
        /// <param name="locationService">Location service for placement and co-location queries.</param>
        /// <param name="perceptionPolicy">Runtime perception fidelity policy (LOD-backed).</param>
        /// <param name="perceptionOptions">Noise and crowding thresholds for perception tiers.</param>
        /// <param name="lodRuntime">Runtime LOD registry used to gate social functions.</param>
        /// <param name="worldMap">World adjacency graph for movement routing.</param>
        /// <param name="speedProvider">Provides movement speed in metres per minute.</param>
        /// <param name="rng">Random source shared across all orchestration methods.</param>
        /// <param name="log">Logger for reach-out diagnostics and movement warnings.</param>
        /// <param name="objectProvider">
        /// World object provider used to locate food and drink objects
        /// across the scene when routing <c>MoveTo:Food</c> and <c>MoveTo:Drink</c> actions.
        /// </param>
        /// <param name="options">Tunable scalar parameters (defaults preserve legacy behavior).</param>
        /// <param name="reputationLedger">
        /// Optional scene-level community reputation aggregate. When supplied, witnessed third-party
        /// acts feed it and newcomers' first impressions inherit the locale's reputation of the target.
        /// <c>null</c> disables community reputation (default — preserves legacy behavior).
        /// </param>
        public DefaultSceneOrchestrator(
            IAttractionCalculator attractionCalculator,
            ILocationService locationService,
            IPerceptionFidelityPolicy perceptionPolicy,
            CharacterPerceptionOptions perceptionOptions,
            ICognitiveResolutionLevelRuntime lodRuntime,
            WorldMap worldMap,
            IMovementSpeedProvider speedProvider,
            Random rng,
            ILogger<DefaultSceneOrchestrator> log,
            IWorldObjectProvider objectProvider,
            SceneOrchestratorOptions options,
            CommunityReputationLedger? reputationLedger = null,
            Characters.Engines.Status.StatusLedger? statusLedger = null,
            Objects.IMutableWorldObjectProvider? mutableObjects = null,
            RelationshipsConfig? relationshipsConfig = null,
            Dialogue.Planning.ISpeechActPlanner? speechActPlanner = null,
            Dialogue.Conversation.ConversationCoordinator? conversation = null,
            WorkCatalog? workCatalog = null)
        {
            _attractionCalculator = attractionCalculator;
            _locationService = locationService;
            _perceptionPolicy = perceptionPolicy;
            _perceptionOptions = perceptionOptions;
            _lodRuntime = lodRuntime;
            _worldMap = worldMap;
            _speedProvider = speedProvider;
            _rng = rng;
            _log = log;
            _objectProvider = objectProvider;
            _options = options;
            _reputationLedger = reputationLedger;
            _statusLedger = statusLedger;
            _mutableObjects = mutableObjects;
            _relationshipsConfig = relationshipsConfig;
            _speechActPlanner = speechActPlanner ?? new Dialogue.Planning.DefaultSpeechActPlanner();
            _conversation = conversation ?? new Dialogue.Conversation.ConversationCoordinator();
            _workCatalog = workCatalog;
        }

        #endregion Constructor

        #region Public API

        /// <summary>
        /// Main orchestration entry point. Assign this to
        /// <see cref="SimulationSceneOptions.OnTick"/> to activate the orchestrator.
        /// </summary>
        /// <remarks>
        /// Execution order per substep:
        /// <list type="number">
        ///   <item>LOD-gated character split — O(N), single pass.</item>
        ///   <item><see cref="FireFirstImpressions"/> — all chars, cache-optimised.</item>
        ///   <item><see cref="RouteMoveTo"/> — all chars.</item>
        ///   <item><see cref="DynamicReachOutRouting"/> — Nearby / Player chars only.</item>
        ///   <item><see cref="OrganicMicroPositives"/> — Nearby / Player chars only.</item>
        /// </list>
        /// </remarks>
        /// <param name="now">Current simulation time.</param>
        /// <param name="chars">All characters in the scene for this substep.</param>
        public void OnTick(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            // ── LOD-gated character split — single O(N) pass ──────────────────────
            // lodRuntime.Get() is an O(1) ConcurrentDictionary lookup.
            // We separate chars into two buckets here so downstream methods do not
            // each repeat the lodRuntime query.
            //
            // Background → first impressions + movement only.
            //              No active social initiative (ReachOut, MicroPositives).
            // Nearby/Player → full social participation.
            _socialCharsBuffer.Clear();

            // A dead character's outbox stays frozen on its last tick, so everything below except bereavement/burial
            // works on the living only; otherwise its last acts, moves and reputation events would re-fire every tick.
            _livingBuffer.Clear();
            foreach (var c in chars)
            {
                if (!_dead.Contains(c.Id))
                {
                    var justDied = c.LastOutbox.OfType<CharacterDied>().Any();
                    if (justDied || c.Snapshot.Physiology.Status == StatusType.Dead)
                    {
                        _dead.Add(c.Id);
                        if (!justDied)
                            _locationService.RemoveCharacter(c.Id); // reloaded dead: no death event to retire them through
                    }
                }

                if (_dead.Contains(c.Id))
                    continue;

                _livingBuffer.Add(c);
                if (_lodRuntime.Get(c.Id) != CognitiveResolutionLevel.Background)
                    _socialCharsBuffer.Add(c);
            }

            var living = _livingBuffer;

            // ── Community reputation ──────────────────────────────────────────────
            // Fold acts witnessed last tick into the scene ledger BEFORE first impressions,
            // so a newcomer met this tick already inherits the up-to-date local reputation.
            FoldReputationObservations(living);

            // ── Social status ─────────────────────────────────────────────────────
            // Recompute the emergent Dominance/Prestige consensus and push it into every character
            // so this tick's Psychology reads an up-to-date status×stability stress signal.
            FoldAndPushStatus(living);

            // ── Bereavement ───────────────────────────────────────────────────────
            // Route this/last tick's deaths to bonded survivors as grief onsets (+ abstract funerals).
            RouteBereavement(now, chars);

            // Physical burial: inter corpses with a co-located mourner and fire graveside visits.
            RouteBurial(now, chars);

            // Nursing: carry each infant's milk request to its mother, or tell the infant it has none.
            RouteNursing(now, chars, living);

            // ── Transference (Topic C) ────────────────────────────────────────────
            // Fold last tick's SignificantOtherThresholdCrossed events into full imprints before
            // this tick's FireFirstImpressions, so a newly-crossed threshold is available for
            // resemblance-checking against people met in a later substep.
            RouteSignificantOtherImprints(now, living);

            // ── Social functions ──────────────────────────────────────────────────
            FireFirstImpressions(now, living);
            RouteMoveTo(now, living);
            RouteToolRequests(now, living);
            RouteToolReturns(now, living);

            // Escort: a baby cannot walk anywhere alone, so after this tick's moves it stays at its caregiver's side.
            EscortBabies(chars, living);

            HandBackToOwners(now, living);
            NoticeOwnTools(now, living);
            PutAwayCarriedTools(now, living);
            ReportOverdueLoans(now, living);

            if (_socialCharsBuffer.Count > 0)
            {
                DynamicReachOutRouting(now, _socialCharsBuffer);
                OrganicMicroPositives(now, _socialCharsBuffer);
            }
        }

        /// <summary>
        /// Removes a location from the first-impression saturation cache.
        /// Call this whenever you place a new character into a location outside the
        /// orchestrator — for example when handling a <c>ChildBorn</c> event and
        /// placing the newborn at the mother's location.
        /// </summary>
        /// <param name="locationId">The location id to invalidate.</param>
        public void InvalidateLocation(string locationId)
            => _fullyMetLocations.Remove(locationId);

        /// <summary>Captures the death and trip bookkeeping for a world save.</summary>
        public Persistence.OrchestratorState CaptureState()
            => new(
                _dead.ToList(), _retired.ToList(), _bereavementRouted.ToList(), _corpseSpawned.ToList(),
                _inTransit.Select(kv => new Persistence.TransitEntry(
                    kv.Key, kv.Value.Origin, kv.Value.Destination, kv.Value.DepartAt, kv.Value.ArriveAt)).ToList());

        /// <summary>Replaces the death and trip bookkeeping with a saved one (first-impression flags are recomputed, not saved).</summary>
        public void RestoreState(Persistence.OrchestratorState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            _fullyMetLocations.Clear();
            _dead.Clear();
            _dead.UnionWith(state.Dead);
            _retired.Clear();
            _retired.UnionWith(state.Retired);
            _bereavementRouted.Clear();
            _bereavementRouted.UnionWith(state.BereavementRouted);
            _corpseSpawned.Clear();
            _corpseSpawned.UnionWith(state.CorpseSpawned);
            _inTransit.Clear();
            foreach (var t in state.Transits)
                _inTransit[t.Character] = new TransitState(t.Origin, t.Destination, t.DepartAt, t.ArriveAt);
        }

        /// <summary>
        /// Forgets all per-character and per-location state it owns or shares: deaths, trips, first-impression flags, the status and
        /// reputation ledgers, the conversation coordinator and the location service's dispatch cache. Character positions are left to the host. Call it together with
        /// <c>SimulationScene.ResetCharacters()</c> when the roster is replaced, so stale deaths, trips and
        /// "everyone here has met" flags do not leak into the new world.
        /// </summary>
        public void Reset()
        {
            _fullyMetLocations.Clear();
            _socialCharsBuffer.Clear();
            _livingBuffer.Clear();
            _dead.Clear();
            _retired.Clear();
            _bereavementRouted.Clear();
            _corpseSpawned.Clear();
            _inTransit.Clear();
            _statusLedger?.Clear();
            _reputationLedger?.Clear();
            _conversation.Reset();
            _locationService.ResetDispatchState();
        }

        #endregion Public API

        #region Community reputation

        /// <summary>
        /// Folds every <see cref="ThirdPartyActionObserved"/> act emitted in the previous tick into
        /// the scene-level <see cref="CommunityReputationLedger"/>, scoped to the actor's location.
        /// </summary>
        /// <remarks>
        /// One witnessed act fans out to one event per observer, so a more widely-witnessed act is
        /// folded more times — exactly the behaviour the Nowak–Sigmund spread term (<c>q</c>) models:
        /// reputation that more of the community holds. <see cref="ThirdPartyObservationType.IntimateAct"/>
        /// is reputation-neutral and is dropped inside <see cref="ReputationMath.UpdateScore"/>.
        /// No-op when no ledger is configured.
        /// </remarks>
        /// <param name="chars">All characters in the scene for this substep.</param>
        private void FoldReputationObservations(IReadOnlyList<IHuman> chars)
        {
            if (_reputationLedger is null)
                return;

            foreach (var c in chars)
            {
                foreach (var observed in c.LastOutbox.OfType<ThirdPartyActionObserved>())
                {
                    // Reputation is local: it accrues at the locale where the act was witnessed.
                    var locationId = _locationService.GetLocation(observed.Actor);
                    if (locationId is null)
                        continue;

                    _reputationLedger.Observe(observed.Actor, locationId, observed.Type, observed.OccurredAt);
                }
            }
        }

        /// <summary>Everyone else at the place of a tool loan act saw it: the subject's reputation there is folded once per witness, as for any witnessed act.</summary>
        private void WitnessToolAct(HumanId subject, HumanId other, ThirdPartyObservationType type, WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_reputationLedger is null || _locationService.GetLocation(subject) is not { } place)
            {
                return;
            }

            foreach (var witness in chars)
            {
                if (witness.Id != subject && witness.Id != other && _locationService.GetLocation(witness.Id) == place)
                {
                    _reputationLedger.Observe(subject, place, type, now);
                }
            }
        }

        #endregion Community reputation

        #region Social status

        /// <summary>
        /// Folds the current relationship graph into the <see cref="StatusLedger"/> and injects each
        /// character's emergent status + the local hierarchy stability back into them via
        /// <see cref="IHuman.SetSocietalStatus"/>. No-op when no ledger is configured.
        /// </summary>
        private void FoldAndPushStatus(IReadOnlyList<IHuman> chars)
        {
            if (_statusLedger is null)
                return;

            _statusLedger.Fold(chars.Select(c => (c.Id, c.Snapshot.Relationships.Edges)));

            var stability = _statusLedger.HierarchyStability();
            foreach (var c in chars)
                c.SetSocietalStatus(_statusLedger.Get(c.Id), stability);
        }

        #endregion Social status

        #region Bereavement

        /// <summary>
        /// Routes each freshly-detected <see cref="CharacterDied"/> to every bonded survivor as a
        /// <see cref="BereavementOnset"/>, then emits an abstract <see cref="FuneralHeld"/> for mourners
        /// who are co-located (a mourning gathering). Each death is routed once.
        /// </summary>
        /// <remarks>
        /// A survivor is a mourner when they hold an edge to the deceased that is either kin
        /// (<see cref="KinRole"/> ≠ <see cref="KinRole.None"/>) or close
        /// (<c>Closeness ≥ <see cref="SceneOrchestratorOptions.BereavementClosenessThreshold"/></c>).
        /// The lost-bond strength is the larger of Closeness and CommunalStrength.
        /// </remarks>
        private void RouteBereavement(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            foreach (var deceased in chars)
            {
                var death = deceased.LastOutbox.OfType<CharacterDied>().FirstOrDefault();
                if (death is null)
                    continue;

                if (!_bereavementRouted.Add(deceased.Id))
                {
                    RetireDeceased(deceased, now); // retry: the place of death may only now be resolvable
                    continue;
                }

                var mourners = new List<IHuman>();
                foreach (var survivor in chars)
                {
                    if (survivor.Id == deceased.Id || _dead.Contains(survivor.Id))
                        continue;

                    if (!IsMourner(survivor, deceased.Id, out var edge))
                        continue;

                    var bondStrength = Math.Max(edge.Closeness, edge.CommunalStrength);
                    survivor.ReceiveEvent(new BereavementOnset(
                        now, survivor.Id, deceased.Id, bondStrength, death.Cause, edge.KinRole));
                    mourners.Add(survivor);
                }

                EmitFunerals(now, deceased.Id, mourners);
                RetireDeceased(deceased, now);
            }
        }

        /// <summary>
        /// Spawns the corpse where the character died, then takes them off the map (location + transit) so they are no
        /// longer perceived, targeted or placed by a pending arrival. Retried each tick until the place of death is known.
        /// </summary>
        private void RetireDeceased(IHuman deceased, WDateTime now)
        {
            if (_retired.Contains(deceased.Id))
                return;

            if (_mutableObjects is not null && !_corpseSpawned.Contains(deceased.Id))
            {
                SpawnCorpse(deceased, now);
                if (!_corpseSpawned.Contains(deceased.Id))
                    return;
            }

            _locationService.RemoveCharacter(deceased.Id);
            _locationService.ForgetDispatchState(deceased.Id);
            _inTransit.Remove(deceased.Id);
            _retired.Add(deceased.Id);
        }

        /// <summary>Characters already removed from the map after death.</summary>
        private readonly HashSet<HumanId> _retired = new();

        /// <summary>Where a character is, or — in transit — the end of the road they are nearer to.</summary>
        private string? ResolvePlaceOfDeath(HumanId id, WDateTime now)
        {
            if (_locationService.GetLocation(id) is { } here)
                return here;

            if (_inTransit.TryGetValue(id, out var trip))
            {
                var total = (trip.ArriveAt - trip.DepartAt).Ticks;
                var elapsed = (now - trip.DepartAt).Ticks;
                var past = total > 0 && elapsed * 2 >= total;
                var place = past ? trip.Destination : trip.Origin;
                return string.IsNullOrEmpty(place) ? trip.Destination : place;
            }

            return null;
        }

        /// <summary>
        /// True when <paramref name="survivor"/> mourns <paramref name="deceasedId"/> — i.e. holds an edge
        /// toward them that is kin (any <see cref="KinRole"/>) or close enough
        /// (Closeness ≥ <see cref="SceneOrchestratorOptions.BereavementClosenessThreshold"/>).
        /// </summary>
        private bool IsMourner(IHuman survivor, HumanId deceasedId, out RelationshipEdge edge)
        {
            if (!survivor.Snapshot.Relationships.Edges.TryGetValue(deceasedId, out edge!))
                return false;

            return edge.KinRole != KinRole.None || edge.Closeness >= _options.BereavementClosenessThreshold;
        }

        /// <summary>Spawns a corpse object at the place of death (physical burial only; no-op without a mutable provider).</summary>
        private void SpawnCorpse(IHuman deceased, WDateTime now)
        {
            if (_mutableObjects is null || _corpseSpawned.Contains(deceased.Id))
                return;

            var location = ResolvePlaceOfDeath(deceased.Id, now);
            if (location is null)
                return;

            _corpseSpawned.Add(deceased.Id);
            _mutableObjects.AddObject(Objects.BurialObjects.Corpse(deceased.Id, location, deceased.ToString() ?? "Corpse"));
        }

        #endregion Bereavement

        #region Nursing

        /// <summary>
        /// Carries each living infant's <see cref="MilkRequested"/> and each weaned toddler's <see cref="ToddlerCareRequested"/> to its caregiver: the mother pays the energy of the milk,
        /// the child is fed and kept at the caregiver's side, or, when none is alive, it is told it is an orphan. A request is routed once.
        /// </summary>
        private void RouteNursing(WDateTime now, IReadOnlyList<IHuman> chars, IReadOnlyList<IHuman> living)
        {
            if (_toddlerCareDay.Count > 0)
            {
                FlushToddlerCareDays(now.Date.DayIndex);
            }

            foreach (var child in living)
            {
                var milk = 0.0;
                var food = 0.0;
                var water = 0.0;
                var toddler = false;
                var requestedAt = default(WDateTime);
                foreach (var e in child.LastOutbox)
                {
                    if (e is MilkRequested request)
                    {
                        milk += request.Kcal;
                        requestedAt = request.OccurredAt;
                    }
                    else if (e is ToddlerCareRequested care)
                    {
                        milk += care.MilkKcal;
                        food += care.FoodKcal;
                        water += care.WaterL;
                        toddler = true;
                        requestedAt = care.OccurredAt;
                    }
                }

                if (milk + food <= 0.0 || (_nursedAt.TryGetValue(child.Id, out var lastAt) && lastAt == requestedAt))
                {
                    continue;
                }

                _nursedAt[child.Id] = requestedAt;
                var caregiver = FindCaregiver(child, chars);
                // A nursing infant needs its mother's milk; only a weaned toddler can be fed by another parent.
                if (caregiver is null || _dead.Contains(caregiver.Id) || (!toddler && caregiver.Biology != SexBiology.Female))
                {
                    if (_orphanedInfants.Add(child.Id))
                    {
                        child.ReceiveEvent(new InfantOrphaned(now, child.Id));
                        using (_log.BeginCharacterScope(child.Id.Value, "SceneOrchestrator"))
                        {
                            _log.InfantOrphanRouted(child.Id.Value.ToString(), caregiver is null ? "MotherUnknown" : "MotherDead", caregiver?.Id.Value.ToString() ?? "-");
                        }
                    }

                    continue;
                }

                _orphanedInfants.Remove(child.Id);

                // Only a mother who nurses gives milk; another caregiver gives the same energy as food.
                var mother = caregiver.Biology == SexBiology.Female ? caregiver : null;
                if (mother is null)
                {
                    food += milk;
                    milk = 0.0;
                }

                if (milk > 0.0)
                {
                    child.ReceiveEvent(new MilkFed(now, child.Id, caregiver.Id, milk));
                    caregiver.ReceiveEvent(new LactationCost(now, caregiver.Id, child.Id, milk));
                }

                if (toddler)
                {
                    TallyToddlerCare(child.Id, caregiver, mother is not null, now.Date.DayIndex, milk, food, water);
                }

                if (food > 0.0 || water > 0.0)
                {
                    child.ReceiveEvent(new CareFed(now, child.Id, caregiver.Id, food, water));
                }

                KeepWithMother(child, caregiver);
            }
        }

        /// <summary>Adds a routed toddler request to the child's care day and totals; the log line comes when the day ends.</summary>
        private void TallyToddlerCare(HumanId child, IHuman caregiver, bool byMother, long dayIndex, double milk, double food, double water)
        {
            if (!_toddlerCare.TryGetValue(child, out var totals))
            {
                totals = new ToddlerCareTotals();
                _toddlerCare[child] = totals;
            }

            if (!_toddlerCareDay.TryGetValue(child, out var day) || day.DayIndex != dayIndex)
            {
                totals.Days++;
                day = new ToddlerCareDay(dayIndex);
            }

            day = day with { Caregiver = caregiver.Id, ByMother = byMother, Requests = day.Requests + 1, MilkKcal = day.MilkKcal + milk, FoodKcal = day.FoodKcal + food, WaterL = day.WaterL + water };
            _toddlerCareDay[child] = day;
            totals.MilkKcal += milk;
            totals.FoodKcal += food;
            totals.WaterL += water;
        }

        /// <summary>Logs and drops the care days that ended before the given world day.</summary>
        private void FlushToddlerCareDays(long dayIndex)
        {
            if (_toddlerCareDay.Count == 0)
            {
                return;
            }

            List<HumanId>? ended = null;
            foreach (var pair in _toddlerCareDay)
            {
                if (pair.Value.DayIndex < dayIndex)
                {
                    (ended ??= new List<HumanId>()).Add(pair.Key);
                }
            }

            if (ended is null)
            {
                return;
            }

            foreach (var child in ended)
            {
                var day = _toddlerCareDay[child];
                _toddlerCareDay.Remove(child);
                using (_log.BeginCharacterScope(child.Value, "SceneOrchestrator"))
                {
                    _log.ToddlerCareGiven(child.Value.ToString(), day.Caregiver.Value.ToString(), day.ByMother, day.Requests, day.MilkKcal, day.FoodKcal, day.WaterL);
                }
            }
        }

        /// <summary>The mother (living or dead) the infant holds a child-to-parent edge toward; failing a living one, another living parent; <c>null</c> when it has none.</summary>
        private IHuman? FindCaregiver(IHuman child, IReadOnlyList<IHuman> chars)
        {
            IHuman? mother = null;
            IHuman? other = null;
            foreach (var candidate in chars)
            {
                if (!child.Snapshot.Relationships.Edges.TryGetValue(candidate.Id, out var edge) || edge.KinRole != KinRole.Child)
                {
                    continue;
                }

                if (candidate.Biology == SexBiology.Female)
                {
                    mother ??= candidate;
                }
                else if (!_dead.Contains(candidate.Id))
                {
                    other ??= candidate;
                }
            }

            return mother is not null && !_dead.Contains(mother.Id) ? mother : other ?? mother;
        }

        /// <summary>Places the nursing infant where its mother is (also a newborn born while she was unplaced), unless either is travelling.</summary>
        private void KeepWithMother(IHuman child, IHuman mother)
        {
            if (_inTransit.ContainsKey(child.Id) || _inTransit.ContainsKey(mother.Id))
            {
                return;
            }

            var motherLocation = _locationService.GetLocation(mother.Id);
            var childLocation = _locationService.GetLocation(child.Id);
            if (motherLocation is not null && childLocation != motherLocation)
            {
                _locationService.MoveCharacter(child.Id, motherLocation);
                _fullyMetLocations.Remove(motherLocation);
                using (_log.BeginCharacterScope(child.Id.Value, "SceneOrchestrator"))
                {
                    _log.NewbornPlacedWithMother(child.Id.Value.ToString(), mother.Id.Value.ToString(), childLocation ?? "unplaced", motherLocation);
                }
            }
        }

        /// <summary>Keeps every living Baby-stage child where its escort is, between feedings too; a child with no escort stays where it is.</summary>
        private void EscortBabies(IReadOnlyList<IHuman> chars, IReadOnlyList<IHuman> living)
        {
            foreach (var child in living)
            {
                if (child.Stadium != StadiumType.Baby || _inTransit.ContainsKey(child.Id))
                {
                    continue;
                }

                var escort = FindEscort(child, chars);
                if (escort is null || _inTransit.ContainsKey(escort.Id))
                {
                    continue;
                }

                var escortLocation = _locationService.GetLocation(escort.Id);
                if (escortLocation is not null && _locationService.GetLocation(child.Id) != escortLocation)
                {
                    _locationService.MoveCharacter(child.Id, escortLocation);
                    _fullyMetLocations.Remove(escortLocation);
                }
            }
        }

        /// <summary>The living mother, else another living parent, else a living grandparent (the child holds a Grandchild edge toward them), else a living sibling who is not a baby itself; <c>null</c> when there is none.</summary>
        private IHuman? FindEscort(IHuman child, IReadOnlyList<IHuman> chars)
        {
            var caregiver = FindCaregiver(child, chars);
            if (caregiver is not null && !_dead.Contains(caregiver.Id))
            {
                return caregiver;
            }

            return FindLivingKin(child, chars, KinRole.Grandchild) ?? FindLivingKin(child, chars, KinRole.Sibling);
        }

        private IHuman? FindLivingKin(IHuman child, IReadOnlyList<IHuman> chars, KinRole role)
        {
            foreach (var candidate in chars)
            {
                if (candidate.Id != child.Id
                    && !_dead.Contains(candidate.Id)
                    && candidate.Stadium != StadiumType.Baby
                    && child.Snapshot.Relationships.Edges.TryGetValue(candidate.Id, out var edge)
                    && edge.KinRole == role)
                {
                    return candidate;
                }
            }

            return null;
        }

        #endregion Nursing

        #region Transference

        /// <summary>
        /// Folds every <see cref="SignificantOtherThresholdCrossed"/> event emitted in the previous
        /// tick into a full <see cref="SignificantOtherImprint"/>, resolving the Other person's
        /// appearance and personality via the orchestrator's full <see cref="IHuman"/> roster (the
        /// same access pattern <see cref="FireFirstImpressions"/> already uses for
        /// <see cref="IAttractionCalculator"/>), then delivers a
        /// <see cref="SignificantOtherImprintCaptured"/> event back into Self's inbox.
        /// </summary>
        private void RouteSignificantOtherImprints(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            var byId = chars.ToDictionary(c => c.Id);

            foreach (var character in chars)
            {
                foreach (var evt in character.LastOutbox.OfType<SignificantOtherThresholdCrossed>())
                {
                    if (!byId.TryGetValue(evt.Other, out var other))
                        continue; // Other no longer present in the scene roster (e.g. moved away) — skip capture

                    var beliefs = character.Snapshot.SemanticMemory?.GetBeliefs(evt.Other);
                    var dominant = beliefs?.Beliefs.Values.OrderByDescending(b => b.Strength).FirstOrDefault();
                    if (dominant is null)
                        continue; // no belief pattern to transfer yet — skip rather than capture an empty imprint

                    var imprint = new SignificantOtherImprint(
                        evt.Other, now,
                        other.PhysicalAppearance.Face,
                        other.Personality.BigFive,
                        dominant.Kind,
                        dominant.Strength,
                        evt.Commitment);

                    character.ReceiveEvent(new SignificantOtherImprintCaptured(now, character.Id, imprint));
                }
            }
        }

        /// <summary>
        /// Checks <paramref name="observer"/>'s stored <see cref="SignificantOtherImprint"/>s for
        /// resemblance to a newly-met <paramref name="target"/>, emitting
        /// <see cref="TransferenceActivated"/> when the best match crosses the activation threshold.
        /// No-op without <see cref="_relationshipsConfig"/> configured (transference disabled by
        /// default) or when the observer has no stored imprints (cheap early exit — comparison stays
        /// O(imprints), never O(all known people)).
        /// </summary>
        private void CheckTransference(WDateTime now, IHuman observer, IHuman target)
        {
            if (_relationshipsConfig is null)
                return;

            var imprints = observer.Snapshot.SemanticMemory?.SignificantOthers;
            if (imprints is not { Count: > 0 })
                return;

            SignificantOtherImprint? bestMatch = null;
            var bestResemblance = 0.0;

            foreach (var imprint in imprints)
            {
                var facial = TransferenceMath.FacialResemblance(imprint.FaceSummary, target.PhysicalAppearance.Face);
                var personality = TransferenceMath.PersonalityResemblance(imprint.PersonalitySummary, target.Personality.BigFive);
                var combined = TransferenceMath.CombinedResemblance(facial, personality, observer.Biology, _relationshipsConfig);

                if (combined > bestResemblance)
                {
                    bestResemblance = combined;
                    bestMatch = imprint;
                }
            }

            if (bestMatch is not null && bestResemblance >= _relationshipsConfig.TransferenceActivationThreshold)
            {
                observer.ReceiveEvent(new TransferenceActivated(
                    now, observer.Id, target.Id, bestMatch.DominantBeliefKind,
                    bestMatch.DominantBeliefStrength, bestResemblance));
            }
        }

        #endregion Transference

        #region Burial

        /// <summary>
        /// Physical burial: when a character commits a <see cref="ActionNames.Bury"/> action, inters a
        /// co-located corpse (corpse → grave at the same place), notifying every co-located mourner
        /// (<see cref="Buried"/> + a graveside <see cref="FuneralHeld"/>), and fires a one-shot
        /// <see cref="GraveVisited"/> for each grieving mourner standing at a grave. The decision to bury
        /// is made by the burier's behavior engine (the <c>BereavementBehaviorBridge</c>); the scene only
        /// applies the world mutation. No-op without a mutable world-object provider.
        /// </summary>
        private void RouteBurial(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null)
                return;

            // ── Inter a corpse when a co-located character commits a Bury action ──────
            foreach (var burier in chars)
            {
                if (!burier.LastOutbox.OfType<ActionCommitted>().Any(a => a.ActionName == Bury))
                    continue;

                var location = _locationService.GetLocation(burier.Id);
                if (location is null)
                    continue;

                // Bury a corpse at the burier's location, preferring one they grieve for.
                var corpse = _mutableObjects.GetObjectsAt(location)
                    .Where(o => o.Category == WorldObjectCategory.Corpse && o.IsAvailable)
                    .OrderByDescending(o =>
                        Objects.BurialObjects.TryGetDeceased(o, out var d) && IsGrievingFor(burier, d) ? 1 : 0)
                    .FirstOrDefault();

                if (corpse is null || !Objects.BurialObjects.TryGetDeceased(corpse, out var deceasedId))
                    continue;

                // The grave goes to the cemetery when one is configured, otherwise it is dug in place.
                var funeralSite = corpse.LocationId;
                var graveLocation = ResolveGraveLocation(funeralSite);
                _mutableObjects.RemoveObject(funeralSite, corpse.Id);
                _mutableObjects.AddObject(Objects.BurialObjects.Grave(deceasedId, graveLocation, corpse.DisplayName));

                var attendees = chars
                    .Where(c => _locationService.GetLocation(c.Id) == funeralSite && IsMourner(c, deceasedId, out _))
                    .ToList();

                foreach (var mourner in attendees)
                {
                    mourner.ReceiveEvent(new Buried(now, mourner.Id, deceasedId));
                    mourner.ReceiveEvent(new FuneralHeld(now, mourner.Id, deceasedId, attendees.Count));
                }

                // The burier carries the body to its resting place — they end up at the graveside.
                // (The carry is instantaneous; travel time for the cortège is not modelled.)
                if (graveLocation != funeralSite)
                {
                    _locationService.MoveCharacter(burier.Id, graveLocation);
                    _fullyMetLocations.Remove(graveLocation);
                }
            }

            // ── Graveside visits: fire on a committed MournAtGrave at a grieved grave ──
            foreach (var visitor in chars)
            {
                if (!visitor.LastOutbox.OfType<ActionCommitted>().Any(a => a.ActionName == MournAtGrave))
                    continue;

                var location = _locationService.GetLocation(visitor.Id);
                if (location is null)
                    continue;

                foreach (var grave in _mutableObjects.GetObjectsAt(location)
                             .Where(o => o.Category == WorldObjectCategory.Grave))
                {
                    if (Objects.BurialObjects.TryGetDeceased(grave, out var deceasedId) && IsGrievingFor(visitor, deceasedId))
                    {
                        visitor.ReceiveEvent(new GraveVisited(now, visitor.Id, deceasedId));
                        break; // one grave per mourning act
                    }
                }
            }
        }

        /// <summary>
        /// The location a grave should be created at: the configured cemetery when it exists, otherwise
        /// <paramref name="deathLocation"/> (buried in place).
        /// </summary>
        private string ResolveGraveLocation(string deathLocation)
        {
            if (_options.CemeteryLocationId is { } cemetery && _locationService.GetDescriptor(cemetery) is not null)
                return cemetery;

            return deathLocation;
        }

        /// <summary>True when <paramref name="visitor"/> is actively grieving <paramref name="deceasedId"/>.</summary>
        private static bool IsGrievingFor(IHuman visitor, HumanId deceasedId)
            => visitor.Snapshot.Bereavement is { } b && b.Losses.Any(l => l.DeceasedId == deceasedId);

        /// <summary>
        /// Resolves where a grieving character should travel for a <c>MoveTo:Grave</c>: the configured
        /// cemetery when set, otherwise the location of a grave belonging to someone they grieve. Returns
        /// <c>null</c> when there is nowhere (else they are already there) to go.
        /// </summary>
        private MoveTarget? ResolveGraveDestination(IHuman character, string? currentLocation)
        {
            if (_options.CemeteryLocationId is { } cemetery
                && cemetery != currentLocation
                && _locationService.GetDescriptor(cemetery) is not null)
                return new MoveTarget(cemetery, _options.FallbackTravelDistanceMeters);

            foreach (var grave in _objectProvider.GetAllObjects())
            {
                if (grave.Category != WorldObjectCategory.Grave || grave.LocationId == currentLocation)
                    continue;

                if (Objects.BurialObjects.TryGetDeceased(grave, out var deceasedId) && IsGrievingFor(character, deceasedId))
                    return new MoveTarget(grave.LocationId, _options.FallbackTravelDistanceMeters);
            }

            return null;
        }

        /// <summary>
        /// Stage-1 abstract funeral: any group of mourners sharing a location holds a mourning gathering,
        /// delivering a <see cref="FuneralHeld"/> (grief relief + cohesion) to each co-located mourner.
        /// </summary>
        private void EmitFunerals(WDateTime now, HumanId deceasedId, IReadOnlyList<IHuman> mourners)
        {
            if (mourners.Count < 2)
                return;

            var byLocation = mourners
                .Select(m => (Mourner: m, Location: _locationService.GetLocation(m.Id)))
                .Where(x => x.Location is not null)
                .GroupBy(x => x.Location!);

            foreach (var group in byLocation)
            {
                var attendees = group.Count();
                if (attendees < 2)
                    continue;

                foreach (var (mourner, _) in group)
                    mourner.ReceiveEvent(new FuneralHeld(now, mourner.Id, deceasedId, attendees));
            }
        }

        #endregion Bereavement

        #region FireFirstImpressions

        /// <summary>
        /// Fires <see cref="FirstImpressionFormed"/> for every perceivable pair of
        /// characters that share a location and have not yet met.
        /// Each ordered pair (A→B and B→A) is processed exactly once per call.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Saturation cache:</b><br/>
        /// <c>_fullyMetLocations</c> skips the entire per-location perception scan once
        /// every perceivable pair in that location has met. The cache entry is added when
        /// a location pass produces zero new impressions, and removed when a character
        /// moves into the location (via <see cref="RouteMoveTo"/> or
        /// <see cref="InvalidateLocation"/>).
        /// </para>
        /// <para>
        /// <b>Per-location perceivedBy — O(k²) not O(N²):</b><br/>
        /// <c>GetPerceivedCharacters</c> receives <c>localChars</c> (already filtered to
        /// the location) instead of all <c>chars</c>. This reduces the internal scan
        /// from O(N) to O(k) per call, where k is the number of characters at the location.
        /// </para>
        /// </remarks>
        private void FireFirstImpressions(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            // Scene-wide id → IHuman lookup for O(1) resolution inside the pair loop.
            var byId = chars.ToDictionary(c => c.Id);

            var occupiedLocations = chars
                .Select(c => _locationService.GetLocation(c.Id))
                .Where(loc => loc is not null)
                .Distinct()!;

            foreach (var locationId in occupiedLocations)
            {
                // Fast path: location is saturated — every perceivable pair has met.
                // Skip the perceivedBy scan entirely.
                if (_fullyMetLocations.Contains(locationId))
                    continue;

                // Resolve local characters from the location service.
                // Passing localChars to GetPerceivedCharacters makes its internal
                // co-location filter O(k) instead of O(N).
                var localChars = _locationService
                    .GetCharactersAt(locationId)
                    .Select(id => byId.TryGetValue(id, out var h) ? h : null)
                    .OfType<IHuman>()
                    .ToList();

                if (localChars.Count < 2)
                {
                    // Single occupant — nothing to pair, mark saturated immediately.
                    _fullyMetLocations.Add(locationId);
                    continue;
                }

                // Build perceivedBy only for this location's characters — O(k²) not O(N²).
                var perceivedBy = localChars.ToDictionary(
                    c => c.Id,
                    c => CharacterPerceptionResolver
                        .GetPerceivedCharacters(c, localChars, _locationService, _perceptionPolicy, _perceptionOptions)
                        .Select(x => x.Id)
                        .ToHashSet());

                var anyNewImpression = false;

                // Unique-pair loop: (i, j) with j > i — no duplicates, no self-pairs.
                for (var i = 0; i < localChars.Count; i++)
                {
                    for (var j = i + 1; j < localChars.Count; j++)
                    {
                        var a = localChars[i];
                        var b = localChars[j];

                        var aSeesB = perceivedBy[a.Id].Contains(b.Id);
                        var bSeesA = perceivedBy[b.Id].Contains(a.Id);

                        // ── Mutual perception → bilateral FirstImpressionFormed ─────────────────
                        // Both characters notice each other simultaneously.
                        // Skip if the observing side already has an edge — avoids re-firing.
                        if (aSeesB && bSeesA)
                        {
                            var aAlreadyKnowsB = a.Snapshot.Relationships.Edges.ContainsKey(b.Id);
                            var bAlreadyKnowsA = b.Snapshot.Relationships.Edges.ContainsKey(a.Id);

                            if (aAlreadyKnowsB && bAlreadyKnowsA)
                                continue;

                            anyNewImpression = true;

                            var viewA = AppearanceProjector.Compute(
                                a.PhysicalAppearance, a.Snapshot.Physiology, a.Biology, a.Snapshot.Physiology.Aging);
                            var viewB = AppearanceProjector.Compute(
                                b.PhysicalAppearance, b.Snapshot.Physiology, b.Biology, b.Snapshot.Physiology.Aging);

                            // A sees B.
                            var aResult = a.AttractionProfile is not null
                                ? _attractionCalculator.Calculate(
                                    a.AttractionProfile, b.PhysicalAppearance, viewB, b.Biology,
                                    observerValence: a.Snapshot.Psychology.Valence,
                                    observerArousal: a.Snapshot.Psychology.Arousal,
                                    observerAgeYears: a.Age,
                                    targetAgeYears: b.Age)
                                : AttractionResult.Neutral;

                            // B sees A.
                            var bResult = b.AttractionProfile is not null
                                ? _attractionCalculator.Calculate(
                                    b.AttractionProfile, a.PhysicalAppearance, viewA, a.Biology,
                                    observerValence: b.Snapshot.Psychology.Valence,
                                    observerArousal: b.Snapshot.Psychology.Arousal,
                                    observerAgeYears: b.Age,
                                    targetAgeYears: a.Age)
                                : AttractionResult.Neutral;

                            // Community reputation prior: each newcomer inherits the locale's
                            // standing opinion of the other before any personal history exists.
                            var aTrustPriorOfB = _reputationLedger?.InitialTrustPrior(b.Id, locationId);
                            var bTrustPriorOfA = _reputationLedger?.InitialTrustPrior(a.Id, locationId);

                            if (!aAlreadyKnowsB)
                            {
                                a.ReceiveEvent(new FirstImpressionFormed(now, a.Id, b.Id,
                                    aResult.FirstImpressionLike, aResult.Score,
                                    aResult.BasePhysical, aResult.PreferenceMatch,
                                    TrustPrior: aTrustPriorOfB));

                                // Task C.4 — transference check, using the SAME b.PhysicalAppearance/
                                // b.Personality already resolved above for the attraction calculation.
                                // No new cross-person lookup introduced.
                                CheckTransference(now, a, b);
                            }

                            if (!bAlreadyKnowsA)
                            {
                                b.ReceiveEvent(new FirstImpressionFormed(now, b.Id, a.Id,
                                    bResult.FirstImpressionLike, bResult.Score,
                                    bResult.BasePhysical, bResult.PreferenceMatch,
                                    TrustPrior: bTrustPriorOfA));

                                CheckTransference(now, b, a);
                            }

                            continue;
                        }

                        // ── Asymmetric perception → one-sided OneWayObservationFormed ───────────
                        // Only the perceiving side gets a weak edge — target is unaware.
                        // anyNewImpression = true prevents false saturation caching:
                        // next substep B might finally see A → bilateral must be allowed to fire.
                        if (aSeesB && !a.Snapshot.Relationships.Edges.ContainsKey(b.Id))
                        {
                            anyNewImpression = true;

                            var viewB = AppearanceProjector.Compute(
                                b.PhysicalAppearance, b.Snapshot.Physiology, b.Biology, b.Snapshot.Physiology.Aging);

                            var aResult = a.AttractionProfile is not null
                                ? _attractionCalculator.Calculate(
                                    a.AttractionProfile, b.PhysicalAppearance, viewB, b.Biology,
                                    observerValence: a.Snapshot.Psychology.Valence,
                                    observerArousal: a.Snapshot.Psychology.Arousal,
                                    observerAgeYears: a.Age,
                                    targetAgeYears: b.Age)
                                : AttractionResult.Neutral;

                            a.ReceiveEvent(new OneWayObservationFormed(
                                now, a.Id, b.Id,
                                Like: aResult.FirstImpressionLike,
                                Attraction: aResult.Score,
                                TargetBiology: b.Biology,
                                BasePhysical: aResult.BasePhysical,
                                PreferenceMatch: aResult.PreferenceMatch));
                        }

                        if (bSeesA && !b.Snapshot.Relationships.Edges.ContainsKey(a.Id))
                        {
                            anyNewImpression = true;

                            var viewA = AppearanceProjector.Compute(
                                a.PhysicalAppearance, a.Snapshot.Physiology, a.Biology, a.Snapshot.Physiology.Aging);

                            var bResult = b.AttractionProfile is not null
                                ? _attractionCalculator.Calculate(
                                    b.AttractionProfile, a.PhysicalAppearance, viewA, a.Biology,
                                    observerValence: b.Snapshot.Psychology.Valence,
                                    observerArousal: b.Snapshot.Psychology.Arousal,
                                    observerAgeYears: b.Age,
                                    targetAgeYears: a.Age)
                                : AttractionResult.Neutral;

                            b.ReceiveEvent(new OneWayObservationFormed(
                                now, b.Id, a.Id,
                                Like: bResult.FirstImpressionLike,
                                Attraction: bResult.Score,
                                TargetBiology: a.Biology,
                                BasePhysical: bResult.BasePhysical,
                                PreferenceMatch: bResult.PreferenceMatch));
                        }
                    }
                }

                // No new impression fired → all perceivable pairs in this location have met.
                // Mark as saturated; future substeps skip the perceivedBy scan here.
                if (!anyNewImpression)
                    _fullyMetLocations.Add(locationId);
            }
        }

        #endregion FireFirstImpressions

        #region ToolLoans

        // Days a lent tool may stay out before the owner holds it against the borrower (a design pick).
        private const double ToolLoanGraceDays = 3.0;

        // Hours before a character asks the same owner again, whatever the answer was (a design pick).
        private const double ToolAskCooldownHours = 6.0;

        // How many searches in a row each character has failed; a search that finds or borrows a tool starts the count again. Not persisted, like the other scene runtime sets.
        private readonly Dictionary<HumanId, int> _toolSearchFailures = new();

        private WDateTime _nextLoanCheck;

        /// <summary>The loans of this scene so far (lent, refused, returned, overdue, failed searches).</summary>
        public ToolLoanStats ToolLoans { get; } = new();

        /// <summary>What each weaned toddler has been given so far, by child.</summary>
        public IReadOnlyDictionary<HumanId, ToddlerCareTotals> ToddlerCare => _toddlerCare;

        // When each (asker, owner) pair may be asked again; not persisted, like the other scene runtime sets.
        private readonly Dictionary<(HumanId Asker, HumanId Owner), WDateTime> _toolAskedUntil = new();

        // The Request each (asker, owner) pair last spoke, so the owner's reply can answer it; not persisted, like the other scene runtime sets.
        private readonly Dictionary<(HumanId Asker, HumanId Owner), SpeechAct> _toolRequestActs = new();

        /// <summary>
        /// Tool requests, in two halves. An <c>AskToBorrow</c> committed this tick becomes a Request speech act (about the tool) to an owner who is here.
        /// The owner's own interaction engine answers it, so what settles the loan is its <see cref="InteractionOutcome"/> a tick later: lent or refused, both sides are told, and the owner replies aloud.
        /// </summary>
        private void RouteToolRequests(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null)
            {
                return;
            }

            foreach (var asker in chars)
            {
                AskForTool(now, asker, chars);
            }

            AskOnArrival(now, chars);

            foreach (var owner in chars)
            {
                SettleToolRequests(now, owner, chars);
            }
        }

        // Walks back to a far shed that were given up, in a row, per borrower; not persisted, like the other scene runtime sets.
        private readonly Dictionary<HumanId, int> _toolReturnFailures = new();

        // Seekers walking to an owner, with the tool types they want; not persisted, like the other scene runtime sets.
        private readonly Dictionary<HumanId, IReadOnlyList<string>> _ownerWalks = new();

        /// <summary>A seeker who walked to an owner asks as soon as they arrive, if the owner is there; the engine offers no candidate away from the field, so the walk would otherwise end in nothing.</summary>
        private void AskOnArrival(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            foreach (var (seekerId, typeIds) in _ownerWalks.ToList())
            {
                if (_inTransit.ContainsKey(seekerId))
                {
                    continue;
                }

                _ownerWalks.Remove(seekerId);
                var seeker = chars.FirstOrDefault(c => c.Id == seekerId);
                if (seeker is null || _locationService.GetLocation(seekerId) is not { } location)
                {
                    continue;
                }

                var tool = _objectProvider.GetAllObjects().FirstOrDefault(o => o.IsAvailable && NotHeldByAnother(o, seekerId) && o.LentTo is null && typeIds.Contains(o.TypeId ?? string.Empty)
                    && o.OwnerId is { } ownerId && ownerId != seekerId && !AskedTooRecently(seekerId, ownerId, now)
                    && chars.Any(c => c.Id == ownerId && _locationService.GetLocation(c.Id) == location));
                if (tool is not null && chars.FirstOrDefault(c => c.Id == tool.OwnerId) is { } owner)
                {
                    AskOwner(now, seeker, owner, tool, location);
                }
            }
        }

        private void AskForTool(WDateTime now, IHuman asker, IReadOnlyList<IHuman> chars)
        {
            var ask = asker.LastOutbox.OfType<ActionCommitted>().FirstOrDefault(a => a.ActionName == AskToBorrow);
            if (ask is not null)
            {
                PursueTool(now, asker, ask.TargetTypeIds, chars);
            }
        }

        /// <summary>
        /// The search for a tool, shared by <c>AskToBorrow</c> and <c>MoveTo:Tool</c>. A tool the character may use that lies elsewhere: walk there. Else an owner of an unlent tool of the wanted types:
        /// here, ask (unless asked too recently); elsewhere, walk to the owner. Nothing to be had anywhere: the character stays and the failure is logged.
        /// </summary>
        private void PursueTool(WDateTime now, IHuman seeker, IReadOnlyList<string>? typeIds, IReadOnlyList<IHuman> chars)
        {
            if (typeIds is null || typeIds.Count == 0 || _locationService.GetLocation(seeker.Id) is not { } location)
            {
                return;
            }

            var tools = _objectProvider.GetAllObjects()
                .Where(o => o.IsAvailable && NotHeldByAnother(o, seeker.Id) && typeIds.Contains(o.TypeId ?? string.Empty))
                .ToList();
            if (tools.Any(o => o.LocationId == location && WorkObjects.CanUse(o, seeker.Id)))
            {
                _toolSearchFailures.Remove(seeker.Id);
                return;
            }

            // What the seeker remembers seeing comes first; only then do they ask around (the provider).
            var remembered = RememberedPlaces(seeker, typeIds, location, o => o.IsAvailable && o.HeldBy is null && WorkObjects.CanUse(o, seeker.Id));
            if (remembered.Count > 0 && NearestOf(location, remembered) is { } toRemembered && Reachable(seeker, toRemembered))
            {
                ToolLoans.Walks++;
                CommitMove(seeker, toRemembered, now);
                return;
            }

            var usableElsewhere = tools.Where(o => WorkObjects.CanUse(o, seeker.Id)).Select(o => o.LocationId).ToHashSet(StringComparer.Ordinal);
            if (usableElsewhere.Count > 0 && NearestOf(location, usableElsewhere) is { } toTool && Reachable(seeker, toTool))
            {
                ToolLoans.Walks++;
                CommitMove(seeker, toTool, now);
                return;
            }

            var lendable = tools.Where(o => o.OwnerId is { } owner && owner != seeker.Id && o.LentTo is null && !AskedTooRecently(seeker.Id, owner, now)).ToList();
            var owners = chars.Where(c => c.Id != seeker.Id && lendable.Any(o => o.OwnerId == c.Id)).ToList();
            var ownerHere = owners.FirstOrDefault(c => _locationService.GetLocation(c.Id) == location);
            if (ownerHere is not null)
            {
                AskOwner(now, seeker, ownerHere, lendable.First(o => o.OwnerId == ownerHere.Id), location);
                return;
            }

            var ownerPlaces = owners.Select(c => PlaceToFind(seeker, c)).OfType<string>().Where(place => place != location).ToHashSet(StringComparer.Ordinal);
            if (ownerPlaces.Count > 0 && NearestOf(location, ownerPlaces) is { } toOwner && Reachable(seeker, toOwner))
            {
                ToolLoans.Walks++;
                CommitMove(seeker, toOwner, now);
                _ownerWalks[seeker.Id] = typeIds;
                return;
            }

            using (_log.BeginCharacterScope(seeker.Id.Value, "SceneOrchestrator"))
            {
                _log.SceneMoveToFailed(seeker.Id.Value.ToString(), string.Join(",", typeIds));
            }

            ToolLoans.SearchesFailed++;
            var failures = _toolSearchFailures.GetValueOrDefault(seeker.Id) + 1;
            _toolSearchFailures[seeker.Id] = failures;
            seeker.ReceiveEvent(new ToolSearchFailed(now, seeker.Id, string.Join(",", typeIds), now + WTimeSpan.FromHours(ToolTrip.RetryHours(failures))));
        }

        /// <summary>The borrower gives up a walk back for now (too far, or nowhere to find the owner) and is told to wait before trying again; the wait grows with each failure in a row.</summary>
        private void DeferToolReturn(WDateTime now, IHuman borrower, string toolId)
        {
            ToolLoans.ReturnsDeferred++;
            var failures = _toolReturnFailures.GetValueOrDefault(borrower.Id) + 1;
            _toolReturnFailures[borrower.Id] = failures;
            borrower.ReceiveEvent(new ToolReturnDeferred(now, borrower.Id, toolId, now + WTimeSpan.FromHours(ToolTrip.RetryHours(failures))));
        }

        /// <summary>A borrower walks to where they would find the owner of the tool they hold (<see cref="PlaceToFind"/>); the handover is made on arrival. An owner who is already here needs no walk, and one who cannot be reached or found is waited out.</summary>
        private void WalkToOwner(WDateTime now, IHuman borrower, string? currentLocation, IReadOnlyList<IHuman> chars)
        {
            var lent = _mutableObjects?.GetHeldBy(borrower.Id).FirstOrDefault(o => o.LentTo == borrower.Id);
            if (lent?.OwnerId is not { } ownerId || currentLocation is null || chars.FirstOrDefault(c => c.Id == ownerId) is not { } owner)
            {
                return;
            }

            if (_locationService.GetLocation(ownerId) == currentLocation)
            {
                return;
            }

            var place = PlaceToFind(borrower, owner);
            if (place is not null && place != currentLocation && NearestOf(currentLocation, new HashSet<string>(StringComparer.Ordinal) { place }) is { } toOwner && Reachable(borrower, toOwner))
            {
                _toolReturnFailures.Remove(borrower.Id);
                CommitMove(borrower, toOwner, now);
                return;
            }

            DeferToolReturn(now, borrower, lent.Id);
        }

        /// <summary>Whether the seeker would walk this far for a tool now (<see cref="ToolTrip"/>); with instant travel there is no cost, so always.</summary>
        private bool Reachable(IHuman seeker, MoveTarget target)
        {
            if (!_options.EnableTravelTime)
            {
                return true;
            }

            var terrain = _locationService.GetDescriptor(target.LocationId)?.Terrain ?? TerrainType.Indoor;
            var speed = _speedProvider.GetSpeedMetersPerMinute(seeker.Snapshot, terrain);
            var hours = TravelDurationComputer.ComputeMinutes(target.DistanceMeters, speed) / 60.0;
            var body = seeker.Snapshot.Physiology;
            return hours <= ToolTrip.MaxOneWayHours(seeker.Personality, seeker.Snapshot.Psychology.Stress, body.Hunger, body.Thirst);
        }

        /// <summary>Where the seeker remembers seeing an object of one of these types that the filter still accepts (the remembered place, not necessarily the true one); only recent enough memories count.</summary>
        private HashSet<string> RememberedPlaces(IHuman seeker, IReadOnlyList<string> typeIds, string currentLocation, Func<WorldObject, bool> accept)
        {
            var places = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fact in seeker.Snapshot.Memory.KnownObjects)
            {
                if (fact.TypeId is null || fact.LocationId.Length == 0 || fact.LocationId == currentLocation || fact.Confidence < _options.MinMemoryConfidence || !typeIds.Contains(fact.TypeId))
                {
                    continue;
                }

                if (_objectProvider.FindObject(fact.ObjectId) is { } current && accept(current))
                {
                    places.Add(fact.LocationId);
                }
            }

            return places;
        }

        /// <summary>A tool nobody holds, or one its owner holds (the owner can still lend it on); the seeker's own held tool is not "to be found".</summary>
        private static bool NotHeldByAnother(WorldObject tool, HumanId seeker)
        {
            return tool.HeldBy is null || (tool.HeldBy == tool.OwnerId && tool.OwnerId != seeker);
        }

        /// <summary>Where the seeker looks for a person: where they live if the seeker knows them, else where they are now (the seeker asks around).</summary>
        private string? PlaceToFind(IHuman seeker, IHuman person)
        {
            var knowsThem = seeker.Snapshot.Relationships.Edges.ContainsKey(person.Id);
            return knowsThem && person.Identity.HomeLocationId is { Length: > 0 } home ? home : _locationService.GetLocation(person.Id);
        }

        private bool AskedTooRecently(HumanId asker, HumanId owner, WDateTime now)
        {
            return _toolAskedUntil.TryGetValue((asker, owner), out var until) && now < until;
        }

        private void AskOwner(WDateTime now, IHuman asker, IHuman owner, WorldObject tool, string location)
        {
            ToolLoans.Asked++;
            var edge = asker.Snapshot.Relationships.Edges.GetValueOrDefault(owner.Id);
            var act = UtterSpeechAct(
                now, asker, owner, location, RelationalActKind.Request, urgency: 0.0, closeness: edge?.Closeness ?? 0.0, familiarity: edge?.Familiarity ?? 0.0, respondingTo: null, subject: tool);
            _toolRequestActs[(asker.Id, owner.Id)] = act;
            _toolAskedUntil[(asker.Id, owner.Id)] = now + WTimeSpan.FromHours(ToolAskCooldownHours);
        }

        private void SettleToolRequests(WDateTime now, IHuman owner, IReadOnlyList<IHuman> chars)
        {
            foreach (var answer in owner.LastOutbox.OfType<InteractionOutcome>().Where(o => o.Act == RelationalActKind.Request && o.SubjectObjectId is not null && o.To == owner.Id))
            {
                if (chars.FirstOrDefault(c => c.Id == answer.From) is not { } asker || _objectProvider.FindObject(answer.SubjectObjectId!) is not { } tool)
                {
                    continue;
                }

                var lent = answer.Accepted && _locationService.GetLocation(asker.Id) is { } askerPlace && ToolLending.Lend(_mutableObjects!, tool.Id, owner.Id, asker.Id, askerPlace, now);
                if (lent)
                {
                    ToolLoans.Lent++;
                    _loanBorrowers.Add(asker.Id);
                    _toolSearchFailures.Remove(asker.Id);
                    WitnessToolAct(owner.Id, asker.Id, ThirdPartyObservationType.PositiveAct, now, chars);
                    var loan = new ToolLent(now, owner.Id, asker.Id, tool.Id);
                    asker.ReceiveEvent(loan);
                    owner.ReceiveEvent(loan);
                }
                else
                {
                    ToolLoans.Refused++;
                    var onShift = ToolLendingPolicy.OwnerNeedsItNow(owner.Snapshot.Schedule?.ActiveSlot is { PreferredAction: Work }, _locationService.GetLocation(owner.Id), tool.LocationId);
                    if (!onShift)
                    {
                        WitnessToolAct(owner.Id, asker.Id, ThirdPartyObservationType.NegativeAct, now, chars);
                    }

                    // The cause is read from the world's truth; the owner's engine judged by memory, so the two can differ when the owner does not remember where the tool lies.
                    switch (ToolLendingPolicy.ClassifyRefusal(owner.Snapshot.Relationships.Edges.GetValueOrDefault(asker.Id), owner.Personality.BigFive.Agreeableness, onShift))
                    {
                        case ToolRefusalReason.NeededNow:
                            ToolLoans.RefusedNeededNow++;
                            break;
                        case ToolRefusalReason.NoStanding:
                            ToolLoans.RefusedNoStanding++;
                            break;
                        case ToolRefusalReason.BelowThreshold:
                            ToolLoans.RefusedBelowThreshold++;
                            break;
                        default:
                            ToolLoans.RefusedUnlucky++;
                            break;
                    }

                    var refusal = new ToolRequestRefused(now, asker.Id, owner.Id, tool.TypeId ?? string.Empty, onShift ? "The owner needs it." : "The owner declined.");
                    asker.ReceiveEvent(refusal);
                    owner.ReceiveEvent(refusal);
                }

                if (_locationService.GetLocation(owner.Id) is { } place)
                {
                    _toolRequestActs.Remove((asker.Id, owner.Id), out var requestAct);
                    var edge = owner.Snapshot.Relationships.Edges.GetValueOrDefault(asker.Id);
                    UtterSpeechAct(
                        now, owner, asker, place, lent ? RelationalActKind.Validation : RelationalActKind.Boundary, urgency: 0.0, closeness: edge?.Closeness ?? 0.0, familiarity: edge?.Familiarity ?? 0.0, respondingTo: requestAct);
                }
            }
        }

        /// <summary>A borrower put a lent tool back (the object engine ended the loan and said <see cref="ToolReturned"/>): the owner is told, and thinks a little better of the borrower (a MicroPositive, as an overdue loan costs a MicroNegative).</summary>
        private void RouteToolReturns(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            foreach (var borrower in chars)
            {
                foreach (var returned in borrower.LastOutbox.OfType<ToolReturned>())
                {
                    if (chars.FirstOrDefault(c => c.Id == returned.Owner) is not { } owner)
                        continue;

                    ToolLoans.Returned++;
                    AnnounceReturn(now, borrower, owner, returned, chars);
                }
            }
        }

        /// <summary>The owner is told the tool is back, others who saw it think well of the borrower, and the owner thinks a little better of them.</summary>
        private void AnnounceReturn(WDateTime now, IHuman borrower, IHuman owner, ToolReturned returned, IReadOnlyList<IHuman> chars)
        {
            WitnessToolAct(borrower.Id, owner.Id, ThirdPartyObservationType.PositiveAct, now, chars);
            owner.ReceiveEvent(returned);
            owner.ReceiveEvent(new MicroPositive(now, owner.Id, borrower.Id, "ToolReturned"));
        }

        // Borrowers who may hold a lent tool: fed by each loan and by the daily overdue scan (so a world loaded with open loans is covered once a loan is overdue); not persisted, like the other scene runtime sets.
        private readonly HashSet<HumanId> _loanBorrowers = new();

        /// <summary>A borrower who stands where the owner stands and would bring the tool back now (<see cref="ToolObligation.ReturnsNow"/>, after keeping it a while) hands it to the owner, who carries it to its shed.</summary>
        private void HandBackToOwners(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null)
            {
                return;
            }

            foreach (var borrowerId in _loanBorrowers.ToList())
            {
                if (chars.FirstOrDefault(c => c.Id == borrowerId) is not { } borrower)
                {
                    _loanBorrowers.Remove(borrowerId);
                    continue;
                }

                // In transit: nowhere to meet anyone yet.
                if (_locationService.GetLocation(borrowerId) is not { } place)
                {
                    continue;
                }

                var lent = _mutableObjects.GetHeldBy(borrowerId).Where(o => o.LentTo == borrowerId).ToList();
                if (lent.Count == 0)
                {
                    _loanBorrowers.Remove(borrowerId);
                    continue;
                }

                var onShift = borrower.Snapshot.Schedule?.ActiveSlot is { PreferredAction: Work };
                foreach (var tool in lent)
                {
                    if (tool.OwnerId is not { } ownerId || chars.FirstOrDefault(c => c.Id == ownerId) is not { } owner || _locationService.GetLocation(ownerId) != place)
                    {
                        continue;
                    }

                    if (tool.LentAt is { } lentAt && (now - lentAt).TotalHours < ToolObligation.MinHoldHours)
                    {
                        continue;
                    }

                    if (!ToolObligation.ReturnsNow(onShift, ToolObligation.StrengthFor(borrower.Snapshot.Memory.Episodes, tool.Id)) || !ToolLending.HandBack(_mutableObjects, tool.Id, borrowerId, place, now))
                    {
                        continue;
                    }

                    ToolLoans.HandedBack++;
                    _toolCarriers.Add(ownerId);
                    AnnounceReturn(now, borrower, owner, new ToolReturned(now, ownerId, borrowerId, tool.Id), chars);
                }
            }
        }

        // Owners who may hold a handed-back tool, fed by each hand-over; not persisted, like the other scene runtime sets.
        private readonly HashSet<HumanId> _toolCarriers = new();

        /// <summary>
        /// An owner who stands where his own tool lies away from its shed may notice it in passing and take it back, with a chance that rises with Conscientiousness (<see cref="ToolObligation.NoticeChance"/>); it costs no action, so it is not a rule and not crowded out by a need.
        /// </summary>
        private void NoticeOwnTools(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null)
            {
                return;
            }

            foreach (var character in chars)
            {
                if (_locationService.GetLocation(character.Id) is not { } place)
                {
                    continue;
                }

                var lying = _mutableObjects.GetObjectsAt(place).FirstOrDefault(
                    o => o.Category == WorldObjectCategory.Tool && o.IsPickable && o.IsAvailable && o.HeldBy is null && o.LentTo is null
                         && o.OwnerId == character.Id && o.StoredAt is { } shed && !string.Equals(shed, place, StringComparison.Ordinal));
                if (lying is null || _rng.NextDouble() >= ToolObligation.NoticeChance(character.Personality.BigFive.Conscientiousness))
                {
                    continue;
                }

                // Two hands, in a first approximation: only tools already being carried back count; the tools held for work do not (a farmer carries several).
                if (_mutableObjects.GetHeldBy(character.Id).Count(o => ToolLending.IsHandedBack(o, character.Id)) >= ToolObligation.MaxCarriedTools)
                {
                    continue;
                }

                if (ToolLending.TakeBack(_mutableObjects, lying, character.Id, now))
                {
                    _toolCarriers.Add(character.Id);
                    ToolLoans.TakenBack++;
                }
            }
        }

        /// <summary>An owner who holds a handed-back tool puts it away without a separate action: on arriving at its shed it goes back there, and one carried past <see cref="ToolObligation.MaxCarryDays"/> is put down where the owner stands.</summary>
        private void PutAwayCarriedTools(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null)
            {
                return;
            }

            // An owner who took his own tool back from where it lay carries it like a handed-back one.
            foreach (var character in chars)
            {
                if (character.LastOutbox.OfType<ObjectTaken>().Any())
                {
                    _toolCarriers.Add(character.Id);
                }
            }

            foreach (var carrierId in _toolCarriers.ToList())
            {
                if (!chars.Any(c => c.Id == carrierId))
                {
                    _toolCarriers.Remove(carrierId);
                    continue;
                }

                if (_locationService.GetLocation(carrierId) is not { } place)
                {
                    continue;
                }

                var carried = _mutableObjects.GetHeldBy(carrierId).Where(o => ToolLending.IsHandedBack(o, carrierId)).ToList();
                if (carried.Count == 0)
                {
                    _toolCarriers.Remove(carrierId);
                    continue;
                }

                foreach (var tool in carried)
                {
                    var atShed = string.Equals(tool.StoredAt, place, StringComparison.Ordinal);
                    var carriedTooLong = tool.LentAt is { } since && (now - since).TotalDays >= ToolObligation.MaxCarryDays;
                    if ((atShed || carriedTooLong) && ToolLending.SetDown(_mutableObjects, tool.Id, carrierId, place))
                    {
                        if (atShed)
                        {
                            ToolLoans.PutAway++;
                        }
                        else
                        {
                            ToolLoans.SetDownAway++;
                        }
                    }
                }
            }
        }

        /// <summary>Once a world day: a tool lent for longer than the grace period costs the borrower the owner's trust (a MicroNegative, with its residue); the loan clock restarts so it is not reported every day.</summary>
        private void ReportOverdueLoans(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            if (_mutableObjects is null || now < _nextLoanCheck)
                return;

            _nextLoanCheck = now + WTimeSpan.FromDays(1);
            foreach (var tool in _objectProvider.GetAllObjects().Where(o => o.LentTo is not null && o.LentAt is not null).ToList())
            {
                if ((now - tool.LentAt!.Value).TotalDays < ToolLoanGraceDays)
                    continue;

                ToolLoans.Overdue++;
                _loanBorrowers.Add(tool.LentTo!.Value);
                _mutableObjects.RemoveObject(tool.LocationId, tool.Id);
                _mutableObjects.AddObject(tool with { LentAt = now });
                chars.FirstOrDefault(c => c.Id == tool.OwnerId)?.ReceiveEvent(new MicroNegative(now, tool.OwnerId!.Value, tool.LentTo!.Value, "ToolNotReturned"));
                chars.FirstOrDefault(c => c.Id == tool.LentTo)?.ReceiveEvent(new ToolOverdue(now, tool.OwnerId!.Value, tool.LentTo!.Value, tool.Id));
            }
        }

        #endregion ToolLoans

        #region RouteMoveTo

        /// <summary>
        /// Routes <c>MoveTo:*</c> actions emitted by <see cref="DefaultBehaviorEngine"/>
        /// to a concrete location via <see cref="ILocationService"/>.
        /// </summary>
        /// <remarks>
        /// Resolves a concrete destination using the world adjacency graph — adjacent
        /// locations of the requested type are preferred, ordered by travel duration at
        /// the character's current movement speed. Falls back to any registered location
        /// of the requested type when no adjacent match exists.
        /// When a character is moved, the destination is removed from
        /// <c>_fullyMetLocations</c> so <see cref="FireFirstImpressions"/> rescans it
        /// next substep — the arriving character may be a stranger to everyone there.
        /// </remarks>
        private void RouteMoveTo(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            // ── Process arrivals first (travel-time mode only) ────────────────────────
            // Anyone whose trip has elapsed is placed at their destination this substep and
            // recorded so the per-character loop below does not immediately re-route them on
            // a now-stale MoveTo (they have only just arrived — let them act next substep).
            var arrivedThisSubstep = ProcessArrivals(now);
            var homesFresh = false;

            foreach (var character in chars)
            {
                // Committed to an in-flight trip, or just arrived this substep → do not re-route.
                if (_options.EnableTravelTime &&
                    (_inTransit.ContainsKey(character.Id) || arrivedThisSubstep.Contains(character.Id)))
                    continue;

                // An infant fed within the last day stays where its mother puts it; once weaned it moves on its own again.
                if (!_orphanedInfants.Contains(character.Id) && _nursedAt.TryGetValue(character.Id, out var nursedAt) && now - nursedAt < WTimeSpan.FromDays(1))
                    continue;

                var moveTo = character.LastOutbox
                    .OfType<ActionCommitted>()
                    .FirstOrDefault(a => a.ActionName.StartsWith("MoveTo:"));

                if (moveTo is null)
                    continue;

                var currentLocation = _locationService.GetLocation(character.Id);

                // ── Grave visit movement (MoveTo:Grave) ────────────────────────────────────
                // Routes a grieving character toward the cemetery (or the grave's location).
                if (moveTo.ActionName == MoveToGrave)
                {
                    var graveDestination = ResolveGraveDestination(character, currentLocation);
                    if (graveDestination is not null)
                        CommitMove(character, graveDestination.Value, now);

                    continue;
                }

                // ── Bringing a carried tool back to its shed (MoveTo:Storage) ──────────────────
                if (moveTo.ActionName == MoveToStorage)
                {
                    var carried = _mutableObjects?.GetHeldBy(character.Id).Where(o => o.LentTo is null && o.StoredAt is not null && o.StoredAt != currentLocation)
                        .OrderBy(o => ToolLending.IsHandedBack(o, character.Id) ? 0 : 1).FirstOrDefault();
                    if (carried?.StoredAt is { } shed && currentLocation is not null && NearestOf(currentLocation, new HashSet<string>(StringComparer.Ordinal) { shed }) is { } toShed)
                    {
                        if (Reachable(character, toShed))
                        {
                            _toolReturnFailures.Remove(character.Id);
                            CommitMove(character, toShed, now);
                        }
                        else if (ToolLending.IsHandedBack(carried, character.Id) && ToolLending.SetDown(_mutableObjects!, carried.Id, character.Id, currentLocation))
                        {
                            // A shed too far to afford: the owner puts the handed-back tool down where he stands (mostly at home), free to be lent again.
                            ToolLoans.SetDownAway++;
                        }
                        else
                        {
                            DeferToolReturn(now, character, carried.Id);
                        }
                    }

                    continue;
                }

                // ── Bringing a borrowed tool back to its owner (MoveTo:Owner) ───────────────────
                if (moveTo.ActionName == MoveToOwner)
                {
                    WalkToOwner(now, character, currentLocation, chars);
                    continue;
                }

                // ── Looking for a tool (MoveTo:Tool): the same search as asking for one ───────
                if (moveTo.ActionName == MoveToTool)
                {
                    PursueTool(now, character, moveTo.TargetTypeIds, chars);
                    continue;
                }

                // ── Workstation trip (MoveTo:Supply) ────────────────────────────────────────
                // Walks to the nearest place that has an object of the named type (the workstation a craft task needs); the provider is asked, as foraging does when memory has nothing.
                if (moveTo.ActionName == MoveToSupply)
                {
                    var stationDestination = moveTo.TargetTypeIds?.Count > 0 ? FindWorkstation(character, currentLocation, moveTo.TargetTypeIds) : null;
                    if (stationDestination is not null)
                    {
                        CommitMove(character, stationDestination.Value, now);
                    }
                    else
                    {
                        using (_log.BeginCharacterScope(character.Id.Value, "SceneOrchestrator"))
                            _log.SceneMoveToFailed(character.Id.Value.ToString(), string.Join(",", moveTo.TargetTypeIds ?? Array.Empty<string>()));
                    }

                    continue;
                }

                // ── Object-category foraging movement (MoveTo:Food, MoveTo:Drink) ──────────
                // These bypass LocationType routing and search by required object category.
                if (moveTo.ActionName is MoveToFood or MoveToDrink)
                {
                    if (moveTo.ActionName == MoveToDrink && !homesFresh)
                    {
                        RefreshHomes(chars);
                        homesFresh = true;
                    }

                    var category = moveTo.ActionName == MoveToFood
                        ? WorldObjectCategory.Food
                        : WorldObjectCategory.Drink;

                    // Try memory-based routing first — character navigates where they remember seeing food.
                    // Falls back to omniscient provider when memory is empty or all facts are stale.
                    var destination =
                        FindLocationWithCategoryViaMemory(character, currentLocation, category)
                        ?? FindLocationWithCategory(character, currentLocation, category);

                    if (destination is not null)
                    {
                        CommitMove(character, destination.Value, now);
                    }
                    else
                    {
                        using (_log.BeginCharacterScope(character.Id.Value, "SceneOrchestrator"))
                        {
                            _log.SceneMoveToFailed(character.Id.Value.ToString(), category.ToString());
                            //_log.LogDebug(
                            //    "[MoveTo] {CharId} needs {Category} but found no location via memory or provider.",
                            //    character.Id.Value, category);
                        }
                    }

                    continue;
                }

                // ── Standard LocationType movement ─────────────────────────────────────────
                var typeName = moveTo.ActionName["MoveTo:".Length..];
                if (!Enum.TryParse<LocationType>(typeName, out var requestedType))
                    continue;

                var chosen = FindBestMoveTarget(character, currentLocation, requestedType);

                if (chosen is null)
                {
                    using (_log.BeginCharacterScope(character.Id.Value, "SceneOrchestrator"))
                    {
                        _log.SceneMoveToRequested(character.Id.Value.ToString(), requestedType.ToString(), currentLocation ?? "<none>");
                    }
                    continue;
                }

                CommitMove(character, chosen.Value, now);
            }
        }

        private readonly Dictionary<string, HashSet<HumanId>> _homeOwners = new(StringComparer.Ordinal);

        private void RefreshHomes(IReadOnlyList<IHuman> chars)
        {
            _homeOwners.Clear();
            foreach (var c in chars)
            {
                if (c.Identity.HomeLocationId is not { } home) continue;
                if (!_homeOwners.TryGetValue(home, out var owners)) _homeOwners[home] = owners = new HashSet<HumanId>();
                owners.Add(c.Id);
            }
        }

        /// <summary>True when the location is the home of someone else; a thirsty character does not walk into a neighbour's house for water.</summary>
        private bool IsForeignHome(IHuman character, string locationId)
            => _homeOwners.TryGetValue(locationId, out var owners) && !owners.Contains(character.Id);

        /// <summary>
        /// Places every traveller whose arrival time has been reached and removes them from the
        /// in-transit set. No-op (returns an empty set) unless
        /// <see cref="SceneOrchestratorOptions.EnableTravelTime"/> is enabled.
        /// </summary>
        /// <returns>The ids placed this substep — callers skip re-routing them on a stale MoveTo.</returns>
        private HashSet<HumanId> ProcessArrivals(WDateTime now)
        {
            if (!_options.EnableTravelTime || _inTransit.Count == 0)
                return Empty;

            var arrived = new HashSet<HumanId>();

            // ToList(): we mutate _inTransit inside the loop.
            foreach (var kv in _inTransit.ToList())
            {
                if (now >= kv.Value.ArriveAt)
                {
                    Arrive(kv.Key, kv.Value.Destination, fromTransit: true);
                    _inTransit.Remove(kv.Key);
                    arrived.Add(kv.Key);
                }
            }

            return arrived;
        }

        /// <summary>Shared empty id set returned when no arrivals are processed (avoids allocation).</summary>
        private static readonly HashSet<HumanId> Empty = new();

        /// <summary>
        /// Realises a resolved <paramref name="target"/> move for a character. In instant mode
        /// (default) the character is placed immediately. In travel-time mode the character is held
        /// in transit for the computed travel duration and placed later by <see cref="ProcessArrivals"/>;
        /// a zero-or-negative duration (e.g. a co-located destination) is treated as instant.
        /// </summary>
        private void CommitMove(IHuman character, MoveTarget target, WDateTime now)
        {
            if (!_options.EnableTravelTime)
            {
                Arrive(character.Id, target.LocationId);
                return;
            }

            var terrain = _locationService.GetDescriptor(target.LocationId)?.Terrain ?? TerrainType.Indoor;
            var speed = _speedProvider.GetSpeedMetersPerMinute(character.Snapshot, terrain);
            if (speed <= 0.0)
                return; // cannot move (e.g. immobilised): stay where they are rather than schedule an unbounded trip

            var minutes = TravelDurationComputer.ComputeMinutes(target.DistanceMeters, speed);

            if (minutes <= Math.Max(0.0, _options.InstantTravelBelowMinutes))
            {
                Arrive(character.Id, target.LocationId);
                return;
            }

            // The character is genuinely on the road now: unplace it so it is not counted at, nor
            // perceived/social at, its origin while travelling. The scene's post-movement context
            // refresh then announces the "on the road" surface; ProcessArrivals re-places it on arrival.
            var origin = _locationService.GetLocation(character.Id) ?? string.Empty;
            _locationService.RemoveCharacter(character.Id);
            var arriveAt = now + WTimeSpan.FromMinutes(minutes);
            _inTransit[character.Id] = new TransitState(origin, target.LocationId, now, arriveAt);

            using (_log.BeginCharacterScope(character.Id.Value, "SceneOrchestrator"))
            {
                _log.TravelDeparted(character.Id.Value.ToString(), target.LocationId, minutes, arriveAt.ToString());
            }
        }

        /// <summary>Places a character at a destination and rescans it for first impressions.</summary>
        /// <param name="fromTransit">
        /// <c>true</c> when this arrival completes a tracked travel-time transit (logged as a
        /// <c>TravelArrived</c> event); <c>false</c> for instant placements (no travel to report).
        /// </param>
        private void Arrive(HumanId characterId, string destination, bool fromTransit = false)
        {
            _locationService.MoveCharacter(characterId, destination);
            _fullyMetLocations.Remove(destination);

            if (fromTransit)
            {
                using (_log.BeginCharacterScope(characterId.Value, "SceneOrchestrator"))
                {
                    _log.TravelArrived(characterId.Value.ToString(), destination);
                }
            }
        }

        /// <summary>
        /// The destination a character is currently travelling to, or <c>null</c> when they are
        /// not in transit. Exposed so observers can surface "on the way to X" without the
        /// orchestrator owning any presentation concern.
        /// </summary>
        /// <param name="characterId">Character to query.</param>
        /// <returns>Destination location id, or <c>null</c> if the character is not travelling.</returns>
        public string? GetTravelDestination(HumanId characterId)
            => _inTransit.TryGetValue(characterId, out var t) ? t.Destination : null;

        /// <summary>
        /// The character's in-progress trip at <paramref name="now"/>: origin and destination location
        /// ids plus fractional progress [0..1], or <c>null</c> when not travelling. Lets an observer
        /// animate the character along the road in step with real travel time.
        /// </summary>
        public (string Origin, string Destination, double Progress)? GetTransit(HumanId characterId, WDateTime now)
        {
            if (!_inTransit.TryGetValue(characterId, out var t))
                return null;

            var total = (t.ArriveAt - t.DepartAt).Ticks;
            var elapsed = (now - t.DepartAt).Ticks;
            var progress = total <= 0 ? 1.0 : Math.Clamp((double)elapsed / total, 0.0, 1.0);
            return (t.Origin, t.Destination, progress);
        }

        /// <summary>
        /// Resolves the best move destination for a character requesting a given location type.
        /// Adjacent locations are preferred over distant ones; heavily crowded locations are avoided.
        /// </summary>
        /// <param name="character">Character requesting the move.</param>
        /// <param name="currentLocationId">Character's current location, or <c>null</c> if unplaced.</param>
        /// <param name="requestedType">The type of location the character wants to reach.</param>
        /// <returns>The chosen location and its travel distance, or <c>null</c> if none exists.</returns>
        private MoveTarget? FindBestMoveTarget(
            IHuman character,
            string? currentLocationId,
            LocationType requestedType)
        {
            if (currentLocationId is null)
                return null;

            // Resting means going home when the character has one that can be rested in.
            if (requestedType == LocationType.Rest
                && character.Identity.HomeLocationId is { } home
                && _locationService.GetDescriptor(home) is { Type: LocationType.Rest or LocationType.Private })
            {
                if (home == currentLocationId)
                    return null;

                var edge = _worldMap.GetConnections(currentLocationId).FirstOrDefault(c => c.TargetLocationId == home);
                return new MoveTarget(home, edge?.DistanceMeters ?? _options.FallbackTravelDistanceMeters);
            }

            // Prefer adjacent locations of the requested type, ordered by travel time.
            // Speed is computed per-candidate because each connection may lead into a
            // different terrain, which affects travel duration.
            var adjacentTarget = _worldMap
                .GetConnections(currentLocationId)
                .Select(conn => (conn, descriptor: _worldMap.GetLocation(conn.TargetLocationId)))
                .Where(t => t.descriptor?.Type == requestedType)
                .Select(t => (t.conn, speed: _speedProvider.GetSpeedMetersPerMinute(
                    character.Snapshot, t.descriptor?.Terrain ?? TerrainType.Indoor)))
                .OrderBy(t => TravelDurationComputer.ComputeMinutes(t.conn.DistanceMeters, t.speed))
                .Select(t => (MoveTarget?)new MoveTarget(t.conn.TargetLocationId, t.conn.DistanceMeters))
                .FirstOrDefault();

            if (adjacentTarget is not null)
                return adjacentTarget;

            // Fallback: any registered location of the requested type, scored by
            // noise / crowding / privacy heuristics. Excludes the current location.
            var candidates = _locationService
                .GetLocationsByType(requestedType)
                .Where(id => id != currentLocationId)
                .Select(id => new
                {
                    Id = id,
                    Descriptor = _locationService.GetDescriptor(id),
                    Occupants = _locationService.GetCharactersAt(id).Count
                })
                .Where(x => x.Descriptor is not null)
                .Select(x => new
                {
                    x.Id,
                    Noise = Math.Clamp(
                        x.Descriptor!.BaseNoise + x.Descriptor.NoisePerPerson * x.Occupants,
                        0.0, 1.0),
                    Crowding = Math.Clamp(
                        x.Descriptor!.Capacity > 0
                            ? (double)x.Occupants / x.Descriptor.Capacity
                            : 1.0,
                        0.0, 1.0),
                    Privacy = x.Descriptor!.AllowsPrivacy && x.Occupants <= 1
                })
                .ToList();

            if (candidates.Count == 0)
                return null;

            var best = candidates
                .OrderByDescending(x => ScoreMoveTarget(character, requestedType, x.Noise, x.Crowding, x.Privacy))
                .First();

            // Non-adjacent fallback: no graph edge, so assume the configured cross-locale distance.
            return new MoveTarget(best.Id, _options.FallbackTravelDistanceMeters);
        }

        /// <summary>
        /// Finds the best location that has at least one available object of the requested category.
        /// Adjacent locations are preferred over distant ones.
        /// Returns <c>null</c> when no provider is wired or no suitable location exists.
        /// </summary>
        /// <param name="character">The character that is about to move.</param>
        /// <param name="currentLocationId">Character's current location, or <c>null</c> if unplaced.</param>
        /// <param name="category">Required object category (e.g. Food, Drink).</param>
        private MoveTarget? FindLocationWithCategory(
            IHuman character,
            string? currentLocationId,
            WorldObjectCategory category)
        {
            if (currentLocationId is null)
                return null;

            // GetAllObjects neither filters nor reports consumed objects, so a location counts only if something is ready there now.
            var candidateLocations = _objectProvider
                .GetAllObjects()
                .Where(o => o.Category == category && o.IsAvailable && o.LocationId != currentLocationId
                            && !(category == WorldObjectCategory.Drink && IsForeignHome(character, o.LocationId)))
                .Select(o => o.LocationId)
                .ToHashSet(StringComparer.Ordinal);

            if (candidateLocations.Count == 0)
                return null;

            // The snapshot cache is empty for unoccupied locations, so consumption is read from the mutable provider.
            bool HasReadyObject(string locationId)
                => _mutableObjects is null
                   || _mutableObjects.GetAllObjectsAt(locationId).Any(o => o.Category == category && o.IsAvailable && o.ConsumedAt is null && o.HeldBy is null);

            // Prefer the nearest adjacent location that has the required objects.
            // Speed is per-candidate because terrain (resolved per destination) affects duration.
            var adjacentMatch = _worldMap
                .GetConnections(currentLocationId)
                .Where(conn => candidateLocations.Contains(conn.TargetLocationId) && HasReadyObject(conn.TargetLocationId))
                .Select(conn => (conn, speed: _speedProvider.GetSpeedMetersPerMinute(
                    character.Snapshot,
                    _locationService.GetDescriptor(conn.TargetLocationId)?.Terrain ?? TerrainType.Indoor)))
                .OrderBy(t => TravelDurationComputer.ComputeMinutes(t.conn.DistanceMeters, t.speed))
                .Select(t => (MoveTarget?)new MoveTarget(t.conn.TargetLocationId, t.conn.DistanceMeters))
                .FirstOrDefault();

            if (adjacentMatch is not null)
                return adjacentMatch;

            // No adjacent match: the nearest ready location along the connection graph, travelled by its path length.
            if (NearestByPath(currentLocationId, id => candidateLocations.Contains(id) && HasReadyObject(id)) is { } nearest)
                return nearest;

            // Not connected to any: pick one arbitrarily and assume the configured cross-locale distance.
            var anywhere = candidateLocations.FirstOrDefault(HasReadyObject);
            return anywhere is null ? null : new MoveTarget(anywhere, _options.FallbackTravelDistanceMeters);
        }

        /// <summary>The place to walk to for a workstation of one of these types: one the seeker remembers, else the nearest that has one.</summary>
        private MoveTarget? FindWorkstation(IHuman seeker, string? currentLocationId, IReadOnlyList<string> typeIds)
        {
            if (currentLocationId is null)
            {
                return null;
            }

            var remembered = RememberedPlaces(seeker, typeIds, currentLocationId, o => o.IsAvailable);
            if (remembered.Count > 0 && NearestOf(currentLocationId, remembered) is { } known)
            {
                return known;
            }

            return FindLocationWithObjectType(currentLocationId, typeIds[0]);
        }

        /// <summary>The nearest location (other than the current one) with an available, unheld object of this type.</summary>
        private MoveTarget? FindLocationWithObjectType(string? currentLocationId, string typeId)
        {
            if (currentLocationId is null)
            {
                return null;
            }

            var locations = _objectProvider.GetAllObjects()
                .Where(o => o.IsAvailable && o.HeldBy is null && o.LocationId != currentLocationId && string.Equals(o.TypeId, typeId, StringComparison.Ordinal))
                .Select(o => o.LocationId)
                .ToHashSet(StringComparer.Ordinal);
            return locations.Count == 0 ? null : NearestOf(currentLocationId, locations);
        }

        /// <summary>The closest of some places: an adjacent one first (by distance), else the nearest along the connection graph, else any at the fallback distance.</summary>
        private MoveTarget? NearestOf(string currentLocationId, HashSet<string> places)
        {
            var adjacent = _worldMap.GetConnections(currentLocationId).Where(c => places.Contains(c.TargetLocationId)).OrderBy(c => c.DistanceMeters).FirstOrDefault();
            if (adjacent is not null)
            {
                return new MoveTarget(adjacent.TargetLocationId, adjacent.DistanceMeters);
            }

            if (NearestByPath(currentLocationId, places.Contains) is { } nearest)
            {
                return nearest;
            }

            return new MoveTarget(places.First(), _options.FallbackTravelDistanceMeters);
        }

        /// <summary>Dijkstra over the connection graph: the closest location (other than the start) that satisfies <paramref name="accept"/>, with its path length.</summary>
        private MoveTarget? NearestByPath(string startId, Func<string, bool> accept)
        {
            var best = new Dictionary<string, double>(StringComparer.Ordinal) { [startId] = 0.0 };
            var queue = new PriorityQueue<string, double>();
            queue.Enqueue(startId, 0.0);

            while (queue.TryDequeue(out var node, out var distance))
            {
                if (distance > best[node])
                    continue;
                if (node != startId && accept(node))
                    return new MoveTarget(node, distance);

                foreach (var connection in _worldMap.GetConnections(node))
                {
                    var next = distance + connection.DistanceMeters;
                    if (best.TryGetValue(connection.TargetLocationId, out var known) && known <= next)
                        continue;
                    best[connection.TargetLocationId] = next;
                    queue.Enqueue(connection.TargetLocationId, next);
                }
            }

            return null;
        }

        /// <summary>
        /// Attempts to route a foraging character to a location they remember
        /// containing the required object category.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Reads <see cref="MemoryIndex.KnownObjects"/> from the character's snapshot.
        /// Only facts with confidence above <see cref="SceneOrchestratorOptions.MinMemoryConfidence"/> are considered —
        /// stale or nearly-forgotten memories are ignored.
        /// </para>
        /// <para>
        /// Prefers adjacent locations over distant ones (same adjacency logic as
        /// <see cref="FindLocationWithCategory"/>). Returns <c>null</c> when the character
        /// has no qualifying memory, signaling the caller to fall back to the global provider.
        /// </para>
        /// </remarks>
        /// <param name="character">The character navigating toward food/drink.</param>
        /// <param name="currentLocationId">Character's current location ID.</param>
        /// <param name="itemKind">The kind of item being sought (Food or Drink).</param>
        /// <returns>
        /// The best remembered location ID, or <c>null</c> when memory is empty or
        /// all facts are below the confidence threshold.
        /// </returns>
        private MoveTarget? FindLocationWithCategoryViaMemory(
            IHuman character,
            string? currentLocationId,
            WorldObjectCategory category)
        {
            if (currentLocationId is null)
                return null;

            var knownObjects = character.Snapshot.Memory.KnownObjects;

            if (knownObjects.Count == 0)
                return null;

            // Collect distinct locations where the character remembers seeing this kind of item,
            // filtered by minimum confidence threshold to exclude nearly-forgotten facts.
            var rememberedLocations = knownObjects
                .Where(f => f.Category == category
                         && f.Confidence >= _options.MinMemoryConfidence
                         && f.LocationId != currentLocationId
                         && !(category == WorldObjectCategory.Drink && IsForeignHome(character, f.LocationId)))
                .GroupBy(f => f.LocationId)
                .Select(g => (
                    LocationId: g.Key,
                    BestConfidence: g.Max(f => f.Confidence)))
                .ToList();

            if (rememberedLocations.Count == 0)
                return null;

            // Prefer an adjacent location the character remembers — nearest + highest confidence.
            // Speed is per-candidate because terrain (resolved per destination) affects duration.
            var adjacentConnections = _worldMap.GetConnections(currentLocationId);

            var adjacentMatch = adjacentConnections
                .Where(conn => rememberedLocations.Any(r => r.LocationId == conn.TargetLocationId))
                .Select(conn => (
                    conn.TargetLocationId,
                    conn.DistanceMeters,
                    TravelMinutes: TravelDurationComputer.ComputeMinutes(
                        conn.DistanceMeters,
                        _speedProvider.GetSpeedMetersPerMinute(
                            character.Snapshot,
                            _locationService.GetDescriptor(conn.TargetLocationId)?.Terrain ?? TerrainType.Indoor)),
                    BestConfidence: rememberedLocations.First(r => r.LocationId == conn.TargetLocationId).BestConfidence))
                .OrderBy(x => x.TravelMinutes)
                .ThenByDescending(x => x.BestConfidence)
                .Select(x => (MoveTarget?)new MoveTarget(x.TargetLocationId, x.DistanceMeters))
                .FirstOrDefault();

            if (adjacentMatch is not null)
                return adjacentMatch;

            // Fallback within memory: non-adjacent remembered location with best confidence.
            // No graph edge, so assume the configured cross-locale distance.
            var bestRemembered = rememberedLocations
                .OrderByDescending(r => r.BestConfidence)
                .First();

            return new MoveTarget(bestRemembered.LocationId, _options.FallbackTravelDistanceMeters);
        }

        /// <summary>
        /// Scores a candidate location for a given character and requested location type.
        /// Higher score = better match for the character's current needs.
        /// </summary>
        private static double ScoreMoveTarget(
            IHuman character,
            LocationType requestedType,
            double noise,
            double crowding,
            bool privacy)
        {
            var stress = character.Snapshot.Psychology.Stress / 100.0;

            return requestedType switch
            {
                LocationType.Work =>
                    (1.0 - noise) * 0.45 +
                    (1.0 - crowding) * 0.40 +
                    (privacy ? 0.15 : 0.0),

                LocationType.Rest =>
                    (1.0 - noise) * 0.50 +
                    (1.0 - crowding) * 0.20 +
                    (privacy ? 0.30 : 0.0) +
                    stress * 0.15,

                LocationType.Private =>
                    (1.0 - noise) * 0.35 +
                    (1.0 - crowding) * 0.20 +
                    (privacy ? 0.45 : 0.0) +
                    stress * 0.20,

                LocationType.Social =>
                    crowding * 0.45 +
                    (1.0 - noise) * 0.15 +
                    (privacy ? -0.10 : 0.0),

                LocationType.Public =>
                    (1.0 - crowding) * 0.35 +
                    (1.0 - noise) * 0.15,

                _ => 0.0
            };
        }

        #endregion RouteMoveTo

        #region DynamicReachOutRouting

        /// <summary>
        /// Routes <c>ReachOut</c> actions from the previous tick to a concrete interaction target.
        /// Only called for <see cref="CognitiveResolutionLevel.Nearby"/> and
        /// <see cref="CognitiveResolutionLevel.Player"/> characters — see <see cref="OnTick"/>.
        /// </summary>
        /// <remarks>
        /// Target selection uses <see cref="SemanticTargeting.ChooseTarget"/> — characters with
        /// warmer beliefs and higher expected acceptance are preferred. The chosen <see cref="RelationalActKind"/>
        /// is determined by <see cref="ReachOutSpeechActSelector"/> based on relationship depth.
        /// </remarks>
        /// <param name="now">Current simulation time.</param>
        /// <param name="chars">LOD-filtered character subset (Nearby / Player only).</param>
        private void DynamicReachOutRouting(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            // A question is answered because it was asked — before, and independently of, whoever
            // happens to feel like socialising this tick.
            DeliverObligatedReplies(now, chars);

            foreach (var character in chars)
            {
                var reachOut = character.LastOutbox
                    .OfType<ActionCommitted>()
                    .FirstOrDefault(a => a.ActionName is ReachOut or InviteIntimacy);

                if (reachOut is null)
                    continue;

                var locationId = _locationService.GetLocation(character.Id);
                if (locationId is null)
                    continue;

                var candidates = CharacterPerceptionResolver.GetPerceivedCharacters(
                    character, chars, _locationService, _perceptionPolicy, _perceptionOptions);

                if (candidates.Count == 0)
                {
                    // Nobody here to talk to: someone who wants company goes where people are, instead of reaching out to an empty room.
                    if (!(_options.EnableTravelTime && _inTransit.ContainsKey(character.Id))
                        && FindBestMoveTarget(character, locationId, LocationType.Social) is { } company)
                    {
                        CommitMove(character, company, now);
                    }

                    continue;
                }

                // A committed InviteIntimacy is an invitation to whoever is here; nothing else turns it into an interaction.
                var inviting = reachOut.ActionName == InviteIntimacy;
                var targetMode = inviting || character.Snapshot.Behavior.NeedIntimacy >= 55
                    ? SocialTargetMode.Intimacy
                    : SocialTargetMode.ReachOut;

                var target = SemanticTargeting.ChooseTargetWeighted(
                    character, candidates, targetMode, _rng, _options.ReachOutExplorationTemperature);
                if (target is null)
                    continue;

                // Status deference: freely-conferred admiration draws reach-out up the prestige ladder,
                // while coercive dominance is avoided (Henrich & Gil-White 2001; Cheng et al. 2013).
                // Only active when the hierarchy subsystem is wired; preserves legacy targeting otherwise.
                target = ApplyDeference(character, candidates, target);

                var selection = ReachOutSpeechActSelector.SelectSpeechAct(character, target, now, _rng);

                using (_log.BeginCharacterScope(
                    character.Id.Value, "SceneOrchestrator",
                    relatedPersonId: target.Id.Value, locationId: locationId))
                {
                    _log.SceneReachOutRouted(
                        character.Id.Value.ToString(), target.Id.Value.ToString(), selection.Act.ToString(),
                        selection.Familiarity, selection.Trust, selection.Comfort,
                        selection.Closeness, selection.RomanticInterest, selection.HasPrivacy);
                }

                // If the target spoke last in an active exchange, this reach-out becomes a turn-taking
                // response (adjacency pair) instead of a fresh topic (dialogue model B).
                _conversation.TryGetPendingResponse(character.Id, target.Id, now, out var respondingTo);

                // Need-driven request: reaching out while a strong need is unmet (care, hunger, or thirst)
                // turns the reach-out into an ask for help. The planner then picks požádat / vyžadovat /
                // žebrat by the speaker's felt power, and urgency (how far above threshold) pushes a
                // low-power speaker toward pleading. First heuristic trigger — a pending conversational
                // response still wins (the planner prioritises it).
                var intent = inviting ? RelationalActKind.Invite : selection.Act;
                var urgency = 0.0;
                var neediness = Math.Max(
                    character.Snapshot.Psychology.Motivations?.NeedCare ?? 0.0,
                    Math.Max(character.Snapshot.Physiology.Hunger, character.Snapshot.Physiology.Thirst));
                if (!inviting && neediness >= RequestNeedThreshold)
                {
                    intent = RelationalActKind.Request;
                    urgency = Math.Clamp((neediness - RequestNeedThreshold) / (100.0 - RequestNeedThreshold), 0.0, 1.0);
                }

                UtterSpeechAct(
                    now, character, target, locationId, intent, urgency,
                    selection.Closeness, selection.Familiarity, respondingTo);

                TryTouch(now, character, target);
            }
        }

        /// <summary>
        /// Delivers the responses characters owe: where a co-present partner spoke last with an act that
        /// invites a second-pair-part, the response is produced because it is owed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Without this, a reply required the answerer to independently commit a <c>ReachOut</c> action
        /// AND to independently pick the asker out of everyone it could see — so a question was answered
        /// only by coincidence. Turn-taking existed but almost never ran.
        /// </para>
        /// <para>
        /// Runs before the reach-out loop and therefore only ever sees obligations recorded on earlier
        /// ticks, which gives a reply a natural one-tick latency and keeps the pass independent of the
        /// order of <paramref name="chars"/>. Answering also flips the floor in the coordinator, so the
        /// reach-out loop below cannot deliver the same reply twice.
        /// </para>
        /// <para>
        /// An obligation still needs the partner to be co-present and perceivable — someone who walked
        /// off mid-question is not answered — and it lapses on the coordinator's reply window.
        /// </para>
        /// </remarks>
        private void DeliverObligatedReplies(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            foreach (var responder in chars)
            {
                if (!_conversation.TryGetObligation(responder.Id, now, out var otherId, out var pending))
                    continue;

                var locationId = _locationService.GetLocation(responder.Id);
                if (locationId is null)
                    continue;

                // The partner has to still be there to be answered — and perceivable, so the same
                // perception rules that gate reaching out gate replying.
                var candidates = CharacterPerceptionResolver.GetPerceivedCharacters(
                    responder, chars, _locationService, _perceptionPolicy, _perceptionOptions);

                IHuman? other = null;
                foreach (var candidate in candidates)
                {
                    if (candidate.Id == otherId)
                    {
                        other = candidate;
                        break;
                    }
                }

                if (other is null)
                    continue;

                // Relationship state for register/directness; the selector's own act choice is discarded
                // because the adjacency pair decides the kind (the planner prioritises RespondingTo).
                var selection = ReachOutSpeechActSelector.SelectSpeechAct(responder, other, now, _rng);

                UtterSpeechAct(
                    now, responder, other, locationId,
                    intent: selection.Act,
                    urgency: 0.0,
                    closeness: selection.Closeness,
                    familiarity: selection.Familiarity,
                    respondingTo: pending);
            }
        }

        /// <summary>
        /// Plans, logs and delivers one speech act from <paramref name="speaker"/> to
        /// <paramref name="addressee"/>. Shared by the reach-out path and the obligated-reply pass so
        /// both produce acts through identical machinery.
        /// </summary>
        private SpeechAct UtterSpeechAct(
            WDateTime now,
            IHuman speaker,
            IHuman addressee,
            string locationId,
            RelationalActKind intent,
            double urgency,
            double closeness,
            double familiarity,
            SpeechAct? respondingTo,
            WorldObject? subject = null)
        {
            // Plan a fully-specified SpeechAct (register/directness/speaker/addressee) so the act can
            // later be realised as a direct-address utterance, not only a third-person gloss.
            var request = new Dialogue.Planning.SpeechActRequest(
                Intent: intent,
                Speaker: EntityRef.ForHuman(speaker.Id, speaker.Identity.FirstName.Original),
                Addressee: EntityRef.ForHuman(addressee.Id, addressee.Identity.FirstName.Original),
                OccurredAt: now,
                Closeness: closeness,
                Familiarity: familiarity,
                Agreeableness: speaker.Personality.BigFive.Agreeableness,
                Style: speaker.Personality.Communication,
                Power: speaker.Snapshot.Psychology.Dominance,
                Urgency: urgency,
                RespondingTo: respondingTo,
                Subject: subject is null ? null : EntityRef.ForObject(subject, _workCatalog?.Type(subject.TypeId)?.Czech?.Lemma ?? string.Empty));
            var act = _speechActPlanner.Plan(request);
            _conversation.Observe(act, speaker.Id, addressee.Id, now);

            // The words actually said ("Jano, nezajdeš se mnou?") — player-facing, never read back into
            // simulation state, and never throws.
            var utterance = LazyActRealizer.Value.Utter(
                act,
                new Dialogue.Realization.Participant(
                    speaker.Identity.FirstName.Original, speaker.Biology == SexBiology.Female),
                new Dialogue.Realization.Participant(
                    addressee.Identity.FirstName.Original, addressee.Biology == SexBiology.Female),
                NounPhraseOf(subject));

            using (_log.BeginCharacterScope(
                speaker.Id.Value, "SceneOrchestrator",
                relatedPersonId: addressee.Id.Value, locationId: locationId))
            {
                _log.SpeechActUttered(
                    speaker.Id.Value.ToString(),
                    speaker.Id.Value.ToString(),
                    speaker.Identity.FirstName.Original,
                    addressee.Id.Value.ToString(),
                    addressee.Identity.FirstName.Original,
                    act.RelationalKind.ToString(),
                    act.PredicateLemma,
                    act.Register.ToString(),
                    act.Directness.ToString(),
                    utterance,
                    respondingTo is not null,
                    respondingTo?.RelationalKind.ToString() ?? "None");
            }

            var content = new InteractionContent(act);
            addressee.ReceiveEvent(new InteractionProposed(
                now, speaker.Id, addressee.Id, content, speaker.Biology));
            return act;
        }

        /// <summary>The Czech name of the object a request asks for, or null when it has none in the catalog.</summary>
        private Dialogue.Realization.NounPhrase? NounPhraseOf(WorldObject? subject)
        {
            if (subject is null || _workCatalog?.Type(subject.TypeId)?.Czech is not { } noun)
            {
                return null;
            }

            return new Dialogue.Realization.NounPhrase(noun.Lemma, noun.Pattern, Enum.Parse<Grammar.Core.Enums.Gender>(noun.Gender));
        }

        /// <summary>
        /// Applies status deference to a chosen reach-out target. When the status subsystem is wired and
        /// a clearly higher-deference candidate exists (more prestigious, not more coercively dominant),
        /// that candidate is preferred; otherwise the semantically-chosen <paramref name="semanticTarget"/>
        /// is kept unchanged. A no-op (returns <paramref name="semanticTarget"/>) when no ledger is wired.
        /// </summary>
        private IHuman ApplyDeference(IHuman actor, IReadOnlyList<IHuman> candidates, IHuman semanticTarget)
        {
            if (_statusLedger is null)
                return semanticTarget;

            var self = _statusLedger.Get(actor.Id);
            var cfg = _statusLedger.Config;

            IHuman best = semanticTarget;
            var bestBias = StatusMath.DeferenceBias(self, _statusLedger.Get(semanticTarget.Id), cfg);

            foreach (var candidate in candidates)
            {
                if (candidate.Id == actor.Id)
                    continue;

                var bias = StatusMath.DeferenceBias(self, _statusLedger.Get(candidate.Id), cfg);
                if (bias > bestBias)
                {
                    bestBias = bias;
                    best = candidate;
                }
            }

            return best;
        }

        #endregion DynamicReachOutRouting

        #region OrganicMicroPositives

        /// <summary>
        /// Generates organic <see cref="MicroPositive"/> events when a character performs
        /// a creative action (<c>Create</c> or <c>Work</c>) witnessed by someone nearby.
        /// </summary>
        /// <remarks>
        /// One witness is selected at random; a 30 % chance gate keeps the events rare.
        /// Only called for Nearby / Player characters — Background NPCs have Coarse perception
        /// and typically zero co-located witnesses above threshold anyway.
        /// </remarks>
        /// <param name="now">Current simulation time.</param>
        /// <param name="chars">LOD-filtered character subset (Nearby / Player only).</param>
        private void OrganicMicroPositives(WDateTime now, IReadOnlyList<IHuman> chars)
        {
            foreach (var character in chars)
            {
                var justCreated = character.LastOutbox
                    .OfType<ActionCommitted>()
                    .Any(a => a.ActionName is Create or Work);

                if (!justCreated)
                    continue;

                var locationId = _locationService.GetLocation(character.Id);
                if (locationId is null)
                    continue;

                var witnesses = CharacterPerceptionResolver.GetPerceivedCharacters(
                    character, chars, _locationService, _perceptionPolicy, _perceptionOptions);

                if (witnesses.Count == 0)
                    continue;

                // One random witness — only one MicroPositive per creative action per substep.
                var witness = witnesses[_rng.Next(witnesses.Count)];

                if (_rng.NextDouble() < _options.OrganicMicroPositiveChance)
                {
                    character.ReceiveEvent(new MicroPositive(
                        now, witness.Id, character.Id, MemoryMicroEventKinds.Validation));
                }
            }
        }

        #endregion OrganicMicroPositives

        #region TryTouch

        /// <summary>
        /// Attempts a physical touch interaction after a reach-out, if relationship
        /// conditions and privacy context allow it.
        /// </summary>
        /// <remarks>
        /// Touch is gated on <c>Closeness</c>, <c>Comfort</c>, and <c>Attraction</c>
        /// to prevent unrealistic contact between characters who lack the necessary trust.
        /// Privacy context further modulates the probability of intimate touch.
        /// </remarks>
        /// <param name="now">Current simulation time.</param>
        /// <param name="from">Initiating character.</param>
        /// <param name="to">Receiving character.</param>
        private void TryTouch(WDateTime now, IHuman from, IHuman to)
        {
            var edge = from.Snapshot.Relationships.Edges.GetValueOrDefault(to.Id);
            var hasPrivacy = from.Snapshot.InteractionSurface.HasPrivacy;
            var level = ReachOutTouchSelector.SelectTouchLevel(edge, hasPrivacy, _rng);

            if (level is not null)
                to.ReceiveEvent(new TouchAttempted(now, from.Id, to.Id, level.Value));
        }

        #endregion TryTouch
    }
}
