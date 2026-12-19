// GrowthProfile.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;

    /// <summary>The per-child terms that move a child along the WHO growth curves: puberty tempo, spurt velocity and the height lost to unmet energy.</summary>
    /// <param name="TimingYears">Years the puberty comes later (positive) or earlier (negative) than the mean, see <see cref="GrowthReference.MaturationAge"/>.</param>
    /// <param name="Velocity">SITAR spurt velocity gamma: positive is a sharper and shorter spurt.</param>
    /// <param name="SpurtCentreYears">Age about which the spurt velocity stretches the age axis.</param>
    /// <param name="HeightZOffset">Height z-score subtracted everywhere the child's height is read (0 or positive; the persistent growth deficit).</param>
    public sealed record GrowthProfile(double TimingYears = 0.0, double Velocity = 0.0, double SpurtCentreYears = 13.0, double HeightZOffset = 0.0)
    {
        /// <summary>The median child: no shift, no stretch, no deficit.</summary>
        public static GrowthProfile Median { get; } = new();

        /// <summary>The profile of a child from its physiology state: its own tempo and velocity, the spurt centre of its sex and the growth deficit kept for good (deficit times the persistence of the config; BMI is not touched by it).</summary>
        public static GrowthProfile Of(PhysiologyState physiology, SexBiology sex, PhysiologyConfig cfg)
        {
            var centre = sex switch
            {
                SexBiology.Female => cfg.SpurtCentreGirlsYears,
                SexBiology.Male => cfg.SpurtCentreBoysYears,
                _ => 0.5 * (cfg.SpurtCentreGirlsYears + cfg.SpurtCentreBoysYears)
            };
            return new GrowthProfile(physiology.PubertyTimingYears, physiology.SpurtVelocity, centre, physiology.GrowthDeficitZ * cfg.GrowthDeficitPersistence);
        }
    }
}
