// BirthToNursingTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Attraction;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Reputation;
    using GameEngineTools.Characters.Engines.Status;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Hosting;
    using GameEngineTools.Characters.Hosting.Defaults;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Data;
    using GameEngineTools.World.Location;
    using GameEngineTools.World.Movement;
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Simulation;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;

    /// <summary>A woman close to term runs through the real scene: the child is born, introduced, nursed by its mother and kept with her.</summary>
    [TestClass]
    public sealed class BirthToNursingTests : TestBase
    {
        private static readonly WDateOnly Start = WDateOnly.New(100, 1, 1);

        [TestMethod]
        public void ForcedPregnancy_EndsInABirth_ANursedChild_AndAMotherWhoNurses()
        {
            RunBirth(placeNewborn: true);
        }

        [TestMethod]
        public void ANewbornBornUnplaced_IsBroughtToItsMother_ByTheNursingRoute()
        {
            RunBirth(placeNewborn: false);
        }

        [TestMethod]
        public void ABaby_FollowsItsMotherBetweenLocations_NotOnlyAtFeeding()
        {
            RunBirth(placeNewborn: true, walkMother: true);
        }

        private void RunBirth(bool placeNewborn, bool walkMother = false)
        {
            var rngFactory = ServiceProvider.GetRequiredService<IRandomSourceFactory>();
            var factory = ServiceProvider.GetRequiredService<IHumanFactory>();
            var locations = (DefaultLocationService)ServiceProvider.GetRequiredService<ILocationService>();
            var introducer = ServiceProvider.GetRequiredService<NewbornIntroducer>();
            var clock = new SystemClock(ServiceProvider.GetRequiredService<IWorldClock>(), ServiceProvider.GetRequiredService<WorldTimeSpec>());
            clock.SetNow(WDateTime.New(Start));

            var square = new LocationDescriptor("birth_square", "Square", 0.05, 0.01, 50, false, LocationType.Social);
            locations.RegisterLocation(square);
            ServiceProvider.GetRequiredService<SqliteWorldDatabase>().InsertLocation(square, "r");
            var buffer = ServiceProvider.GetRequiredService<WorldObjectWriteBuffer>();
            SeedEnvironment(buffer, square.Id);
            var otherSquare = new LocationDescriptor("birth_square_b", "Square B", 0.05, 0.01, 50, false, LocationType.Social);
            locations.RegisterLocation(otherSquare);
            ServiceProvider.GetRequiredService<SqliteWorldDatabase>().InsertLocation(otherSquare, "r");
            var apart = 0;
            var tickNumber = 0;

            var mother = factory.Create(Blueprint(rngFactory, 0, SexBiology.Female));
            var father = factory.Create(Blueprint(rngFactory, 1, SexBiology.Male));
            locations.MoveCharacter(mother.Id, square.Id);
            locations.MoveCharacter(father.Id, square.Id);

            var pregnancy = new PregnancyState(father.Id, Start.AddDays(-270), Start.AddDays(10), Discovered: true, DiscoveredOn: Start.AddDays(-200), DaysPregnant: 270);
            mother.RestoreSnapshot(mother.Snapshot with { Physiology = mother.Snapshot.Physiology with { Pregnancy = pregnancy } });

            var orchestrator = new DefaultSceneOrchestrator(
                ServiceProvider.GetRequiredService<IAttractionCalculator>(),
                locations,
                ServiceProvider.GetRequiredService<IPerceptionFidelityPolicy>(),
                new CharacterPerceptionOptions(),
                ServiceProvider.GetRequiredService<ICognitiveResolutionLevelRuntime>(),
                new WorldMap(
                    new Dictionary<string, LocationDescriptor>(),
                    new Dictionary<string, IReadOnlyList<WorldConnection>>(),
                    new Dictionary<string, IReadOnlyList<string>>()),
                ServiceProvider.GetRequiredService<IMovementSpeedProvider>(),
                new Random(7),
                ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger<DefaultSceneOrchestrator>(),
                ServiceProvider.GetRequiredService<IWorldObjectProvider>(),
                new SceneOrchestratorOptions(),
                new CommunityReputationLedger(),
                new StatusLedger());

            var humans = new List<IHuman> { mother, father };
            SimulationScene? scene = null;
            var children = new List<IHuman>();
            var events = new Dictionary<string, int>();
            var options = new SimulationSceneOptions
            {
                Characters = humans,
                LocationService = locations,
                ObjectSnapshotCache = ServiceProvider.GetRequiredService<WorldObjectSnapshotCache>(),
                WriteBuffer = buffer,
                RespawnScheduler = ServiceProvider.GetRequiredService<ObjectRespawnScheduler>(),
                SimulationDays = 30,
                TickStep = WTimeSpan.FromMinutes(30),
                DefaultCharacterLod = CognitiveResolutionLevel.Nearby,
                OnTick = (now, chars) =>
                {
                    if (walkMother && children.Count > 0 && ++tickNumber % 7 == 0)
                    {
                        locations.MoveCharacter(mother.Id, locations.GetLocation(mother.Id) == square.Id ? otherSquare.Id : square.Id);
                    }

                    orchestrator.OnTick(now, chars);
                    if (walkMother && children.Count > 0 && locations.GetLocation(children[0].Id) != locations.GetLocation(mother.Id))
                    {
                        apart++;
                    }

                    foreach (var c in chars)
                    {
                        foreach (var e in c.LastOutbox)
                        {
                            events[e.GetType().Name] = events.GetValueOrDefault(e.GetType().Name) + 1;
                        }
                    }

                    var newborn = introducer.TryIntroduce(mother, chars, now);
                    if (newborn is not null)
                    {
                        if (placeNewborn)
                        {
                            locations.MoveCharacter(newborn.Id, locations.GetLocation(mother.Id)!);
                            orchestrator.InvalidateLocation(locations.GetLocation(mother.Id)!);
                        }

                        scene!.AddCharacter(newborn);
                        children.Add(newborn);
                    }
                },
            };

            scene = new SimulationScene(clock, options, ServiceProvider.GetRequiredService<ICognitiveResolutionLevelRuntime>());
            scene.RunAsync().GetAwaiter().GetResult();

            Console.WriteLine("events: " + string.Join(", ", events.Where(e => e.Key is "ChildBorn" or "MilkRequested" or "InfantOrphaned" or "CharacterDied").Select(e => $"{e.Key}={e.Value}")) + $"; child eaten {children[0].Snapshot.Physiology.EatenKcalTotal:F0} kcal, mother spent {mother.Snapshot.Physiology.SpentKcalTotal:F0} kcal, mother fat {mother.Snapshot.Physiology.EnergyReserve?.FatKg:F1} kg");

            Assert.AreEqual(1, children.Count, "The forced pregnancy must end in exactly one child.");
            Assert.AreEqual(1, events.GetValueOrDefault("ChildBorn"));
            Assert.IsNull(mother.Snapshot.Physiology.Pregnancy, "The pregnancy is over.");
            Assert.IsTrue(events.GetValueOrDefault("MilkRequested") > 0, "A newborn asks for milk.");
            Assert.IsTrue(children[0].Snapshot.Physiology.EatenKcalTotal > 0.0, "The scene feeds it milk from its mother (MilkFed goes to the child's inbox, not its outbox).");
            Assert.AreEqual(0, events.GetValueOrDefault("InfantOrphaned"), "The mother is alive.");
            Assert.IsTrue(mother.Snapshot.Physiology.Postpartum is { IsBreastfeeding: true }, "The mother is nursing.");
            Assert.AreEqual(locations.GetLocation(mother.Id), locations.GetLocation(children[0].Id), "A nursed baby stays where its mother is.");
            Assert.IsTrue(children[0].Snapshot.Physiology.EnergyReserve is null, "A protected infant has no energy reserve of its own.");
            Assert.IsTrue(mother.Snapshot.Physiology.SpentKcalTotal > 0.0);
            Assert.AreEqual(0, apart, "A baby is with its mother after every tick, even when she walks off between two feedings.");
        }

        private static void SeedEnvironment(WorldObjectWriteBuffer buffer, string locationId)
        {
            WorldObject Fixture(string id, WorldObjectCategory category, AffordanceType affordance, bool pickable = false, bool respawns = false)
                => new()
                {
                    Id = id,
                    DisplayName = id,
                    Category = category,
                    LocationId = locationId,
                    IsAvailable = true,
                    IsPickable = pickable,
                    Respawns = respawns,
                    RespawnMinutes = 30,
                    WeightGrams = pickable ? 300 : 500_000,
                    Affordances = ImmutableArray.Create(new WorldObjectAffordance(affordance, 0.8)),
                };

            for (var i = 0; i < 2; i++)
            {
                buffer.AddObject(Fixture($"birth_food_{i}", WorldObjectCategory.Food, AffordanceType.Hunger, pickable: true, respawns: true));
            }

            buffer.AddObject(Fixture("birth_well", WorldObjectCategory.Drink, AffordanceType.Thirst));
            buffer.Flush();
        }

        private static HumanBlueprint Blueprint(IRandomSourceFactory rngFactory, int index, SexBiology sex)
        {
            var id = new HumanId(new Guid(77, 0, (short)index, new byte[8]));
            var identity = new Identity(
                new Name { Original = $"B{index}", Familiar = new[] { $"B{index}" } },
                new Surname { Male = "Birth", Female = "Birth" },
                WDateOnly.New(100 - 26, 1, 1));
            var personality = new Personality(
                new BigFive(0.5, 0.5, 0.5, 0.5, 0.4),
                AttachmentProfile.Secure,
                CommunicationStyle.Direct,
                new MotivationWeights(0.5, 0.5, 0.3, 0.4, 0.5, 0.5, 0.5, 0.6, 0.3),
                Sociosexuality.Intermediate,
                Chronotype.Neutral);
            var genes = new AppearanceGenerator(rngFactory).GenerateBlueprint(sex, seed: 7700 + index);
            return new HumanBlueprint(id, identity, sex, personality, genes, Seed: 7700 + index, Occupation: null);
        }
    }
}
