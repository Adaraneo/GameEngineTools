// EnergyReserveTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Behavior;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Memory;
    using GameEngineTools.Characters.Engines.Objects;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Psychology;
    using GameEngineTools.Characters.Engines.Relationships;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.World.Core.Calendars;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;
    using System;
    using System.Collections.Generic;
    using static GameEngineTools.Characters.Engines.ActionNames;

    /// <summary>Tests of the body's energy stores: fat and fat-free mass moved by the energy balance (docs/plans/energy-reserve.md).</summary>
    [TestClass]
    public class EnergyReserveTests : TestBase
    {
        private static readonly PhysiologyConfig Cfg = new PhysiologyConfig();

        [TestMethod]
        public void Initial_SplitsWeightByBodyFatFraction()
        {
            var r = EnergyMath.Initial(70.0, 0.20, Cfg);

            Assert.AreEqual(14.0, r.FatKg, 1e-9);
            Assert.AreEqual(56.0, r.LeanKg, 1e-9);
            Assert.AreEqual(r.FatKg, r.FatReferenceKg, 1e-9);
        }

        [TestMethod]
        public void BasalKcalPerDay_MatchesMifflinStJeor()
        {
            // 10 x 70 + 6.25 x 175 - 5 x 30 + 5 = 1648.75 (men); women are 166 lower (Mifflin 1990, doi:10.1093/ajcn/51.2.241).
            Assert.AreEqual(1648.75, EnergyMath.BasalKcalPerDay(70.0, 175.0, 30.0, female: false), 1e-9);
            Assert.AreEqual(1482.75, EnergyMath.BasalKcalPerDay(70.0, 175.0, 30.0, female: true), 1e-9);
        }

        [TestMethod]
        public void Apply_ConservesEnergy_InTheEnergyDensitiesOfTheTwoStores()
        {
            var before = EnergyMath.Initial(70.0, 0.20, Cfg);

            var after = EnergyMath.Apply(before, -1000.0, Cfg);

            var energy = (before.FatKg - after.FatKg) * Cfg.FatEnergyKcalPerKg + (before.LeanKg - after.LeanKg) * Cfg.LeanChangeEnergyKcalPerKg;
            Assert.AreEqual(1000.0, energy, 1.0, $"The energy of the mass lost must equal the deficit. Got {energy:F2}.");
        }

        [TestMethod]
        public void Apply_Deficit_TakesFatAndFatFreeMassInTheForbesProportion()
        {
            var before = EnergyMath.Initial(70.0, 0.20, Cfg);

            var after = EnergyMath.Apply(before, -5000.0, Cfg);

            var dFat = before.FatKg - after.FatKg;
            var dLean = before.LeanKg - after.LeanKg;
            Assert.IsTrue(dFat > 0.0 && dLean > 0.0, "A deficit must lose both fat and fat-free mass.");
            Assert.AreEqual(Cfg.ForbesConstantKg / before.FatKg, dLean / dFat, 0.02, "dLean/dFat must be the Forbes constant over the fat mass.");
        }

        [TestMethod]
        public void Apply_AtTheFatFloor_TheRestOfADeficitComesFromFatFreeMass()
        {
            var floor = new EnergyReserveState(Cfg.MinFatKg, 40.0, 14.0);

            var after = EnergyMath.Apply(floor, -1816.0, Cfg);

            Assert.AreEqual(Cfg.MinFatKg, after.FatKg, 1e-9);
            Assert.AreEqual(39.0, after.LeanKg, 1e-6, "1816 kcal below the fat floor is exactly one kilogram of fat-free mass.");
        }

        [TestMethod]
        public void Apply_Surplus_GainsFatAndFatFreeMass()
        {
            var before = EnergyMath.Initial(70.0, 0.20, Cfg);

            var after = EnergyMath.Apply(before, 5000.0, Cfg);

            Assert.IsTrue(after.FatKg > before.FatKg && after.LeanKg > before.LeanKg);
        }

        [TestMethod]
        public void Adaptation_FallsWithFatDepletion_ButNotBelowTheConfiguredMaximum()
        {
            Assert.AreEqual(1.0, EnergyMath.Adaptation(new EnergyReserveState(14.0, 56.0, 14.0), Cfg), 1e-9);
            Assert.AreEqual(1.0 - Cfg.StarvationBmrAdaptationMax, EnergyMath.Adaptation(new EnergyReserveState(0.0, 56.0, 14.0), Cfg), 1e-9);
        }

        [TestMethod]
        public void OneDayWithoutFood_CostsAFractionOfAKilogram()
        {
            var r = EnergyMath.Initial(70.0, 0.20, Cfg);
            var start = EnergyMath.WeightKg(r);

            for (var hour = 0; hour < 24; hour++)
            {
                var action = hour < 8 ? Sleep : null;
                var spent = EnergyMath.ExpenditureKcal(r, action, 1.0, 175.0, 30.0, female: false, Cfg);
                r = EnergyMath.Apply(r, -spent, Cfg);
            }

            var lost = start - EnergyMath.WeightKg(r);
            Assert.IsTrue(lost is > 0.2 and < 1.0, $"A day without food must cost a fraction of a kilogram. Lost {lost:F3} kg.");
        }

        /// <summary>
        /// Bug detector, not a tuning target: nothing in the model was fitted to this. A well-fed man who stops eating reaches BMI 13, the lowest survival
        /// Henry (1990) reports for men (secondary summary), in weeks, the order of the 45-61 days of the Maze hunger strikers (secondary web summaries).
        /// </summary>
        [TestMethod]
        public void FullFast_ReachesTheLowestSurvivableBmi_InWeeksNotDaysOrYears()
        {
            var r = EnergyMath.Initial(70.0, 0.20, Cfg);
            const double heightCm = 175.0;
            var days = 0;

            while (days < 400 && EnergyMath.WeightKg(r) / Math.Pow(heightCm / 100.0, 2) > 13.0)
            {
                for (var hour = 0; hour < 24; hour++)
                {
                    var spent = EnergyMath.ExpenditureKcal(r, hour < 8 ? Sleep : null, 1.0, heightCm, 30.0, female: false, Cfg);
                    r = EnergyMath.Apply(r, -spent, Cfg);
                }

                days++;
            }

            Assert.IsTrue(days is >= 35 and <= 90, $"BMI 13 must come after weeks of fasting. Got {days} days.");
        }

        [TestMethod]
        public void Tick_FirstTick_SetsTheStoresFromTheBodyInTheContext()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(action: null, bodyMassKg: 80.0, heightCm: 180.0, bodyFatFraction: 0.25);

            engine.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());

            var r = engine.State.EnergyReserve!;
            Assert.AreEqual(20.0, r.FatReferenceKg, 1e-9);
            Assert.AreEqual(80.0, EnergyMath.WeightKg(r), 0.5, "One hour of expenditure changes the weight by a few grams only.");
        }

        [TestMethod]
        public void Tick_WorkSpendsMoreThanSleep()
        {
            var working = BuildEngine();
            var sleeping = BuildEngine();

            working.Tick(new WDateTime(0), WTimeSpan.FromHours(4), BuildContext(Reap, 70.0, 175.0, 0.20), new EventCollector());
            sleeping.Tick(new WDateTime(0), WTimeSpan.FromHours(4), BuildContext(Sleep, 70.0, 175.0, 0.20), new EventCollector());

            Assert.IsTrue(EnergyMath.WeightKg(working.State.EnergyReserve!) < EnergyMath.WeightKg(sleeping.State.EnergyReserve!),
                "Reaping must burn more of the stores than sleeping.");
        }

        [TestMethod]
        public void Handle_FoodConsumed_PutsTheEnergyInTheGut_AndTheTickAbsorbsItAtTheConfiguredRate()
        {
            var fed = BuildEngine();
            var fasting = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);

            fed.Handle(new FoodConsumed(new WDateTime(0), ctx.Id, "bread_1", 800.0), ctx, new EventCollector());
            Assert.AreEqual(800.0, fed.State.GutKcal, 1e-9);

            fed.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());
            fasting.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());

            Assert.AreEqual(800.0 - Cfg.EnergyAbsorptionKcalPerHour, fed.State.GutKcal, 1e-6, "One hour absorbs at most the configured rate.");
            Assert.IsTrue(EnergyMath.WeightKg(fed.State.EnergyReserve!) > EnergyMath.WeightKg(fasting.State.EnergyReserve!), "The absorbed energy must leave the body heavier than fasting.");
        }

        [TestMethod]
        public void Handle_FoodConsumed_WithoutAnEnergyValue_UsesTheUnsourcedPortion()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);

            engine.Handle(new FoodConsumed(new WDateTime(0), ctx.Id, "forest_nuts_01", null), ctx, new EventCollector());

            Assert.AreEqual(Cfg.UnsourcedPortionKcal, engine.State.GutKcal, 1e-9);
        }

        [TestMethod]
        public void Handle_FoodConsumed_ByAnotherCharacter_IsIgnored()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);

            engine.Handle(new FoodConsumed(new WDateTime(0), new HumanId(Guid.NewGuid()), "bread_1", 800.0), ctx, new EventCollector());

            Assert.AreEqual(0.0, engine.State.GutKcal, 1e-9);
        }

        [TestMethod]
        public void PortionKcal_IsTheCatalogDensityTimesTheWeightOfTheItem()
        {
            var catalog = EngineTests.Utils.TestWork.Catalog;
            var bread = GameEngineTools.World.Work.WorkObjects.CreateItem(catalog, "bread", "loc", new WDateTime(0), null);

            // Bread, whole-wheat: 252 kcal per 100 g (USDA FDC 172688), a 300 g loaf.
            Assert.AreEqual(756.0, FoodEnergy.PortionKcal(bread, catalog, GameEngineTools.World.Objects.Crops.CropConfig.Default)!.Value, 1e-6);
        }

        [TestMethod]
        public void PortionKcal_OfAFoodStore_IsOneUnitOfGrain()
        {
            var catalog = EngineTests.Utils.TestWork.Catalog;
            var crop = GameEngineTools.World.Objects.Crops.CropConfig.Default;
            var store = GameEngineTools.World.Objects.Crops.GrainStores.CreateFoodStore("loc", 5);

            // Wheat, hard red winter: 327 kcal per 100 g (USDA FDC 168890).
            Assert.AreEqual(crop.GramsPerUnit * 3.27, FoodEnergy.PortionKcal(store, catalog, crop)!.Value, 1e-6);
        }

        [TestMethod]
        public void PortionKcal_OfAnObjectWithoutAnEnergyValue_IsNull()
        {
            var catalog = EngineTests.Utils.TestWork.Catalog;
            var water = new GameEngineTools.World.Objects.WorldObject { Id = "w", DisplayName = "Water", Category = GameEngineTools.World.Objects.WorldObjectCategory.Drink, LocationId = "loc", WeightGrams = 500 };

            Assert.IsNull(FoodEnergy.PortionKcal(water, catalog, GameEngineTools.World.Objects.Crops.CropConfig.Default));
        }

        private static DefaultPhysiologyEngine BuildEngine()
        {
            var cfg = Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false));
            var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
            return new DefaultPhysiologyEngine(
                cfg, Options.Create(new MenstrualCycleConfig()), factory, new ZeroRandom(),
                biology: SexBiology.Male,
                birthDate: WDateOnly.New(100, 1, 1),
                now: WDateOnly.New(130, 1, 1));
        }

        private static IHumanContext BuildContext(string? action, double bodyMassKg, double heightCm, double bodyFatFraction, PlannedAction? plan = null)
        {
            var physio = new PhysiologyState(70, 2, 25, 20, 5, 10, 0, null);
            var psych = new PsychologyState(0.1, 0.4, 0.5, 20, 10, DiscreteEmotion.Neutral);
            var current = plan ?? (action is not null ? new PlannedAction(action, new WDateTime(0), WTimeSpan.FromHours(4), 50) : null);

            var snapshot = new EnginesSnapshot(
                physio, psych,
                new BehaviorState(40, 20, 15, 40, 50, 30, current),
                new InteractionSurface(null, false, double.NaN, double.NaN, SurfaceKind.Unknown),
                new RelationshipState(new Dictionary<HumanId, RelationshipEdge>()),
                new MemoryIndex(new List<EpisodicMemory>()));

            return new HumanContext
            {
                Id = new HumanId(Guid.NewGuid()),
                Biology = SexBiology.Male,
                Personality = new Personality(
                    new BigFive(0.5, 0.5, 0.5, 0.5, 0.5),
                    AttachmentProfile.Secure,
                    CommunicationStyle.Direct,
                    new MotivationWeights(0.5, 0.5, 0.3, 0.4, 0.5, 0.5, 0.5, 0.6, 0.4),
                    Sociosexuality.Intermediate,
                    Chronotype.Neutral),
                Snapshot = snapshot,
                BodyMassKg = bodyMassKg,
                HeightCm = heightCm,
                BodyFatFraction = bodyFatFraction,
                Random = new ZeroRandom(),
                Logger = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)).CreateLogger("Test"),
                EventBus = new NullEventBus(),
                Scheduler = new NullScheduler()
            };
        }
    }
}
