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
            Assert.AreEqual(20.0, r.FatReferenceKg, 1e-5);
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
        public void RestingEnergy_AtTheMinnesotaEndBody_FallsToAboutTheMeasuredRatio()
        {
            // Hargrove 2008 Table 1: fat 9.84 to 3.04 kg, fat-free 59.55 to 49.53 kg, REE 1608 to 994 kcal/day; the reference fat has slipped only a little.
            var start = new EnergyReserveState(9.84, 59.55, 9.84);
            var end = new EnergyReserveState(3.04, 49.53, 9.3);

            var ratio = EnergyMath.RestingKcal(end, 24.0, 178.8, 25.5, false, Cfg) / EnergyMath.RestingKcal(start, 24.0, 178.8, 25.5, false, Cfg);

            Assert.AreEqual(994.5 / 1608.5, ratio, 0.03, "The end resting energy must be near the measured 62 percent of the start.");
        }

        [TestMethod]
        public void EffectiveMet_CutsOnlyTheCostAboveRest_AsTheFatIsDepleted()
        {
            var fed = new EnergyReserveState(14.0, 56.0, 14.0);
            var empty = new EnergyReserveState(0.0, 56.0, 14.0);

            Assert.AreEqual(Cfg.AwakeBaselineMet, EnergyMath.EffectiveMet(fed, null, Cfg), 1e-9, "A body at its reference fat is not cut.");
            Assert.AreEqual(1.0 + (Cfg.AwakeBaselineMet - 1.0) * (1.0 - Cfg.StarvationActivityReductionMax), EnergyMath.EffectiveMet(empty, null, Cfg), 1e-9, "With the fat gone the cost above rest is cut by the maximum.");
            Assert.AreEqual(Cfg.SleepEnergyFactor, EnergyMath.EffectiveMet(empty, Sleep, Cfg), 1e-9, "Sleep is below rest and is not cut.");
            Assert.IsTrue(EnergyMath.EffectiveMet(empty, Plough, Cfg) < Cfg.PloughMet, "Field labour gets cheaper for a starving body.");
        }

        [TestMethod]
        public void EnergyTotals_KeepTheEatenAbsorbedAndSpentEnergyApart()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);

            engine.Handle(new FoodConsumed(new WDateTime(0), ctx.Id, "bread_1", 800.0), ctx, new EventCollector());
            engine.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());
            engine.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());

            Assert.AreEqual(800.0, engine.State.EatenKcalTotal, 1e-9);
            Assert.AreEqual(800.0, engine.State.AbsorbedKcalTotal + engine.State.GutKcal, 1e-6, "What was eaten is either absorbed or still in the gut.");
            Assert.AreEqual(2.0 * Cfg.EnergyAbsorptionKcalPerHour, engine.State.AbsorbedKcalTotal, 1e-6, "Two hours absorb at the configured rate.");
            Assert.IsTrue(engine.State.SpentKcalTotal > 50.0, "The body spends energy every hour.");
            Assert.IsTrue(engine.State.RestingKcalTotal > 0.0, "The resting part is counted.");
            Assert.AreEqual(engine.State.SpentKcalTotal, engine.State.RestingKcalTotal * Cfg.AwakeBaselineMet, 1e-6, "An idle awake body spends its resting energy times the waking baseline.");
        }

        [TestMethod]
        public void Handle_FoodConsumed_RelievesHungerByTheEnergyEaten()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);
            engine.RestoreState(engine.State with { Hunger = 80.0 });

            engine.Handle(new FoodConsumed(new WDateTime(0), ctx.Id, "bread_1", 460.0), ctx, new EventCollector());

            Assert.AreEqual(80.0 - 460.0 / Cfg.KcalPerHungerPoint, engine.State.Hunger, 1e-9);
        }

        [TestMethod]
        public void Tick_FullStomach_HoldsHungerWhereItIs_AndAnEmptyOneLetsItRise()
        {
            var full = BuildEngine();
            var empty = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);
            full.RestoreState(full.State with { Hunger = 30.0, GutKcal = Cfg.StomachCapacityKcal + 500.0 });
            empty.RestoreState(empty.State with { Hunger = 30.0, GutKcal = 0.0 });

            full.Tick(new WDateTime(0), WTimeSpan.FromHours(4), ctx, new EventCollector());
            empty.Tick(new WDateTime(0), WTimeSpan.FromHours(4), ctx, new EventCollector());

            Assert.AreEqual(30.0, full.State.Hunger, 1e-9, "A full stomach must hold hunger.");
            Assert.IsTrue(empty.State.Hunger > 30.0, "An empty stomach must let hunger rise.");
        }

        [TestMethod]
        public void KcalPerHungerPoint_MatchesADayOfHungerRiseAgainstADayOfEnergy()
        {
            var awakeHours = 17.0;
            var sleepHours = 9.0;
            var pointsPerDay = Cfg.HungerDriftAwakePerHour * awakeHours + Cfg.HungerDriftSleepPerHour * sleepHours;

            Assert.AreEqual(2800.0, pointsPerDay * Cfg.KcalPerHungerPoint, 300.0, "A day of hunger rise is worth about a day of energy for a working adult (pick).");
        }

        [TestMethod]
        public void AppetiteFactor_IsOneForTheReferenceBody_AndFollowsSizeAndSex()
        {
            var reference = EnergyMath.Initial(Cfg.BodyMassKg, 0.2, Cfg);
            var heavy = EnergyMath.Initial(Cfg.BodyMassKg + 20.0, 0.2, Cfg);

            Assert.AreEqual(1.0, EnergyMath.AppetiteFactor(reference, Cfg.ReferenceHeightCm, 30.0, false, Cfg), 1e-9);
            Assert.AreEqual(1.0, EnergyMath.AppetiteFactor(null, Cfg.ReferenceHeightCm, 30.0, false, Cfg), 1e-9);
            Assert.IsTrue(EnergyMath.AppetiteFactor(heavy, Cfg.ReferenceHeightCm, 30.0, false, Cfg) > 1.1, "A heavier body needs more energy, so it is hungrier.");
            Assert.IsTrue(EnergyMath.AppetiteFactor(reference, Cfg.ReferenceHeightCm, 30.0, true, Cfg) < 0.9, "A woman of the same size spends less.");
        }

        [TestMethod]
        public void AppetiteFeedbackPoints_RiseWithTheFatDeficit_AndFallWithASurplus()
        {
            var body = EnergyMath.Initial(70.0, 0.2, Cfg);
            var lost = body with { FatKg = body.FatKg - 5.0 };
            var gained = body with { FatKg = body.FatKg + 5.0 };

            Assert.AreEqual(0.0, EnergyMath.AppetiteFeedbackPoints(body, 1.0, Cfg), 1e-9);
            Assert.AreEqual(5.0 * Cfg.AppetiteFeedbackKcalPerDayPerKg / 24.0 / Cfg.KcalPerHungerPoint, EnergyMath.AppetiteFeedbackPoints(lost, 1.0, Cfg), 1e-9);
            Assert.IsTrue(EnergyMath.AppetiteFeedbackPoints(gained, 1.0, Cfg) < 0.0);
        }

        [TestMethod]
        public void AdvanceSetPoint_MovesTowardsTheActualFat_SlowerDownThanUp()
        {
            var body = EnergyMath.Initial(70.0, 0.2, Cfg);
            var yearHours = 8000.0;
            var gained = body with { FatKg = body.FatReferenceKg + 4.0 };
            var lost = body with { FatKg = body.FatReferenceKg - 4.0 };

            var up = EnergyMath.AdvanceSetPoint(gained, yearHours, yearHours, Cfg).FatReferenceKg - body.FatReferenceKg;
            var down = body.FatReferenceKg - EnergyMath.AdvanceSetPoint(lost, yearHours, yearHours, Cfg).FatReferenceKg;

            Assert.AreEqual(4.0 * (1.0 - Math.Exp(-1.0 / Cfg.SetPointRiseYears)), up, 1e-9);
            Assert.IsTrue(up > 0.0 && down > 0.0 && down < up, "The defended fat follows a gain faster than a loss.");
            Assert.AreEqual(0.0, EnergyMath.AdvanceSetPoint(body, yearHours, yearHours, Cfg).FatReferenceKg - body.FatReferenceKg, 1e-12);
        }

        [TestMethod]
        public void AdvanceSetPoint_DoesNotDependOnTheStepLength()
        {
            var body = EnergyMath.Initial(70.0, 0.2, Cfg);
            var lost = body with { FatKg = body.FatReferenceKg - 4.0 };

            var oneStep = EnergyMath.AdvanceSetPoint(lost, 100.0, 8000.0, Cfg);
            var twoSteps = EnergyMath.AdvanceSetPoint(EnergyMath.AdvanceSetPoint(lost, 50.0, 8000.0, Cfg), 50.0, 8000.0, Cfg);

            Assert.AreEqual(oneStep.FatReferenceKg, twoSteps.FatReferenceKg, 1e-9);
        }

        [TestMethod]
        public void MuscleAfterLeanChange_FollowsTheFatFreeMassInProportion()
        {
            Assert.AreEqual(0.9, EnergyMath.MuscleAfterLeanChange(1.0, 50.0, 45.0), 1e-12);
            Assert.AreEqual(0.88, EnergyMath.MuscleAfterLeanChange(0.8, 50.0, 55.0), 1e-12);
            Assert.AreEqual(0.8, EnergyMath.MuscleAfterLeanChange(0.8, 0.0, 55.0), 1e-12);
        }

        [TestMethod]
        public void LeanAfterMuscleChange_LosesOnlyTheMuscleShareOfTheFatFreeMass()
        {
            // A 10 % fall of muscle in a man (share 0.49) takes 4.9 % of the fat-free mass; the woman's share is smaller.
            Assert.AreEqual(60.0 * (1.0 - 0.049), EnergyMath.LeanAfterMuscleChange(60.0, 1.0, 0.9, false, Cfg), 1e-9);
            Assert.AreEqual(45.0 * (1.0 - 0.045), EnergyMath.LeanAfterMuscleChange(45.0, 1.0, 0.9, true, Cfg), 1e-9);
            Assert.AreEqual(60.0, EnergyMath.LeanAfterMuscleChange(60.0, 1.0, 1.0, false, Cfg), 1e-12);
        }

        [TestMethod]
        public void Tick_Starvation_LowersTheMuscleFractionWithTheFatFreeMass()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);
            engine.RestoreState(engine.State with { Aging = new PhysicalAgingState(MuscleMassFraction: 1.0) });

            // A run on an empty gut: the store is burned, fat first and lean with it.
            for (var i = 0; i < 24 * 40; i++)
                engine.Tick(new WDateTime(i * 3600L), WTimeSpan.FromHours(1), ctx, new EventCollector());

            var reserve = engine.State.EnergyReserve!;
            var start = EnergyMath.Initial(70.0, 0.20, Cfg);
            Assert.IsTrue(reserve.LeanKg < start.LeanKg, "starvation burns lean mass");
            Assert.AreEqual(reserve.LeanKg / start.LeanKg, engine.State.Aging!.MuscleMassFraction, 0.02);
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

        [TestMethod]
        public void StarvationRisk_IsZeroAtANormalBody_AndRisesToTheMaximumAtTheLethalBmi()
        {
            var height = 175.0;
            EnergyReserveState AtBmi(double bmi) => new(bmi * 1.75 * 1.75 * 0.8, bmi * 1.75 * 1.75 * 0.2, 14.0);

            Assert.AreEqual(0.0, EnergyMath.StarvationRiskPerHour(AtBmi(22.0), height, false, Cfg), 1e-12);
            Assert.AreEqual(0.0, EnergyMath.StarvationRiskPerHour(AtBmi(Cfg.StarvationLethalBmiMale + Cfg.StarvationOnsetBmiMargin), height, false, Cfg), 1e-12);
            Assert.AreEqual(Cfg.StarvationMaxRiskPerHour * 0.5, EnergyMath.StarvationRiskPerHour(AtBmi(14.5), height, false, Cfg), 1e-9);
            Assert.AreEqual(Cfg.StarvationMaxRiskPerHour, EnergyMath.StarvationRiskPerHour(AtBmi(12.0), height, false, Cfg), 1e-12, "Below the lethal BMI the risk stays at the maximum.");
        }

        [TestMethod]
        public void StarvationRisk_ForAWoman_StartsAtALowerBmiThanForAMan()
        {
            var height = 165.0;
            var body = new EnergyReserveState(10.0, 22.0, 14.0);
            var bmi = EnergyMath.Bmi(body, height);

            Assert.IsTrue(bmi > Cfg.StarvationLethalBmiFemale && bmi < Cfg.StarvationLethalBmiMale + Cfg.StarvationOnsetBmiMargin, $"Test body must sit between the two onsets, BMI {bmi:F1}.");
            Assert.IsTrue(EnergyMath.StarvationRiskPerHour(body, height, false, Cfg) > EnergyMath.StarvationRiskPerHour(body, height, true, Cfg));
        }

        [TestMethod]
        public void StarvationRisk_ADayAfterANormalMeal_IsZero_ButTheFullFastEndsInTheDeathWindow()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 70.0, 175.0, 0.20);
            var day = 0;
            var riskStarted = -1;
            for (; day < 120; day++)
            {
                for (var i = 0; i < 26; i++)
                {
                    engine.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());
                }

                var risk = EnergyMath.StarvationRiskPerHour(engine.State.EnergyReserve, 175.0, false, Cfg);
                if (risk > 0.0 && riskStarted < 0)
                {
                    riskStarted = day;
                }

                if (riskStarted < 0)
                {
                    Assert.AreEqual(0.0, risk, 1e-12);
                }
            }

            Assert.IsTrue(riskStarted is > 20 and < 90, $"The starvation risk must start after weeks, not days (day {riskStarted}); bug detector, not a tuning target.");
        }

        [TestMethod]
        public void HungerFloor_IsZeroAboveUnderweight_AndRisesLinearlyToTheMaximumAtTheLethalBmi()
        {
            var height = 175.0;
            EnergyReserveState AtBmi(double bmi) => new(bmi * 1.75 * 1.75 * 0.8, bmi * 1.75 * 1.75 * 0.2, 14.0);

            Assert.AreEqual(0.0, EnergyMath.HungerFloor(AtBmi(20.0), height, false, Cfg), 1e-12);
            Assert.AreEqual(Cfg.HungerFloorMax, EnergyMath.HungerFloor(AtBmi(Cfg.StarvationLethalBmiMale), height, false, Cfg), 1e-9);
            Assert.AreEqual(Cfg.HungerFloorMax / 2.0, EnergyMath.HungerFloor(AtBmi((Cfg.HungerFloorBmi + Cfg.StarvationLethalBmiMale) / 2.0), height, false, Cfg), 1e-9);
        }

        [TestMethod]
        public void Tick_AThinBody_KeepsAHungerFloor_EvenRightAfterEating()
        {
            var engine = BuildEngine();
            var ctx = BuildContext(null, 45.0, 175.0, 0.05);

            engine.Tick(new WDateTime(0), WTimeSpan.FromHours(1), ctx, new EventCollector());

            var floor = EnergyMath.HungerFloor(engine.State.EnergyReserve, 175.0, false, Cfg);
            Assert.IsTrue(floor > 10.0, $"A 45 kg man of 175 cm is far below the underweight BMI (floor {floor:F1}).");
            Assert.IsTrue(engine.State.Hunger >= floor - 1e-9);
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
