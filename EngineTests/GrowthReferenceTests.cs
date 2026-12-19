// GrowthReferenceTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Characters.Hosting.Defaults;
    using Microsoft.Extensions.DependencyInjection;
    using System;

    /// <summary>The WHO growth tables behind a child's height and BMI, and the height projection that follows them.</summary>
    [TestClass]
    public class GrowthReferenceTests : TestBase
    {
        [TestMethod]
        public void Medians_MatchTheWhoTables()
        {
            Assert.AreEqual(49.8842, GrowthReference.HeightCm(SexBiology.Male, 0.0, 0.0), 1e-4, "WHO boys, day 0.");
            Assert.AreEqual(75.6999, GrowthReference.HeightCm(SexBiology.Male, 364.0 / GrowthReference.ReferenceDaysPerYear, 0.0), 1e-3, "WHO boys, day 364.");
            Assert.AreEqual(176.5432, GrowthReference.HeightCm(SexBiology.Male, 19.0, 0.0), 1e-3, "WHO reference, boys, 228 months.");
            Assert.AreEqual(163.1548, GrowthReference.HeightCm(SexBiology.Female, 19.0, 0.0), 1e-3, "WHO reference, girls, 228 months.");
            Assert.AreEqual(13.4069, GrowthReference.Bmi(SexBiology.Male, 0.0, 0.0), 1e-4, "WHO BMI boys, day 0.");
        }

        [TestMethod]
        public void ZScore_IsTheInverseOfTheValue()
        {
            foreach (var age in new[] { 0.3, 2.0, 7.5, 14.0, 19.0 })
            {
                var height = GrowthReference.HeightCm(SexBiology.Female, age, 1.3);
                Assert.AreEqual(1.3, GrowthReference.HeightZ(SexBiology.Female, age, height), 1e-9);
                var bmi = GrowthReference.Bmi(SexBiology.Male, age, -0.8);
                Assert.AreEqual(-0.8, GrowthReference.BmiZ(SexBiology.Male, age, bmi), 1e-9);
            }
        }

        [TestMethod]
        public void TheStandardsAndTheReferenceJoinWithoutAJump()
        {
            var before = GrowthReference.HeightCm(SexBiology.Female, 4.99, 0.0);
            var after = GrowthReference.HeightCm(SexBiology.Female, 5.01, 0.0);

            Assert.IsTrue(Math.Abs(after - before) < 0.5, $"{before:F2} cm to {after:F2} cm across 5 years.");
        }

        [TestMethod]
        public void ProjectedHeight_GrowsFromBirthToTheBlueprintsAdultHeight()
        {
            var rngFactory = ServiceProvider.GetRequiredService<IRandomSourceFactory>();
            var blueprint = new AppearanceGenerator(rngFactory).GenerateBlueprint(SexBiology.Female, seed: 11);
            var adult = AppearanceProjector.Project(blueprint, 30.0).Body.Proportions.HeightCm;
            var previous = 0.0;

            foreach (var age in new[] { 0.0, 0.5, 1.0, 2.0, 5.0, 10.0, 15.0, 18.0, 19.0 })
            {
                var height = AppearanceProjector.Project(blueprint, age).Body.Proportions.HeightCm;
                Assert.IsTrue(height >= previous, $"Height fell at {age} years: {previous} to {height}.");
                previous = height;
            }

            Assert.AreEqual(adult, previous, 0.11, "At 19 years the child has its adult height.");
            var birth = AppearanceProjector.Project(blueprint, 0.0).Body.Proportions.HeightCm;
            Assert.IsTrue(birth > 46.0 && birth < 54.0, $"Birth length {birth} cm.");
        }

        [TestMethod]
        public void PercentileShare_RisesFromAFractionToTheWholeInTwoYears()
        {
            Assert.AreEqual(0.3, GrowthReference.PercentileShare(0.0), 1e-9);
            Assert.AreEqual(1.0, GrowthReference.PercentileShare(2.0), 1e-9);
            Assert.AreEqual(1.0, GrowthReference.PercentileShare(10.0), 1e-9);
        }
    }
}
