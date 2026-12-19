// InfantCareTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines;
    using GameEngineTools.Characters.Engines.Attraction;
    using GameEngineTools.Characters.Engines.Behavior;
    using GameEngineTools.Characters.Engines.Interactions;
    using GameEngineTools.Characters.Engines.Memory;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Engines.Psychology;
    using GameEngineTools.Characters.Engines.Relationships;
    using GameEngineTools.Characters.Hosting;
    using GameEngineTools.Characters.Traits;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Location;
    using GameEngineTools.World.Movement;
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Simulation;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Logging.Abstractions;
    using Microsoft.Extensions.Options;
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>Infant care, variant B: milk from the mother for the nursing months, a baseline infant mortality and an orphan penalty.</summary>
    [TestClass]
    public class InfantCareTests : TestBase
    {
        private static readonly PhysiologyConfig Cfg = new PhysiologyConfig();

        private static readonly WDateTime Now = new WDateTime(0) + WTimeSpan.FromDays(10000);

        private static readonly WDateOnly Born = Now.Date;

        [TestMethod]
        public void Tick_NursingInfant_AsksForMilk_HasNoReserve_AndIsNotHungry()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var outbox = new Collector();

            engine.Tick(Now, WTimeSpan.FromHours(2), BuildContext(SexBiology.Female, new ZeroRandom()), outbox);

            var request = outbox.Events.OfType<MilkRequested>().Single();
            Assert.AreEqual(Cfg.MilkKcalPerDay * 2.0 / 24.0, request.Kcal, 1e-9);
            Assert.IsNull(engine.State.EnergyReserve, "A protected infant is not run through the adult energy reserve.");
            Assert.AreEqual(0.0, engine.State.Hunger, 1e-12);
        }

        [TestMethod]
        public void Tick_ProtectedChildPastNursing_AsksForNoMilk_AndStillHasNoReserve()
        {
            var engine = BuildEngine(SexBiology.Female, Born.AddDays(-400), Born);
            var outbox = new Collector();

            engine.Tick(Now, WTimeSpan.FromHours(2), BuildContext(SexBiology.Female, new ZeroRandom()), outbox);

            Assert.AreEqual(0, outbox.Events.OfType<MilkRequested>().Count());
            Assert.IsNull(engine.State.EnergyReserve);
        }

        [TestMethod]
        public void Tick_AnOrphanedInfant_AsksForNoMilk_AndCanDieOfStarvation()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var ctx = BuildContext(SexBiology.Female, new AlwaysRandom());
            var outbox = new Collector();

            engine.Handle(new InfantOrphaned(Now, ctx.Id), ctx, outbox);
            engine.Tick(Now, WTimeSpan.FromHours(1), ctx, outbox);

            Assert.AreEqual(0, outbox.Events.OfType<MilkRequested>().Count());
            Assert.AreEqual(StatusType.Dead, engine.State.Status);
            Assert.AreEqual(DeathCause.Starvation, outbox.Events.OfType<CharacterDied>().Single().Cause);
        }

        [TestMethod]
        public void Tick_AnInfantWithAMother_DiesOfDiseaseNotStarvation()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var outbox = new Collector();

            engine.Tick(Now, WTimeSpan.FromHours(1), BuildContext(SexBiology.Female, new AlwaysRandom()), outbox);

            Assert.AreEqual(DeathCause.SystemicFailure, outbox.Events.OfType<CharacterDied>().Single().Cause);
        }

        [TestMethod]
        public void Handle_MilkFed_CountsAsEatenAndAbsorbed()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom());

            engine.Handle(new MilkFed(Now, ctx.Id, new HumanId(Guid.NewGuid()), 40.0), ctx, new Collector());

            Assert.AreEqual(40.0, engine.State.EatenKcalTotal, 1e-9);
            Assert.AreEqual(40.0, engine.State.AbsorbedKcalTotal, 1e-9);
        }

        [TestMethod]
        public void Handle_MilkFed_PutsItsWaterInTheStomach()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom());

            engine.Handle(new MilkFed(Now, ctx.Id, new HumanId(Guid.NewGuid()), 40.0), ctx, new Collector());

            Assert.AreEqual(40.0 * Cfg.MilkMlPerKcal / 1000.0, engine.State.GutWaterL, 1e-9);
        }

        [TestMethod]
        public void Tick_ANursedInfantWithNoOtherWater_IsNotThirsty_ButAnOrphanDehydrates()
        {
            var nursed = BuildEngine(SexBiology.Female, Born, Born);
            var orphan = BuildEngine(SexBiology.Female, Born, Born);
            var nursedCtx = BuildContext(SexBiology.Female, new ZeroRandom());
            var orphanCtx = BuildContext(SexBiology.Female, new ZeroRandom());
            var maxNursedThirst = 0.0;

            for (var hour = 1; hour <= 72; hour++)
            {
                var at = Now + WTimeSpan.FromHours(hour);
                nursed.Tick(at, WTimeSpan.FromHours(1), nursedCtx, new Collector());
                nursed.Handle(new MilkFed(at, nursedCtx.Id, new HumanId(Guid.NewGuid()), Cfg.MilkKcalPerDay / 24.0), nursedCtx, new Collector());
                orphan.Tick(at, WTimeSpan.FromHours(1), orphanCtx, new Collector());
                maxNursedThirst = Math.Max(maxNursedThirst, nursed.State.Thirst);
            }

            Assert.IsTrue(maxNursedThirst < 40.0, $"Milk must keep an infant out of thirst without any other water (peak {maxNursedThirst:F1}).");
            Assert.IsTrue(orphan.State.Thirst > 90.0, $"A child without milk and without water must dehydrate (thirst {orphan.State.Thirst:F1}).");
        }

        [TestMethod]
        public void ToddlerCurves_HitTheirAnchors()
        {
            var weaned = 29.0 * InfantMath.DaysPerMonth;
            Assert.AreEqual(Cfg.MilkKcalPerDay, InfantMath.ToddlerEnergyKcalPerDay(Cfg.NursingDays, Cfg), 1e-9);
            Assert.AreEqual(992.0, Cfg.ToddlerEnergyKcalPerDay, 1e-9, "Butte 2000: 4.15 MJ per day at 24 months.");
            Assert.AreEqual(Cfg.ToddlerEnergyKcalPerDay, InfantMath.ToddlerEnergyKcalPerDay(Cfg.ToddlerEnergyDays, Cfg), 1e-9);
            Assert.AreEqual(Cfg.ToddlerEnergyKcalPerDay, InfantMath.ToddlerEnergyKcalPerDay(1000.0, Cfg), 1e-9);
            Assert.AreEqual(Cfg.ToddlerMilkKcalAtAnchor, InfantMath.ToddlerMilkKcalPerDay(Cfg.ToddlerMilkAnchorDays, weaned, Cfg), 1e-9);
            Assert.AreEqual(Cfg.ToddlerMilkKcalAtAnchor, InfantMath.ToddlerMilkKcalPerDay(weaned, weaned, Cfg), 1e-9, "Flat at the anchor until the weaning age.");
            Assert.AreEqual(0.0, InfantMath.ToddlerMilkKcalPerDay(weaned + Cfg.WeaningTaperDays, weaned, Cfg), 1e-9);
            Assert.AreEqual(0.0, InfantMath.ToddlerMilkKcalPerDay(weaned + Cfg.WeaningTaperDays + 100.0, weaned, Cfg), 1e-9);
            Assert.AreEqual(Cfg.ToddlerMilkKcalAtAnchor / 2.0, InfantMath.ToddlerMilkKcalPerDay(weaned + Cfg.WeaningTaperDays / 2.0, weaned, Cfg), 1e-9);
            Assert.IsTrue(InfantMath.ToddlerMilkKcalPerDay(300.0, weaned, Cfg) < Cfg.MilkKcalPerDay && InfantMath.ToddlerMilkKcalPerDay(300.0, weaned, Cfg) > Cfg.ToddlerMilkKcalAtAnchor);
        }

        [TestMethod]
        public void ToddlerMilk_NeverRises_NeverExceedsTheEnergy_AndToddlerCareIsNeverNegative()
        {
            foreach (var months in new[] { 12.0, 20.0, 29.0, 40.0, 48.0 })
            {
                var weaning = months * InfantMath.DaysPerMonth;
                var previous = double.MaxValue;
                for (var day = 0.0; day <= 1700.0; day += 5.0)
                {
                    var milk = InfantMath.ToddlerMilkKcalPerDay(day, weaning, Cfg);
                    Assert.IsTrue(milk <= previous + 1e-9, $"Milk must not rise with age (day {day}, weaning {months} months).");
                    Assert.IsTrue(milk >= 0.0);
                    previous = milk;
                    if (day < Cfg.ToddlerEnergyDays)
                    {
                        Assert.IsTrue(milk <= InfantMath.ToddlerEnergyKcalPerDay(day, Cfg) + 1e-9, $"Milk exceeds the total energy at day {day}.");
                    }

                    if (day >= Cfg.NursingDays)
                    {
                        var state = new PhysiologyState(70, 2, 25, 20, 5, 10, 0, null, WeaningAgeDays: weaning);
                        var care = InfantMath.ToddlerCare(day, day / 322.0, 24.0, state, SexBiology.Female, 12.0, Cfg);
                        Assert.IsTrue(care.FoodKcal >= 0.0 && care.MilkKcal >= 0.0 && care.MilkKcal <= care.MilkKcal + care.FoodKcal, $"Negative care at day {day}.");
                    }
                }
            }
        }

        [TestMethod]
        public void WeaningAge_IsDrawnPerChild_InsideTheClamp_AndSurvivesARestore()
        {
            var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
            var rng = new SeededRandom(7);
            var ages = new List<double>();
            for (var i = 0; i < 50; i++)
            {
                var engine = new DefaultPhysiologyEngine(Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false)), Options.Create(new MenstrualCycleConfig()), factory, rng, SexBiology.Female, Born, Born);
                ages.Add(engine.State.WeaningAgeDays);
                var restored = new DefaultPhysiologyEngine(Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false)), Options.Create(new MenstrualCycleConfig()), factory, rng, SexBiology.Female, Born, Born);
                restored.RestoreState(engine.State);
                Assert.AreEqual(engine.State.WeaningAgeDays, restored.State.WeaningAgeDays, 0.0, "The weaning age must survive a restore.");
            }

            Assert.IsTrue(ages.Distinct().Count() > 40, "Children must draw their own weaning age.");
            Assert.IsTrue(ages.All(a => a >= 12.0 * InfantMath.DaysPerMonth - 1e-9 && a <= 48.0 * InfantMath.DaysPerMonth + 1e-9));
        }

        [TestMethod]
        public void WeaningAge_PopulationMatchesSellen2001_AndTheMilkOfTheFormerSecondAnchor()
        {
            var rng = new SeededRandom(2001);
            const int n = 2000;
            var weanings = new double[n];
            for (var i = 0; i < n; i++)
            {
                weanings[i] = InfantMath.DrawWeaningAgeDays(rng, Cfg);
            }

            var meanMonths = weanings.Average() / InfantMath.DaysPerMonth;
            var sdMonths = Math.Sqrt(weanings.Select(w => Math.Pow(w / InfantMath.DaysPerMonth - meanMonths, 2)).Sum() / n);
            var milk30 = weanings.Average(w => InfantMath.ToddlerMilkKcalPerDay(30.0 * InfantMath.DaysPerMonth, w, Cfg));
            var milk18 = weanings.Average(w => InfantMath.ToddlerMilkKcalPerDay(18.0 * InfantMath.DaysPerMonth, w, Cfg));
            Console.WriteLine($"Weaning mean {meanMonths:F2} months, SD {sdMonths:F2}; mean milk at 30 months {milk30:F1} kcal, at 18 months {milk18:F1} kcal.");

            Assert.AreEqual(29.0, meanMonths, 1.0, "Sellen 2001: 29.0 months.");
            Assert.AreEqual(10.0, sdMonths, 1.0, "Sellen 2001: SD 10.0 months (the clamp trims it a little).");
            Assert.AreEqual(196.0, milk30, 0.3 * 196.0, "Onyango 2002: 312 g/day at 24 to 36 months, about 196 kcal.");
            Assert.IsTrue(milk18 >= 0.85 * Cfg.ToddlerMilkKcalAtAnchor, $"At 18 months most children are still nursing (mean {milk18:F1} kcal); about 12 percent are weaned by then under N(29, 10).");
        }

        [TestMethod]
        public void ToddlerWater_ATwelveKilogramChildIsGivenTheFusch1993Band()
        {
            // Fusch 1993 (doi:10.1007/BF02072485): water turnover 64 +/- 21 ml/kg/day at 1-3 years, intake about 87 percent of it (metabolic water the rest).
            var engine = BuildEngine(SexBiology.Female, Born.AddDays(-800), Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom(), mass: 12.0, fat: 0.15);
            var days = 4;
            var hours = (int)Math.Round(days * (double)WWorld.Spec.HoursPerDay);
            var givenL = 0.0;
            for (var hour = 1; hour <= hours; hour++)
            {
                var at = Now + WTimeSpan.FromHours(hour);
                var outbox = new Collector();
                engine.Tick(at, WTimeSpan.FromHours(1), ctx, outbox);
                var request = outbox.Events.OfType<ToddlerCareRequested>().Single();
                engine.Handle(new CareFed(at, ctx.Id, new HumanId(Guid.NewGuid()), request.MilkKcal + request.FoodKcal, request.WaterL), ctx, new Collector());
                givenL += request.WaterL;
            }

            var mlPerKgDay = givenL * 1000.0 / 12.0 / days;
            Console.WriteLine($"Toddler water: {mlPerKgDay:F1} ml/kg per world day ({mlPerKgDay * 12.0 / 1000.0:F2} l/day for 12 kg), awake all day.");
            Assert.IsTrue(mlPerKgDay >= 64.0 * 0.87 - 21.0 * 0.87 && mlPerKgDay <= 64.0 + 21.0, $"Water {mlPerKgDay:F1} ml/kg/day is outside the Fusch 1993 band.");
        }

        [TestMethod]
        public void Tick_AWeanedToddler_AsksForItsEnergyInMilkAndFood_AndHasNoReserve()
        {
            var engine = BuildEngine(SexBiology.Female, Born.AddDays(-400), Born);
            var outbox = new Collector();

            engine.Tick(Now, WTimeSpan.FromHours(2), BuildContext(SexBiology.Female, new ZeroRandom()), outbox);

            var request = outbox.Events.OfType<ToddlerCareRequested>().Single();
            Assert.AreEqual(InfantMath.ToddlerEnergyKcalPerDay(400.0, Cfg) * 2.0 / 24.0, request.MilkKcal + request.FoodKcal, 1e-9);
            Assert.IsTrue(request.FoodKcal > 0.0 && request.MilkKcal > 0.0, "At 400 days it still takes some milk and already needs food.");
            Assert.IsNull(engine.State.EnergyReserve);
        }

        [TestMethod]
        public void ChildEnergy_FollowsTheTorunEquations()
        {
            Assert.AreEqual(1.298 + 0.265 * 12.0 - 0.0011 * 144.0, ChildEnergyMath.TeeMegajoules(SexBiology.Male, 12.0), 1e-9);
            var girlKcal = ChildEnergyMath.RequirementKcalPerDay(SexBiology.Female, 20.0, 6.0, 0.0);
            Assert.AreEqual((1.102 + 0.273 * 20.0 - 0.0019 * 400.0) * 1000.0 / 4.184, girlKcal, 1e-6);
            Assert.AreEqual(girlKcal * 0.93, ChildEnergyMath.RequirementKcalPerDay(SexBiology.Female, 20.0, 1.5, 0.0), 1e-6, "Seven percent lower below 2 years.");
            Assert.AreEqual(girlKcal + 100.0 * 8.6 / 4.184, ChildEnergyMath.RequirementKcalPerDay(SexBiology.Female, 20.0, 6.0, 100.0), 1e-6, "8.6 kJ per gram gained.");
            var gain = GameEngineTools.Characters.Generation.GrowthReference.WeightGainGramsPerDay(SexBiology.Male, 5.0);
            Assert.IsTrue(gain > 3.0 && gain < 12.0, $"A median 5-year-old boy gains a few grams a day, got {gain:F1}.");
        }

        [TestMethod]
        public void Tick_ADependentChild_IsCaredForUntilTheDependencyAge_ThenRunThroughTheAdultReserve()
        {
            var daysInYear = WWorld.Spec.Calendar.DaysInYear(Now.Date.Year);
            var tenYears = BuildEngine(SexBiology.Female, Born.AddDays(-10 * daysInYear), Born);
            var thirteenYears = BuildEngine(SexBiology.Female, Born.AddDays(-13 * daysInYear), Born);
            var outbox = new Collector();

            tenYears.Tick(Now, WTimeSpan.FromHours(2), BuildContext(SexBiology.Female, new ZeroRandom(), mass: 32.0, fat: 0.2), outbox);
            thirteenYears.Tick(Now, WTimeSpan.FromHours(2), BuildContext(SexBiology.Female, new ZeroRandom(), mass: 45.0, fat: 0.2), new Collector());

            var request = outbox.Events.OfType<ToddlerCareRequested>().Single();
            Assert.AreEqual(0.0, request.MilkKcal, 1e-12);
            var gain = GameEngineTools.Characters.Generation.GrowthReference.WeightGainGramsPerDay(SexBiology.Female, 10.0);
            Assert.AreEqual(ChildEnergyMath.RequirementKcalPerDay(SexBiology.Female, 32.0, 10.0, gain) * 2.0 / 24.0, request.FoodKcal, 1.0);
            Assert.IsNull(tenYears.State.EnergyReserve, "A child under the dependency age has no reserve of its own.");
            Assert.IsNotNull(thirteenYears.State.EnergyReserve, "Past the dependency age the adult reserve takes over.");
        }

        [TestMethod]
        public void Handle_CareFed_CountsAsEatenAndPutsItsWaterInTheStomach()
        {
            var engine = BuildEngine(SexBiology.Female, Born.AddDays(-400), Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom());

            engine.Handle(new CareFed(Now, ctx.Id, new HumanId(Guid.NewGuid()), 60.0, 0.12), ctx, new Collector());

            Assert.AreEqual(60.0, engine.State.EatenKcalTotal, 1e-9);
            Assert.AreEqual(60.0, engine.State.AbsorbedKcalTotal, 1e-9);
            Assert.AreEqual(0.12, engine.State.GutWaterL, 1e-9);
        }

        [TestMethod]
        public void Tick_AToddlerThatIsGivenTheWaterItAsksFor_StaysOutOfThirst_ButOneWithoutCaregiverDehydrates()
        {
            var cared = BuildEngine(SexBiology.Female, Born.AddDays(-400), Born);
            var alone = BuildEngine(SexBiology.Female, Born.AddDays(-400), Born);
            var caredCtx = BuildContext(SexBiology.Female, new ZeroRandom());
            var aloneCtx = BuildContext(SexBiology.Female, new ZeroRandom());
            var maxCaredThirst = 0.0;

            for (var hour = 1; hour <= 72; hour++)
            {
                var at = Now + WTimeSpan.FromHours(hour);
                var outbox = new Collector();
                cared.Tick(at, WTimeSpan.FromHours(1), caredCtx, outbox);
                var request = outbox.Events.OfType<ToddlerCareRequested>().Single();
                cared.Handle(new CareFed(at, caredCtx.Id, new HumanId(Guid.NewGuid()), request.MilkKcal + request.FoodKcal, request.WaterL), caredCtx, new Collector());
                alone.Tick(at, WTimeSpan.FromHours(1), aloneCtx, new Collector());
                maxCaredThirst = Math.Max(maxCaredThirst, cared.State.Thirst);
            }

            Assert.IsTrue(maxCaredThirst < 40.0, $"A toddler given the water it asks for must not get thirsty (peak {maxCaredThirst:F1}).");
            Assert.IsTrue(alone.State.Thirst > 90.0, $"A toddler with no caregiver and no water must dehydrate (thirst {alone.State.Thirst:F1}).");
        }

        [TestMethod]
        public void Handle_LactationCost_TakesTheEnergyFromTheReserve_AndLapsesAfterADay()
        {
            var mother = BuildEngine(SexBiology.Female, Born.AddDays(-9000), Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom(), mass: 60.0, fat: 0.25);
            mother.RestoreState(mother.State with { Postpartum = new PostpartumState(10, PostpartumPhase.FirstWeek) });
            mother.Handle(new LactationCost(Now, ctx.Id, new HumanId(Guid.NewGuid()), 2000.0), ctx, new Collector());

            var weightAfterMilk = EnergyMath.WeightKg(mother.State.EnergyReserve!);
            Assert.IsTrue(weightAfterMilk < 60.0 - 0.2, $"2000 kcal of milk must come off the body (got {weightAfterMilk:F2} kg).");
            Assert.AreEqual(2000.0, mother.State.SpentKcalTotal, 1e-9);
            Assert.IsTrue(mother.State.Postpartum!.IsBreastfeeding);

            mother.Tick(Now + WTimeSpan.FromDays(2), WTimeSpan.FromHours(1), ctx, new Collector());

            Assert.IsFalse(mother.State.Postpartum!.IsBreastfeeding, "The flag must lapse when no milk was given for a day.");
        }

        [TestMethod]
        public void OnTick_RoutesTheMilkOfAnInfantToItsMother_AndKeepsThemTogether()
        {
            var (orchestrator, locations) = BuildScene();
            var mother = new NursingHuman(SexBiology.Female);
            var child = new NursingHuman(SexBiology.Male);
            child.AddMother(mother);
            child.SetLastOutbox(new MilkRequested(Now, child.Id, 20.0));
            locations.MoveCharacter(mother.Id, "kitchen");
            locations.MoveCharacter(child.Id, "yard");

            orchestrator.OnTick(Now, new IHuman[] { mother, child });

            Assert.AreEqual(20.0, child.ReceivedEvents.OfType<MilkFed>().Single().Kcal, 1e-9);
            Assert.AreEqual(20.0, mother.ReceivedEvents.OfType<LactationCost>().Single().Kcal, 1e-9);
            Assert.AreEqual("kitchen", locations.GetLocation(child.Id));

            orchestrator.OnTick(Now, new IHuman[] { mother, child });
            Assert.AreEqual(1, child.ReceivedEvents.OfType<MilkFed>().Count(), "The same request must not be routed twice.");
        }

        [TestMethod]
        public void OnTick_AnInfantWithADeadMotherOrNone_IsToldItIsAnOrphan()
        {
            var (orchestrator, locations) = BuildScene();
            var mother = new NursingHuman(SexBiology.Female);
            var withDeadMother = new NursingHuman(SexBiology.Male);
            withDeadMother.AddMother(mother);
            withDeadMother.SetLastOutbox(new MilkRequested(Now, withDeadMother.Id, 20.0));
            var noMother = new NursingHuman(SexBiology.Male);
            noMother.SetLastOutbox(new MilkRequested(Now, noMother.Id, 20.0));
            mother.SetLastOutbox(new CharacterDied(Now, mother.Id, DeathCause.OldAge));
            foreach (var human in new[] { mother, withDeadMother, noMother })
            {
                locations.MoveCharacter(human.Id, "kitchen");
            }

            orchestrator.OnTick(Now, new IHuman[] { mother, withDeadMother, noMother });

            Assert.AreEqual(1, withDeadMother.ReceivedEvents.OfType<InfantOrphaned>().Count());
            Assert.AreEqual(1, noMother.ReceivedEvents.OfType<InfantOrphaned>().Count());
            Assert.AreEqual(0, withDeadMother.ReceivedEvents.OfType<MilkFed>().Count());
        }

        [TestMethod]
        public void PregnancyKcal_FollowsTheTrimesters_AndCostsAboutTheMeasuredTotalOverTheTerm()
        {
            var conceived = Now.Date;
            var pregnancy = new PregnancyState(new HumanId(Guid.NewGuid()), conceived, conceived.AddDays(280));

            Assert.AreEqual(0.0, InfantMath.PregnancyKcal(pregnancy, conceived.AddDays(30), 24.0, Cfg), 1e-9);
            var deposit = GestationalBody.FatGainKg * Cfg.FatEnergyKcalPerKg / (280 * 2.0 / 3.0);
            Assert.AreEqual(350.0 - deposit, InfantMath.PregnancyKcal(pregnancy, conceived.AddDays(120), 24.0, Cfg), 1e-9);
            Assert.AreEqual(500.0 - deposit, InfantMath.PregnancyKcal(pregnancy, conceived.AddDays(220), 24.0, Cfg), 1e-9);
            Assert.AreEqual(0.0, InfantMath.PregnancyKcal(null, conceived.AddDays(220), 24.0, Cfg), 1e-9);

            var totalMj = 0.0;
            for (var day = 0; day < 280; day++)
            {
                totalMj += InfantMath.PregnancyKcal(pregnancy, conceived.AddDays(day), 24.0, Cfg) * 4.184 / 1000.0;
            }

            var depositMj = GestationalBody.FatGainKg * Cfg.FatEnergyKcalPerKg * 4.184 / 1000.0;
            var requirementMj = 93.0 * (350.0 + 500.0) * 4.184 / 1000.0;
            Assert.AreEqual(requirementMj - depositMj, totalMj, 0.03 * requirementMj, "The reserve pays the requirement less the fat deposit.");
            Assert.IsTrue(requirementMj is > 300.0 and < 420.0, $"The requirement must be about 321 to 418 MJ (Butte 2005, Goldberg 1993), got {requirementMj:F0}.");
        }

        [TestMethod]
        public void Tick_PregnancyAndNursingCosts_AddUp_OnTheMothersReserve()
        {
            var weights = new Dictionary<string, double>();
            foreach (var (name, pregnant, nursing) in new[] { ("none", false, false), ("pregnant", true, false), ("nursing", false, true), ("both", true, true) })
            {
                var mother = BuildEngine(SexBiology.Female, Born.AddDays(-9000), Born);
                var ctx = BuildContext(SexBiology.Female, new ZeroRandom(), mass: 60.0, fat: 0.25);
                var pregnancy = new PregnancyState(new HumanId(Guid.NewGuid()), Born.AddDays(-220), Born.AddDays(60));
                mother.RestoreState(mother.State with
                {
                    Pregnancy = pregnant ? pregnancy : null,
                    Postpartum = nursing ? new PostpartumState(60, PostpartumPhase.FullRecovery) : null
                });

                for (var hour = 0; hour < 24 * 10; hour++)
                {
                    var at = Now + WTimeSpan.FromHours(hour);
                    if (nursing)
                    {
                        mother.Handle(new LactationCost(at, ctx.Id, new HumanId(Guid.NewGuid()), InfantMath.MilkKcal(1.0, Cfg)), ctx, new Collector());
                    }

                    mother.Tick(at, WTimeSpan.FromHours(1), ctx, new Collector());
                }

                weights[name] = EnergyMath.WeightKg(mother.State.EnergyReserve!);
            }

            Assert.IsTrue(weights["pregnant"] < weights["none"] && weights["nursing"] < weights["none"], "Each cost must take energy off the mother.");
            var pregnantLoss = weights["none"] - weights["pregnant"];
            var nursingLoss = weights["none"] - weights["nursing"];
            Assert.AreEqual(pregnantLoss + nursingLoss, weights["none"] - weights["both"], 0.15 * (pregnantLoss + nursingLoss), "The two costs must add up.");
        }

        [TestMethod]
        public void Tick_FedPregnantWoman_DepositsFatInHerReserve_ButAnUnfedOneDoesNot()
        {
            var fat = new Dictionary<string, double>();
            var lean = new Dictionary<string, double>();
            var owed = new Dictionary<string, double>();
            foreach (var (name, pregnant, fed) in new[] { ("none", false, false), ("fed", true, true), ("unfed", true, false) })
            {
                var mother = BuildEngine(SexBiology.Female, Born.AddDays(-9000), Born);
                var ctx = BuildContext(SexBiology.Female, new ZeroRandom(), mass: 60.0, fat: 0.25);
                mother.RestoreState(mother.State with
                {
                    Pregnancy = pregnant ? new PregnancyState(new HumanId(Guid.NewGuid()), Born.AddDays(-220), Born.AddDays(60)) : null
                });

                for (var hour = 0; hour < 24 * 10; hour++)
                {
                    if (name != "unfed" && mother.State.EnergyReserve is { } reserve)
                    {
                        var baseline = EnergyMath.ExpenditureKcal(reserve, null, 1.0, 160.0, 24.6, true, Cfg);
                        var extra = fed ? Cfg.PregnancyThirdTrimesterKcalPerDay / 24.0 : 0.0;
                        mother.RestoreState(mother.State with { GutKcal = mother.State.GutKcal + baseline + extra });
                    }

                    mother.Tick(Now + WTimeSpan.FromHours(hour), WTimeSpan.FromHours(1), ctx, new Collector());
                }

                fat[name] = mother.State.EnergyReserve!.FatKg;
                lean[name] = mother.State.EnergyReserve!.LeanKg;
                owed[name] = mother.State.Pregnancy?.FatDepositOwedKcal ?? 0.0;
            }

            var expectedKg = 10.0 * GestationalBody.FatGainKg / (280 * 2.0 / 3.0);
            Assert.AreEqual(expectedKg, fat["fed"] - fat["none"], 0.3 * expectedKg, "A woman who eats her requirement lays down the fat of the term, a tenth of 4.6 kg per 28 days.");
            Assert.AreEqual(lean["none"], lean["fed"], 0.1, "The deposit is fat alone, no fat-free mass rides with it.");
            Assert.IsTrue(owed["unfed"] <= InfantMath.FatDepositKcal(new PregnancyState(new HumanId(Guid.NewGuid()), Born.AddDays(-220), Born.AddDays(60)), Now.Date, 24.0, Cfg) * InfantMath.FatDepositCatchUpDays + 1e-6, "What a hungry woman owes is capped.");
            Assert.IsTrue(fat["fed"] > fat["none"], "A woman who eats her requirement keeps the fat she deposits.");
            Assert.IsTrue(fat["unfed"] < fat["none"], "Without food nothing is deposited and the pregnancy costs her reserve.");
        }

        [TestMethod]
        public void GestationalBody_FollowsTheTermAndTheLactation()
        {
            var conceived = Now.Date;
            PregnancyState At(int day) => new(new HumanId(Guid.NewGuid()), conceived, conceived.AddDays(280), DaysPregnant: day);

            Assert.AreEqual(0.0, GestationalBody.PregnancyMassKg(null), 1e-12);
            Assert.AreEqual((GestationalBody.TermGainKg - GestationalBody.FatGainKg) * GestationalBody.FirstThirdGainShare, GestationalBody.PregnancyMassKg(At(280 / 3)), 0.05);
            Assert.AreEqual(GestationalBody.TermGainKg - GestationalBody.FatGainKg, GestationalBody.PregnancyMassKg(At(280)), 1e-9);
            Assert.IsTrue(GestationalBody.PregnancyMassKg(At(200)) > GestationalBody.PregnancyMassKg(At(100)));

            Assert.AreEqual(GestationalBody.PregnancyBreastGrowthMl, GestationalBody.BreastVolumeChangeMl(At(280), null), 1e-9);
            var nursing = new PostpartumState(60, PostpartumPhase.FullRecovery, IsBreastfeeding: true);
            Assert.AreEqual(GestationalBody.LactationBreastGrowthMl, GestationalBody.BreastVolumeChangeMl(null, nursing), 1e-9);
            Assert.AreEqual(0.0, GestationalBody.BreastVolumeChangeMl(null, nursing with { IsBreastfeeding = false }), 1e-12);
        }

        [TestMethod]
        public void Compute_ForAChildWithNoReserve_WeighsTheGivenWhoBmiTimesTheHeightSquared()
        {
            var engine = BuildEngine(SexBiology.Female, Born, Born);
            var appearance = TestAppearanceFactory.Build(
                heightCm: 60, frame: BodyFrame.Medium, skinTone: SkinTone.Light, eyeColor: EyeColor.Brown,
                hairColor: HairColorNatural.Brown, hairType: HairType.Straight, faceShape: FaceShape.Oval,
                shoulderBreadthCm: 20, hipBreadthCm: 18, noseProjection: 0.5, lipFullness: 0.5);

            var view = GameEngineTools.Characters.Traits.AppearanceProjector.Compute(appearance, engine.State, SexBiology.Female, null, growthBmi: 16.5);

            Assert.AreEqual(16.5 * 0.6 * 0.6, view.WeightKg, 0.06);
        }

        [TestMethod]
        public void Tick_Pregnancy_RecordsTheDaysPregnant_AndTheViewShowsTheMass()
        {
            var mother = BuildEngine(SexBiology.Female, Born.AddDays(-9000), Born);
            var ctx = BuildContext(SexBiology.Female, new ZeroRandom(), mass: 60.0, fat: 0.25);
            mother.RestoreState(mother.State with { Pregnancy = new PregnancyState(new HumanId(Guid.NewGuid()), Born.AddDays(-200), Born.AddDays(80)) });

            mother.Tick(Now, WTimeSpan.FromHours(1), ctx, new Collector());

            Assert.AreEqual(200, mother.State.Pregnancy!.DaysPregnant);
            var appearance = TestAppearanceFactory.Build(
                heightCm: 168, frame: BodyFrame.Medium, skinTone: SkinTone.Light, eyeColor: EyeColor.Brown,
                hairColor: HairColorNatural.Brown, hairType: HairType.Straight, faceShape: FaceShape.Oval,
                shoulderBreadthCm: 40, hipBreadthCm: 38, noseProjection: 0.5, lipFullness: 0.5);
            var view = GameEngineTools.Characters.Traits.AppearanceProjector.Compute(appearance, mother.State, SexBiology.Female);
            Assert.IsTrue(view.PregnancyMassKg > 1.5, $"At day 200 of 280 the pregnancy must weigh some kg, got {view.PregnancyMassKg}.");
            Assert.IsTrue(view.BreastVolumeChangeMl > 80.0);

            var without = GameEngineTools.Characters.Traits.AppearanceProjector.Compute(appearance, mother.State with { Pregnancy = null }, SexBiology.Female);
            Assert.AreEqual(without.WeightKg + view.PregnancyMassKg, view.WeightKg, 0.15, "The visible weight must carry the pregnancy.");
            Assert.IsTrue(view.Bmi > without.Bmi);
        }

        [TestMethod]
        public void VisibleStateLabel_NamesOnlyTheVisibleStages()
        {
            var conceived = Now.Date;
            PregnancyState At(int day) => new(new HumanId(Guid.NewGuid()), conceived, conceived.AddDays(280), DaysPregnant: day);

            Assert.IsNull(GestationalBody.VisibleStateLabel(null));
            Assert.IsNull(GestationalBody.VisibleStateLabel(At(50)));
            Assert.AreEqual("visibly pregnant", GestationalBody.VisibleStateLabel(At(150)));
            Assert.AreEqual("heavily pregnant, late term", GestationalBody.VisibleStateLabel(At(250)));
        }

        private static (DefaultSceneOrchestrator Orchestrator, DefaultLocationService Locations) BuildScene()
        {
            var locations = new DefaultLocationService();
            var map = new WorldMap(
                new Dictionary<string, LocationDescriptor>(),
                new Dictionary<string, IReadOnlyList<WorldConnection>>(),
                new Dictionary<string, IReadOnlyList<string>>());
            foreach (var id in new[] { "kitchen", "yard" })
            {
                var descriptor = new LocationDescriptor(
                    Id: id, DisplayName: id, BaseNoise: 0.05, NoisePerPerson: 0.01, Capacity: 8,
                    AllowsPrivacy: true, Type: LocationType.Rest, Terrain: TerrainType.Indoor);
                locations.RegisterLocation(descriptor);
                map.AddLocation(descriptor);
            }

            var orchestrator = new DefaultSceneOrchestrator(
                new NeutralAttractionCalculator(), locations, new AllFullPerceptionPolicy(), new CharacterPerceptionOptions(),
                new AllNearbyLodRuntime(), map, new ConstantSpeedProvider(80.0), new Random(42),
                NullLogger<DefaultSceneOrchestrator>.Instance, new EmptyWorldObjectProvider(), new SceneOrchestratorOptions());
            return (orchestrator, locations);
        }

        private static PhysiologyState RunCareDays(double unmetShare, int days, SexBiology sex = SexBiology.Female)
        {
            var engine = BuildEngine(sex, Born, Born);
            var ctx = BuildContext(sex, new ZeroRandom());
            var hoursPerDay = (double)WWorld.Spec.HoursPerDay;
            for (var day = 1; day <= days; day++)
            {
                var at = Now + WTimeSpan.FromDays(day);
                var outbox = new Collector();
                engine.Tick(at, WTimeSpan.FromDays(1), ctx, outbox);
                var kcal = outbox.Events.OfType<MilkRequested>().Sum(e => e.Kcal) + outbox.Events.OfType<ToddlerCareRequested>().Sum(e => e.MilkKcal + e.FoodKcal);
                if (kcal > 0.0)
                {
                    engine.Handle(new CareFed(at, ctx.Id, new HumanId(Guid.NewGuid()), kcal * (1.0 - unmetShare), 0.0), ctx, new Collector());
                }
            }

            return engine.State;
        }

        [TestMethod]
        public void GrowthDeficit_ConstantQuarterUnmetOverTwoYears_CostsOneZ_AndStopsAfterTheWindow()
        {
            var twoYears = (int)Math.Round(2.0 * WWorld.Spec.Calendar.DaysInYear(Now.Date.Year));
            var atTwo = RunCareDays(0.25, twoYears + 1);
            Assert.AreEqual(1.0, atTwo.GrowthDeficitZ, 0.05, "Pick: 25 percent unmet for 24 months is 1.0 z.");

            var later = RunCareDays(0.25, twoYears + 120);
            Assert.AreEqual(atTwo.GrowthDeficitZ, later.GrowthDeficitZ, 1e-9, "The deficit does not grow after 24 months.");
        }

        [TestMethod]
        public void GrowthDeficit_AFedChildHasNone_AndAnUnfedOneLosesTwoZPerYear()
        {
            var year = (int)Math.Round((double)WWorld.Spec.Calendar.DaysInYear(Now.Date.Year));
            Assert.AreEqual(0.0, RunCareDays(0.0, year).GrowthDeficitZ, 0.0, "A fed child is exactly unchanged.");
            Assert.AreEqual(Cfg.GrowthDeficitZPerUnmetYear, RunCareDays(1.0, year + 1).GrowthDeficitZ, 0.05, "Fully unmet for a year.");
        }

        [TestMethod]
        public void GrowthDeficit_SurvivesARestore_AndAChildDrawsItsOwnSpurtVelocity()
        {
            var state = RunCareDays(0.25, 100);
            var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
            var restored = new DefaultPhysiologyEngine(Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false)), Options.Create(new MenstrualCycleConfig()), factory, new ZeroRandom(), SexBiology.Female, Born, Born);
            restored.RestoreState(state);
            Assert.IsTrue(state.GrowthDeficitZ > 0.0);
            Assert.AreEqual(state.GrowthDeficitZ, restored.State.GrowthDeficitZ, 0.0);

            var rng = new SeededRandom(11);
            var velocities = new List<double>();
            for (var i = 0; i < 200; i++)
            {
                var engine = new DefaultPhysiologyEngine(Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false)), Options.Create(new MenstrualCycleConfig()), factory, rng, SexBiology.Male, Born, Born);
                velocities.Add(engine.State.SpurtVelocity);
            }

            Assert.IsTrue(velocities.Distinct().Count() > 150);
            Assert.IsTrue(velocities.All(v => Math.Abs(v) <= 2.0 * Cfg.SpurtVelocitySd + 1e-12), "Clamped to two SD.");
            Assert.AreEqual(0.0, velocities.Average(), 0.03);
        }

        private static DefaultPhysiologyEngine BuildEngine(SexBiology biology, WDateOnly birth, WDateOnly today)
        {
            var cfg = Options.Create(new PhysiologyConfig(EnableMenstrualCycle: false));
            var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
            return new DefaultPhysiologyEngine(
                cfg, Options.Create(new MenstrualCycleConfig()), factory, new ZeroRandom(),
                biology: biology, birthDate: birth, now: today);
        }

        private static IHumanContext BuildContext(SexBiology biology, IRandomSource random, double mass = 4.0, double fat = 0.15)
        {
            var physio = new PhysiologyState(70, 2, 25, 20, 5, 10, 0, null);
            var psych = new PsychologyState(0.1, 0.4, 0.5, 20, 10, DiscreteEmotion.Neutral);
            var snapshot = new EnginesSnapshot(
                physio, psych,
                new BehaviorState(40, 20, 15, 40, 50, 30, null),
                new InteractionSurface(null, false, double.NaN, double.NaN, SurfaceKind.Unknown),
                new RelationshipState(new Dictionary<HumanId, RelationshipEdge>()),
                new MemoryIndex(new List<EpisodicMemory>()));

            return new HumanContext
            {
                Id = new HumanId(Guid.NewGuid()),
                Biology = biology,
                Personality = BuildPersonality(),
                Snapshot = snapshot,
                BodyMassKg = mass,
                HeightCm = 160.0,
                BodyFatFraction = fat,
                Random = random,
                Logger = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning)).CreateLogger("Test"),
                EventBus = new NullEventBus(),
                Scheduler = new NullScheduler()
            };
        }

        private static Personality BuildPersonality()
            => new(
                new BigFive(0.5, 0.5, 0.5, 0.5, 0.5), AttachmentProfile.Secure, CommunicationStyle.Direct,
                new MotivationWeights(0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5), Sociosexuality.Intermediate, Chronotype.Neutral);

        private sealed class Collector : IEventCollector
        {
            private readonly List<IDomainEvent> _events = new();

            public IReadOnlyList<IDomainEvent> Events => _events;

            public void Add(IDomainEvent e) => _events.Add(e);

            public IReadOnlyList<IDomainEvent> Drain() => _events.ToArray();
        }

        private sealed class SeededRandom : IRandomSource
        {
            private readonly Random _random;

            public SeededRandom(int seed)
            {
                _random = new Random(seed);
            }

            public int Next(int min, int max) => _random.Next(min, max);

            public double NextUnit() => _random.NextDouble();

            public bool Chance(double p) => _random.NextDouble() < p;
        }

        private sealed class AlwaysRandom : IRandomSource
        {
            public int Next(int min, int max) => min;

            public double NextUnit() => 0.0;

            public bool Chance(double p) => p > 0.0;
        }

        /// <summary>Minimal <see cref="IHuman"/> with a settable outbox and kin edges, for routing the nursing.</summary>
        private sealed class NursingHuman : IHuman
        {
            private readonly List<IDomainEvent> _received = new();
            private readonly Dictionary<HumanId, RelationshipEdge> _edges = new();
            private IReadOnlyList<IDomainEvent> _outbox = Array.Empty<IDomainEvent>();

            public NursingHuman(SexBiology biology)
            {
                Id = new HumanId(Guid.NewGuid());
                Biology = biology;
            }

            public HumanId Id { get; }

            public SexBiology Biology { get; }

            public Identity Identity => new(
                new Name { Original = "Test", Familiar = new[] { "Test" } },
                new Surname { Male = "Spy", Female = "Spy" },
                WDateOnly.New(120, 1, 1));

            public Personality Personality => BuildPersonality();

            public PsychologicalProfile PsychologyProfile => PsychologicalProfile.FromPersonality(BuildPersonality());

            public PhysicalAppearance PhysicalAppearance
                => TestAppearanceFactory.Build(
                    heightCm: 168, frame: BodyFrame.Medium, skinTone: SkinTone.Light, eyeColor: EyeColor.Brown,
                    hairColor: HairColorNatural.Brown, hairType: HairType.Straight, faceShape: FaceShape.Oval,
                    shoulderBreadthCm: 40, hipBreadthCm: 38, noseProjection: 0.5, lipFullness: 0.5);

            public AttractionProfile? AttractionProfile => null;

            public EnginesSnapshot Snapshot => new(
                new PhysiologyState(80, 0, 10, 10, 0, 0, 0, null),
                new PsychologyState(0.0, 0.5, 0.5, 10, 10, DiscreteEmotion.Neutral),
                new BehaviorState(10, 5, 5, 20, 50, 30, null),
                new InteractionSurface(null, false, 0.1, 0.1, SurfaceKind.Social),
                new RelationshipState(new Dictionary<HumanId, RelationshipEdge>(_edges)),
                new MemoryIndex(new List<EpisodicMemory>()));

            public IReadOnlyList<IDomainEvent> LastOutbox => _outbox;

            public int Age => 0;

            public StadiumType Stadium => StadiumType.Baby;

            public IReadOnlyList<IDomainEvent> ReceivedEvents => _received;

            public void AddMother(NursingHuman mother)
                => _edges[mother.Id] = new RelationshipEdge(
                    Id, mother.Id, 50, 50, 50, 0, 0, 0, 0, 50, 50, 50, new DomainBreakdown(50, 50, 50, 50, 50), KinRole: KinRole.Child);

            public void SetLastOutbox(params IDomainEvent[] events) => _outbox = events;

            public void ReceiveEvent(IDomainEvent @event) => _received.Add(@event);

            public void Tick(WDateTime now, WTimeSpan dt)
            { }

            public void RestoreSnapshot(EnginesSnapshot snapshot, WDateOnly today = default)
            { }

            public void FlushInbox()
            { }

            public int CompareTo(IHuman? other) => throw new NotImplementedException();
        }

        #region Stubs

        private sealed class AllFullPerceptionPolicy : IPerceptionFidelityPolicy
        {
            public PerceptionFidelityLevel GetLevel(HumanId id) => PerceptionFidelityLevel.Full;
        }

        private sealed class AllNearbyLodRuntime : ICognitiveResolutionLevelRuntime
        {
            public void Clear(HumanId id)
            { }

            public CognitiveResolutionLevel Get(HumanId id) => CognitiveResolutionLevel.Nearby;

            public void Set(HumanId id, CognitiveResolutionLevel level)
            { }
        }

        private sealed class NeutralAttractionCalculator : IAttractionCalculator
        {
            public AttractionResult Calculate(
                AttractionProfile observerProfile,
                PhysicalAppearance targetAppearance,
                AppearanceView targetView,
                SexBiology targetBiology,
                double observerValence = 0.0,
                double observerArousal = 0.0,
                int? observerAgeYears = null,
                int? targetAgeYears = null)
                => AttractionResult.Neutral;
        }

        private sealed class ConstantSpeedProvider(double metersPerMinute) : IMovementSpeedProvider
        {
            public double GetSpeedMetersPerMinute(
                EnginesSnapshot snapshot, TerrainType terrain = TerrainType.Indoor) => metersPerMinute;
        }

        private sealed class EmptyWorldObjectProvider : IWorldObjectProvider
        {
            public IEnumerable<WorldObject> GetObjectsAt(string locationId) => Enumerable.Empty<WorldObject>();

            public IEnumerable<WorldObject> GetAllObjects() => Enumerable.Empty<WorldObject>();

            public void AddObject(WorldObject obj)
            { }

            public WorldObject? FindObject(string objectId) => null;
        }

        #endregion Stubs
    }
}
