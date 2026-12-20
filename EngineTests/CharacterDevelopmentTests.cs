// CharacterDevelopmentTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Behavior;
    using GameEngineTools.Characters.Engines.Behavior.Modifiers;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Memory;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Psychology;
    using GameEngineTools.Characters.Engines.Relationships;
    using GameEngineTools.Characters.Engines.SemanticMemory;
    using GameEngineTools.Characters.Engines.Sleep;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Hosting;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using static GameEngineTools.Characters.Engines.ActionNames;
    using GenProjector = GameEngineTools.Characters.Generation.AppearanceProjector;

    [TestClass]
    public class CharacterDevelopmentTests : TestBase
    {
        [TestMethod]
        public void DevelopmentPolicy_GatesAdultActionsByStadium()
        {
            var policy = new DefaultCharacterDevelopmentPolicy();

            Assert.IsFalse(policy.AllowsAction(StadiumType.Baby, Work));
            Assert.IsFalse(policy.AllowsAction(StadiumType.Baby, ReachOut));
            Assert.IsTrue(policy.AllowsAction(StadiumType.Baby, Eat));

            Assert.IsFalse(policy.AllowsAction(StadiumType.Child, InviteIntimacy));
            Assert.IsTrue(policy.AllowsAction(StadiumType.Child, ReachOut));

            Assert.IsFalse(policy.AllowsAction(StadiumType.Teenager, InviteIntimacy));
            Assert.IsTrue(policy.AllowsAction(StadiumType.Adult, InviteIntimacy));
        }

        [TestMethod]
        public void OrchestratedHuman_ReportsRuntimeBabyStadiumFromBirthDate()
        {
            var generator = ServiceProvider.GetRequiredService<IChildBlueprintGenerator>();
            var factory = ServiceProvider.GetRequiredService<IHumanFactory>();
            var bornOn = ServiceProvider.GetRequiredService<IClock>().Now.Date;

            var child = factory.Create(generator.Generate(
                Parent(SexBiology.Female, 165, HairColorNatural.Brown),
                Parent(SexBiology.Male, 185, HairColorNatural.Black),
                bornOn,
                seed: 1234));

            Assert.AreEqual(0, child.Age);
            Assert.AreEqual(StadiumType.Baby, child.Stadium);
            Assert.IsNull(child.AttractionProfile);
            Assert.AreEqual(Sociosexuality.Restricted, child.Personality.Sociosexuality);
            Assert.AreEqual(0.0, child.Personality.Motivation.Sexuality, 0.0001);
        }

        [TestMethod]
        public void ChildBlueprintGenerator_SameSeedProducesSameInheritedTraits()
        {
            var generator = ServiceProvider.GetRequiredService<IChildBlueprintGenerator>();
            var mother = Parent(SexBiology.Female, 162, HairColorNatural.Red);
            var father = Parent(SexBiology.Male, 188, HairColorNatural.Black);
            var bornOn = WDateOnly.New(100, 1, 1);

            var a = generator.Generate(mother, father, bornOn, seed: 42);
            var b = generator.Generate(mother, father, bornOn, seed: 42);

            Assert.AreEqual(a.Biology, b.Biology);
            Assert.AreEqual(a.Identity.BirthDate, b.Identity.BirthDate);
            Assert.AreEqual(mother.Identity.LastName, a.Identity.LastName);
            Assert.AreEqual(a.GeneticBlueprint, b.GeneticBlueprint);
            Assert.AreEqual(a.Personality, b.Personality);
            Assert.AreEqual(a.Id, b.Id, "The same seed gives the same child id, so runs repeat.");
            Assert.AreNotEqual(a.Id, generator.Generate(mother, father, bornOn, seed: 43).Id);
            Assert.IsTrue(GenProjector.Project(a.GeneticBlueprint, ageYears: 0.5).Body.Proportions.HeightCm is >= 45 and <= 95);
        }

        [TestMethod]
        public void NewbornIntroducer_CreatesTheChildOfABirthEvent_AndNothingWithoutOne()
        {
            var introducer = ServiceProvider.GetRequiredService<NewbornIntroducer>();
            var now = ServiceProvider.GetRequiredService<IClock>().Now;
            var mother = Parent(SexBiology.Female, 165, HairColorNatural.Brown);
            var father = Parent(SexBiology.Male, 185, HairColorNatural.Black);
            var everyone = new IHuman[] { mother, father };

            Assert.IsNull(introducer.TryIntroduce(mother, everyone, now), "No birth event, no child.");

            mother.Outbox = new IDomainEvent[] { new ChildBorn(now, mother.Id, father.Id) };
            Assert.IsNull(introducer.TryIntroduce(mother, new IHuman[] { mother }, now), "Without the father among the characters there is no child.");

            var child = introducer.TryIntroduce(mother, everyone, now);

            Assert.IsNotNull(child);
            Assert.AreEqual(StadiumType.Baby, child.Stadium);
            Assert.AreNotEqual(mother.Id, child.Id);
            Assert.AreNotEqual(father.Id, child.Id);
        }

        [TestMethod]
        public void BehaviorEngine_BabyDoesNotCommitWorkOrIntimacy()
        {
            var engine = new DefaultBehaviorEngine(
                Options.Create(new BehaviorConfig()),
                Options.Create(new SleepConfig()),
                LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)),EngineTests.Utils.TestWork.Catalog, 
                new DefaultCharacterDevelopmentPolicy());
            var ctx = BabyContext();
            var outbox = new EventCollector();

            engine.Tick(WDateTime.New(100, 1, 1), WTimeSpan.FromHours(1), ctx, outbox);

            var committed = outbox.Drain().OfType<ActionCommitted>().ToList();
            Assert.IsFalse(committed.Any(ev => ev.ActionName is Work or Create or InviteIntimacy or ReachOut));
        }

        [TestMethod]
        public void BehaviorEngine_BabyGateAlsoCatchesCandidatesAddedByModifiers()
        {
            var engine = new DefaultBehaviorEngine(
                Options.Create(new BehaviorConfig()),
                Options.Create(new SleepConfig()),
                LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)), EngineTests.Utils.TestWork.Catalog,
                new DefaultCharacterDevelopmentPolicy());
            engine.AddModifier(new InjectingModifier(Create));
            var outbox = new EventCollector();

            engine.Tick(WDateTime.New(100, 1, 1), WTimeSpan.FromHours(1), BabyContext(), outbox);

            Assert.IsFalse(outbox.Drain().OfType<ActionCommitted>().Any(ev => ev.ActionName == Create), "A modifier added a forbidden action after the first gate.");
        }

        [TestMethod]
        public void BehaviorEngine_ABabyDoesNotWalkToBedOnItsOwn_AnAdultInTheSameStateDoes()
        {
            var baby = SleepyOnAPublicSquare(WDateOnly.New(100, 1, 1));
            var adult = SleepyOnAPublicSquare(WDateOnly.New(70, 1, 1));

            Assert.IsTrue(CommittedActions(adult).Contains(MoveToRest), "Control: a sleepy adult away from a bed goes to bed.");
            Assert.IsFalse(CommittedActions(baby).Contains(MoveToRest), "A Baby is carried, it does not choose the walk.");
        }

        [TestMethod]
        public void DevelopmentPolicy_StageBoundaryFollowsTheConfiguredAge()
        {
            var ctx = BabyContext();
            var fourYearsLater = WDateTime.New(104, 1, 2);

            var byDefault = new DefaultCharacterDevelopmentPolicy().ResolveStadium(ctx, fourYearsLater);
            var later = new DefaultCharacterDevelopmentPolicy(StadiumThresholds.Default with { ChildMin = 5 }).ResolveStadium(ctx, fourYearsLater);

            Assert.AreEqual(StadiumType.Child, byDefault);
            Assert.AreEqual(StadiumType.Baby, later);
        }

        [TestMethod]
        public void StadiumThresholds_ConfigureMovesTheBoundaryForEveryLookup()
        {
            Assert.AreEqual(StadiumType.Child, StadiumResolver.Resolve(4));

            StadiumThresholds.Configure(StadiumThresholds.Default with { ChildMin = 5 });

            Assert.AreEqual(StadiumType.Baby, StadiumResolver.Resolve(4));
            Assert.AreEqual(StadiumType.Baby, new DefaultCharacterDevelopmentPolicy().ResolveStadium(BabyContext(), WDateTime.New(104, 1, 2)));
        }

        [TestMethod]
        public void StadiumThresholds_BindFromTheConfigurationSection()
        {
            var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Characters:Stadium:ChildMin"] = "5" })
                .Build();
            var provider = new ServiceCollection().AddOptions<StadiumThresholds>().Bind(config.GetSection("Characters:Stadium")).Services.BuildServiceProvider();

            var bound = provider.GetRequiredService<IOptions<StadiumThresholds>>().Value;

            Assert.AreEqual(5, bound.ChildMin);
            Assert.AreEqual(12, bound.TeenagerMin);
        }

        [TestMethod]
        public void StadiumThresholds_RejectsBoundariesThatDoNotRise()
        {
            Assert.ThrowsExactly<ArgumentException>(() => StadiumThresholds.Configure(StadiumThresholds.Default with { TeenagerMin = 2 }));
        }

        [TestMethod]
        public void BehaviorConfig_ChildSoftBlockZeroesTheListedActionsAndKeepsTheCandidates()
        {
            var blocked = new HashSet<string>(new BehaviorConfig().ChildSoftBlockedActions.Split(','));
            var candidates = new List<BehaviorCandidate>
            {
                new(Produce, 40, WTimeSpan.FromHours(1), BehaviorDomain.Competence),
                new(UseObjectForWork, 30, WTimeSpan.FromHours(1), BehaviorDomain.Competence),
                new(Eat, 50, WTimeSpan.FromHours(1), BehaviorDomain.Physiological),
                new(ReachOut, 20, WTimeSpan.FromHours(1), BehaviorDomain.Social)
            };

            DefaultBehaviorEngine.ZeroBlockedUtility(candidates, blocked);

            Assert.AreEqual(4, candidates.Count);
            Assert.AreEqual(0.0, candidates.Single(c => c.Name == Produce).Utility);
            Assert.AreEqual(0.0, candidates.Single(c => c.Name == UseObjectForWork).Utility);
            Assert.AreEqual(50.0, candidates.Single(c => c.Name == Eat).Utility);
            Assert.AreEqual(20.0, candidates.Single(c => c.Name == ReachOut).Utility);
        }

        private static IHumanContext BabyContext()
        {
            var self = new HumanId(Guid.NewGuid());
            var target = new HumanId(Guid.NewGuid());
            var personality = new Personality(
                new BigFive(0.7, 0.1, 0.5, 0.6, 0.8),
                AttachmentProfile.Secure,
                CommunicationStyle.Direct,
                new MotivationWeights(1.0, 1.0, 0.2, 0.4, 1.0, 0.5, 1.0, 1.0, 1.0),
                Sociosexuality.Restricted,
                Chronotype.Neutral);
            var snapshot = new EnginesSnapshot(
                new PhysiologyState(95, 0, 5, 5, 0, 0, 0, null),
                new PsychologyState(0.1, 0.5, 0.5, 5, 0, DiscreteEmotion.Neutral),
                new BehaviorState(10, 5, 5, 90, 95, 90, null),
                new InteractionSurface("private", true, 0.1, 0.1, SurfaceKind.Private),
                new RelationshipState(new Dictionary<HumanId, RelationshipEdge>
                {
                    [target] = new(
                        self,
                        target,
                        Like: 80,
                        Trust: 80,
                        Familiarity: 80,
                        AestheticAttraction: 80,
                        PhysicalAttraction: 80,
                        IntimateAffinity: 80,
                        SexualInterest: 80,
                        Closeness: 80,
                        Respect: 80,
                        Comfort: 80,
                        Breakdown: new DomainBreakdown(60, 60, 60, 60, 80))
                }),
                new MemoryIndex(new List<EpisodicMemory>()),
                SemanticMemoryState.Empty);

            return new HumanContext
            {
                Id = self,
                Identity = new Identity(
                    new Name { Original = "Baby", Familiar = new[] { "Baby" } },
                    new Surname { Male = "Test", Female = "Test" },
                    WDateOnly.New(100, 1, 1)),
                Biology = SexBiology.Female,
                Personality = personality,
                PsychologyProfile = PsychologicalProfile.FromPersonality(personality),
                Snapshot = snapshot,
                Random = new NeverConflictRandom(),
                Logger = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)).CreateLogger("Test"),
                EventBus = new LocalNullEventBus(),
                Scheduler = new LocalNullScheduler()
            };
        }

        private static LocalHuman Parent(SexBiology biology, double height, HairColorNatural hairColor)
        {
            var id = new HumanId(Guid.NewGuid());
            var personality = new Personality(
                new BigFive(0.55, 0.60, 0.45, 0.65, 0.35),
                AttachmentProfile.Secure,
                CommunicationStyle.Direct,
                new MotivationWeights(0.6, 0.5, 0.3, 0.4, 0.5, 0.5, 0.4, 0.6, 0.5),
                Sociosexuality.Intermediate,
                Chronotype.Neutral);

            return new LocalHuman(
                id,
                new Identity(
                    new Name { Original = biology == SexBiology.Female ? "ParentA" : "ParentB", Familiar = new[] { "Parent" } },
                    new Surname { Male = "Inherited", Female = "Inherited" },
                    WDateOnly.New(70, 1, 1)),
                biology,
                personality,
                TestAppearanceFactory.Build(
                    heightCm: height,
                    frame: BodyFrame.Medium,
                    skinTone: SkinTone.Light,
                    eyeColor: EyeColor.Brown,
                    hairColor: hairColor,
                    hairType: HairType.Wavy,
                    faceShape: FaceShape.Oval,
                    shoulderBreadthCm: 42,
                    hipBreadthCm: 38,
                    noseProjection: 0.5,
                    lipFullness: 0.55));
        }

        private static IHumanContext SleepyOnAPublicSquare(WDateOnly birthDate)
        {
            var ctx = (HumanContext)BabyContext();
            var snapshot = ctx.Snapshot with
            {
                Physiology = ctx.Snapshot.Physiology with { Energy = 40, SleepPropensity = 1.0 },
                InteractionSurface = new InteractionSurface("square", false, 0.1, 0.1, SurfaceKind.Public)
            };
            ctx.Snapshot = snapshot;
            ctx.Identity = ctx.Identity with { BirthDate = birthDate };
            return ctx;
        }

        private static List<string> CommittedActions(IHumanContext ctx)
        {
            var engine = new DefaultBehaviorEngine(
                Options.Create(new BehaviorConfig()),
                Options.Create(new SleepConfig()),
                LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)), EngineTests.Utils.TestWork.Catalog,
                new DefaultCharacterDevelopmentPolicy());
            var outbox = new EventCollector();

            engine.Tick(WDateTime.New(100, 1, 1), WTimeSpan.FromHours(1), ctx, outbox);

            return outbox.Drain().OfType<ActionCommitted>().Select(ev => ev.ActionName).ToList();
        }

        private sealed class InjectingModifier : IBehaviorModifierEngine
        {
            private readonly string _actionName;

            public InjectingModifier(string actionName)
            {
                _actionName = actionName;
            }

            public void Modify(BehaviorContext context, List<BehaviorCandidate> candidates)
            {
                candidates.Add(new BehaviorCandidate(_actionName, 500.0, WTimeSpan.FromHours(1), BehaviorDomain.Competence));
            }
        }

        private sealed class LocalHuman : IHuman
        {
            public LocalHuman(HumanId id, Identity identity, SexBiology biology, Personality personality, PhysicalAppearance appearance)
            {
                Id = id;
                Identity = identity;
                Biology = biology;
                Personality = personality;
                PsychologyProfile = PsychologicalProfile.FromPersonality(personality);
                PhysicalAppearance = appearance;
            }

            public HumanId Id { get; }
            public Identity Identity { get; }
            public SexBiology Biology { get; }
            public Personality Personality { get; }
            public PsychologicalProfile PsychologyProfile { get; }
            public PhysicalAppearance PhysicalAppearance { get; }
            public AttractionProfile AttractionProfile => null!;
            public EnginesSnapshot Snapshot => default!;
            public IReadOnlyList<IDomainEvent> Outbox { get; set; } = Array.Empty<IDomainEvent>();
            public IReadOnlyList<IDomainEvent> LastOutbox => Outbox;
            public int Age => 30;
            public StadiumType Stadium => StadiumType.Adult;

            public void Tick(WDateTime now, WTimeSpan dt)
            { }

            public void ReceiveEvent(IDomainEvent @event)
            { }

            public void RestoreSnapshot(EnginesSnapshot snapshot)
            { }

            public void FlushInbox()
            { }

            public void RestoreSnapshot(EnginesSnapshot snapshot, WDateOnly today = default) => RestoreSnapshot(snapshot);

            public int CompareTo(IHuman? other)
            {
                throw new NotImplementedException();
            }
        }

        private sealed class NeverConflictRandom : IRandomSource
        {
            public int Next(int min, int max) => min;

            public double NextUnit() => 0;

            public bool Chance(double p) => false;
        }
    }
}
