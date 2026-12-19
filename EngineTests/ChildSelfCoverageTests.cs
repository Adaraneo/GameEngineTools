// ChildSelfCoverageTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Generation;

    /// <summary>The child self-coverage table S(age) and the child work-hours table.</summary>
    [TestClass]
    public class ChildSelfCoverageTests
    {
        private static readonly ChildSubsistenceEconomy[] Economies = { ChildSubsistenceEconomy.Farming, ChildSubsistenceEconomy.Foraging };

        private static readonly SexBiology[] Sexes = { SexBiology.Female, SexBiology.Male, SexBiology.Intersex, SexBiology.Unknown };

        [TestMethod]
        public void Farming_HitsTheAnchorPoints()
        {
            var f = ChildSubsistenceEconomy.Farming;
            Assert.AreEqual(0.0, ChildSelfCoverage.Share(f, SexBiology.Female, 3.0), 1e-12);
            Assert.AreEqual(0.5, ChildSelfCoverage.Share(f, SexBiology.Female, 6.0), 1e-12);
            Assert.AreEqual(0.5, ChildSelfCoverage.Share(f, SexBiology.Male, 6.0), 1e-12);
            Assert.AreEqual(1.0, ChildSelfCoverage.Share(f, SexBiology.Female, 15.0), 1e-12);
            Assert.AreEqual(1.0, ChildSelfCoverage.Share(f, SexBiology.Male, 16.5), 1e-12);
            Assert.IsTrue(ChildSelfCoverage.Share(f, SexBiology.Male, 15.0) < 1.0, "Boys are not yet net producers at 15.");
            Assert.AreEqual(1.0, ChildSelfCoverage.Share(f, SexBiology.Male, 30.0), 1e-12);
        }

        [TestMethod]
        public void Foraging_HitsTheAnchorPoints()
        {
            var g = ChildSubsistenceEconomy.Foraging;
            Assert.AreEqual(0.0, ChildSelfCoverage.Share(g, SexBiology.Male, 3.0), 1e-12);
            Assert.AreEqual(0.25, ChildSelfCoverage.Share(g, SexBiology.Female, 6.0), 1e-12);
            Assert.AreEqual(0.6, ChildSelfCoverage.Share(g, SexBiology.Male, 14.0), 1e-12);
            Assert.AreEqual(1.0, ChildSelfCoverage.Share(g, SexBiology.Female, 19.0), 1e-12);
        }

        [TestMethod]
        public void Share_IsMonotoneAndWithinZeroToOne()
        {
            foreach (var economy in Economies)
            {
                foreach (var sex in Sexes)
                {
                    var previous = 0.0;
                    for (var age = 0.0; age <= 25.0; age += 0.25)
                    {
                        var s = ChildSelfCoverage.Share(economy, sex, age);
                        Assert.IsTrue(s >= 0.0 && s <= 1.0, $"{economy} {sex} {age}: {s}");
                        Assert.IsTrue(s >= previous - 1e-12, $"{economy} {sex} {age}: {s} < {previous}");
                        previous = s;
                    }
                }
            }
        }

        [TestMethod]
        public void SexNeither_IsTheMeanOfBoth()
        {
            foreach (var age in new[] { 4.0, 8.0, 12.0, 16.0 })
            {
                var mean = 0.5 * (ChildSelfCoverage.Share(ChildSubsistenceEconomy.Farming, SexBiology.Female, age)
                    + ChildSelfCoverage.Share(ChildSubsistenceEconomy.Farming, SexBiology.Male, age));
                Assert.AreEqual(mean, ChildSelfCoverage.Share(ChildSubsistenceEconomy.Farming, SexBiology.Intersex, age), 1e-12);
                Assert.AreEqual(mean, ChildSelfCoverage.Share(ChildSubsistenceEconomy.Farming, SexBiology.Unknown, age), 1e-12);
            }
        }

        [TestMethod]
        public void WorkHours_HitTheAnchorsAndNeverFall()
        {
            var f = ChildSubsistenceEconomy.Farming;
            var g = ChildSubsistenceEconomy.Foraging;
            Assert.AreEqual(0.0, ChildActivityBudget.WorkHoursPerDay(f, 5.9), 1e-12);
            Assert.AreEqual(4.0, ChildActivityBudget.WorkHoursPerDay(f, 6.0), 1e-12);
            Assert.AreEqual(5.0, ChildActivityBudget.WorkHoursPerDay(f, 10.0), 1e-12);
            Assert.AreEqual(6.0, ChildActivityBudget.WorkHoursPerDay(f, 14.0), 1e-12);
            Assert.AreEqual(6.0, ChildActivityBudget.WorkHoursPerDay(f, 15.0), 1e-12);
            Assert.AreEqual(3.0, ChildActivityBudget.WorkHoursPerDay(g, 14.0), 1e-12);

            foreach (var economy in Economies)
            {
                var previous = 0.0;
                for (var age = 0.0; age <= 20.0; age += 0.25)
                {
                    var h = ChildActivityBudget.WorkHoursPerDay(economy, age);
                    Assert.IsTrue(h >= previous - 1e-12, $"{economy} {age}");
                    previous = h;
                }
            }
        }
    }
}
