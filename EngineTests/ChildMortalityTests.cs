// ChildMortalityTests.cs
// Copyright (c) 50PSoftware

namespace EngineTests
{
    using System;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.World.Core.Time;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    /// <summary>The baseline child mortality reproduces the pooled cumulative shares (Volk and Atkinson 2013) and the orphan ratio falls with age.</summary>
    [TestClass]
    public class ChildMortalityTests : TestBase
    {
        private static readonly PhysiologyConfig Cfg = new PhysiologyConfig();

        private static double DaysInYear => 322.0;

        private static double Survival(double toYears, bool orphaned)
        {
            var hoursPerYear = DaysInYear * WWorld.Spec.HoursPerDay;
            var cumulative = 0.0;
            var steps = (int)(toYears * hoursPerYear);
            for (var i = 0; i < steps; i++)
            {
                cumulative += ChildMortalityMath.HourlyRisk((i + 0.5) / hoursPerYear, DaysInYear, orphaned, Cfg);
            }

            return Math.Exp(-cumulative);
        }

        [TestMethod]
        public void Hazard_IntegratesTo27PercentAtOneYear()
        {
            Assert.AreEqual(0.27, 1.0 - Survival(1.0, false), 0.005);
        }

        [TestMethod]
        public void Hazard_IntegratesTo475PercentAtFifteenYears()
        {
            Assert.AreEqual(0.475, 1.0 - Survival(15.0, false), 0.005);
        }

        [TestMethod]
        public void Hazard_NeonatalPeriodHoldsTheNeonatalShare()
        {
            var risk = ChildMortalityMath.HourlyRisk(1.0 / DaysInYear, DaysInYear, false, Cfg);

            Assert.AreEqual(1.0 - Cfg.InfantNeonatalDeathFraction, Math.Exp(-risk * Cfg.InfantNeonatalDays * WWorld.Spec.HoursPerDay), 1e-9);
        }

        [TestMethod]
        public void Hazard_EarlyChildhoodIsTwiceTheLaterLevel_AndEndsAtFifteen()
        {
            var early = ChildMortalityMath.HourlyRisk(2.0, DaysInYear, false, Cfg);
            var late = ChildMortalityMath.HourlyRisk(10.0, DaysInYear, false, Cfg);

            Assert.IsTrue(late > 0.0);
            Assert.AreEqual(Cfg.ChildMortalityEarlyHazardRatio, early / late, 1e-9);
            Assert.AreEqual(0.0, ChildMortalityMath.HourlyRisk(15.0, DaysInYear, true, Cfg), 1e-15);
            Assert.AreEqual(0.0, ChildMortalityMath.HourlyRisk(-0.1, DaysInYear, false, Cfg), 1e-15);
        }

        [TestMethod]
        public void OrphanRatio_HoldsWhileNursed_ThenFallsLinearlyToOne()
        {
            var nursingEnd = Cfg.NursingDays / DaysInYear;
            var mid = (nursingEnd + Cfg.OrphanedMortalityEndYears) / 2.0;

            Assert.AreEqual(Cfg.OrphanedInfantMortalityRatio, ChildMortalityMath.OrphanRatio(0.1, DaysInYear, Cfg), 1e-12);
            Assert.AreEqual(Cfg.OrphanedInfantMortalityRatio, ChildMortalityMath.OrphanRatio(nursingEnd, DaysInYear, Cfg), 1e-12);
            Assert.AreEqual((Cfg.OrphanedInfantMortalityRatio + 1.0) / 2.0, ChildMortalityMath.OrphanRatio(mid, DaysInYear, Cfg), 1e-9);
            Assert.AreEqual(1.0, ChildMortalityMath.OrphanRatio(Cfg.OrphanedMortalityEndYears, DaysInYear, Cfg), 1e-12);
            Assert.AreEqual(1.0, ChildMortalityMath.OrphanRatio(9.0, DaysInYear, Cfg), 1e-12);
        }

        [TestMethod]
        public void Hazard_OrphanIsRaisedByTheRatio()
        {
            var normal = ChildMortalityMath.HourlyRisk(0.2, DaysInYear, false, Cfg);
            var orphan = ChildMortalityMath.HourlyRisk(0.2, DaysInYear, true, Cfg);
            var normalToddler = ChildMortalityMath.HourlyRisk(3.0, DaysInYear, false, Cfg);
            var orphanToddler = ChildMortalityMath.HourlyRisk(3.0, DaysInYear, true, Cfg);

            Assert.AreEqual(normal * Cfg.OrphanedInfantMortalityRatio, orphan, 1e-15);
            Assert.AreEqual(normalToddler * ChildMortalityMath.OrphanRatio(3.0, DaysInYear, Cfg), orphanToddler, 1e-15);
            Assert.IsTrue(orphanToddler > normalToddler);
        }
    }
}
