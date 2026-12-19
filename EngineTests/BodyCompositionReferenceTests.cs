// BodyCompositionReferenceTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Traits;
    using TraitsProjector = GameEngineTools.Characters.Traits.AppearanceProjector;

    /// <summary>The Shypailo and Wong 2020 FMI and FFMI references and the child body-fat share built on them.</summary>
    [TestClass]
    public class BodyCompositionReferenceTests
    {
        private static readonly PhysiologyState Physio = new(70, 0, 25, 20, 5, 10, 0, null);

        [TestMethod]
        public void TablePoints_MatchTheCsv()
        {
            Assert.AreEqual(System.Math.Exp(1.33), BodyCompositionReference.Fmi(SexBiology.Female, 8.0, 0.0), 1e-9, "White girl, 8 y, median FMI.");
            Assert.AreEqual(12.58, BodyCompositionReference.Ffmi(SexBiology.Female, 8.0, 0.0), 1e-9, "White/Hispanic girl, 8 y.");
            Assert.AreEqual(12.58 + 1.49, BodyCompositionReference.Ffmi(SexBiology.Female, 8.0, 1.0), 1e-9);
            Assert.AreEqual(System.Math.Exp(1.11), BodyCompositionReference.Fmi(SexBiology.Male, 8.0, 0.0), 1e-9, "White/black boy, 8 y.");
            Assert.AreEqual(13.03, BodyCompositionReference.Ffmi(SexBiology.Male, 8.0, 0.0), 1e-9, "White/Hispanic boy, 8 y.");
            Assert.AreEqual(System.Math.Exp(1.34), BodyCompositionReference.Fmi(SexBiology.Male, 2.0, 0.0), 1e-9, "First row, boys.");
        }

        [TestMethod]
        public void HalfYear_IsInterpolatedLinearly()
        {
            var expected = System.Math.Exp(0.5 * (1.33 + 1.38));
            Assert.AreEqual(expected, BodyCompositionReference.Fmi(SexBiology.Female, 8.5, 0.0), 1e-9);
            Assert.AreEqual(0.5 * (12.58 + 12.86), BodyCompositionReference.Ffmi(SexBiology.Female, 8.5, 0.0), 1e-9);
        }

        [TestMethod]
        public void AgeIsClampedToTheTable()
        {
            Assert.AreEqual(BodyCompositionReference.Fmi(SexBiology.Female, 2.0, 0.5), BodyCompositionReference.Fmi(SexBiology.Female, 0.5, 0.5), 1e-12);
            Assert.AreEqual(BodyCompositionReference.Fmi(SexBiology.Male, 21.0, 0.5), BodyCompositionReference.Fmi(SexBiology.Male, 40.0, 0.5), 1e-12);
        }

        [TestMethod]
        public void HigherZ_GivesLargerFmi()
        {
            Assert.IsTrue(BodyCompositionReference.Fmi(SexBiology.Male, 10.0, 1.0) > BodyCompositionReference.Fmi(SexBiology.Male, 10.0, -1.0));
        }

        [TestMethod]
        public void OtherSex_IsTheMeanOfBoth()
        {
            var mean = 0.5 * (BodyCompositionReference.Fmi(SexBiology.Male, 9.0, 0.0) + BodyCompositionReference.Fmi(SexBiology.Female, 9.0, 0.0));
            Assert.AreEqual(mean, BodyCompositionReference.Fmi(SexBiology.Intersex, 9.0, 0.0), 1e-12);
        }

        [TestMethod]
        public void FatFraction_IsFmiOverBmiAndClamped()
        {
            var fmi = BodyCompositionReference.Fmi(SexBiology.Female, 8.0, 0.0);
            Assert.AreEqual(fmi / 16.0, BodyCompositionReference.FatFraction(SexBiology.Female, 8.0, 16.0, 0.0), 1e-12);
            Assert.AreEqual(BodyCompositionReference.MaxFatFraction, BodyCompositionReference.FatFraction(SexBiology.Female, 8.0, 5.0, 2.0), 1e-12);
            Assert.AreEqual(BodyCompositionReference.MinFatFraction, BodyCompositionReference.FatFraction(SexBiology.Female, 8.0, 100.0, -2.0), 1e-12);
        }

        [TestMethod]
        public void EightYearGirl_HasAPlausibleBodyFat()
        {
            var view = TraitsProjector.Compute(Body(SexBiology.Female, 0.5), Physio, SexBiology.Female, new PhysicalAgingState(AgeYears: 8), growthBmi: 15.8, exactAgeYears: 8.2);
            Assert.IsTrue(view.BodyFatPct is > 15.0 and < 35.0, $"Body fat {view.BodyFatPct}.");
        }

        [TestMethod]
        public void BodyFat_IsContinuousAcrossTwentyToTwentyOne()
        {
            foreach (var sex in new[] { SexBiology.Female, SexBiology.Male })
            {
                var trait = Body(sex, 0.5);
                var a = Fat(trait, sex, 19.9);
                var b = Fat(trait, sex, 20.5);
                var c = Fat(trait, sex, 21.1);
                System.Console.WriteLine($"{sex}: 19.9={a:F1} 20.5={b:F1} 21.1={c:F1}");
                Assert.IsTrue(System.Math.Abs(a - b) < 4.0 && System.Math.Abs(b - c) < 4.0, $"{sex}: {a:F1}, {b:F1}, {c:F1}.");
            }
        }

        [TestMethod]
        public void AdultsAndInfants_KeepTheOldExpression()
        {
            foreach (var (sex, age) in new[] { (SexBiology.Female, 25), (SexBiology.Male, 40), (SexBiology.Female, 1), (SexBiology.Male, 0) })
            {
                var trait = Body(sex, 0.7);
                var view = TraitsProjector.Compute(trait, Physio, sex, new PhysicalAgingState(AgeYears: age), exactAgeYears: age + 0.3);
                var male = sex == SexBiology.Male ? 1.0 : 0.0;
                var deurenberg = age <= 15 ? 1.51 * view.Bmi - 0.70 * age - 3.6 * male + 1.4 : 1.20 * view.Bmi + 0.23 * age - 10.8 * male - 5.4;
                var expected = System.Math.Clamp(deurenberg * 0.45 + (8.0 + 0.7 * 37.0) * 0.55, 8, 45);
                Assert.AreEqual(expected, view.BodyFatPct, 0.06, $"{sex}, {age} y.");
            }
        }

        [TestMethod]
        public void ReserveHandover_AtTwelve_KeepsWeightAndBodyFat()
        {
            foreach (var sex in new[] { SexBiology.Female, SexBiology.Male })
            {
                var trait = Body(sex, 0.6);
                var before = TraitsProjector.Compute(trait, Physio, sex, new PhysicalAgingState(AgeYears: 12), growthBmi: 17.5, exactAgeYears: 12.0);
                var reserve = EnergyMath.Initial(before.WeightKg, before.BodyFatPct / 100.0, new PhysiologyConfig());
                var after = TraitsProjector.Compute(trait, Physio with { EnergyReserve = reserve }, sex, new PhysicalAgingState(AgeYears: 12), growthBmi: 17.5, exactAgeYears: 12.0);
                System.Console.WriteLine($"{sex}: fat {before.BodyFatPct:F2} -> {after.BodyFatPct:F2} %, weight {before.WeightKg:F2} -> {after.WeightKg:F2} kg");
                Assert.AreEqual(before.BodyFatPct, after.BodyFatPct, 0.1);
                Assert.AreEqual(before.WeightKg, after.WeightKg, 0.1);
            }
        }

        private static double Fat(PhysicalAppearance trait, SexBiology sex, double exactAge)
            => TraitsProjector.Compute(trait, Physio, sex, new PhysicalAgingState(AgeYears: (int)exactAge), exactAgeYears: exactAge).BodyFatPct;

        private static PhysicalAppearance Body(SexBiology sex, double adiposity)
        {
            var trait = TestAppearanceFactory.Build(heightCm: sex == SexBiology.Male ? 178.0 : 165.0);
            return trait with { Body = trait.Body with { SoftTissue = trait.Body.SoftTissue with { Adiposity = adiposity } } };
        }
    }
}
