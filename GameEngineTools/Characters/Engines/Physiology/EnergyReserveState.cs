// EnergyReserveState.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    /// <summary>The body's physical energy stores: adipose mass and the rest of the body (fat-free mass); weight is their sum (see docs/plans/energy-reserve.md).</summary>
    /// <param name="FatKg">Fat mass in kg, the first fuel; never below the configured minimum.</param>
    /// <param name="LeanKg">Fat-free mass in kg (muscle, organs, bone, body water), burned when fat runs low.</param>
    /// <param name="FatReferenceKg">Fat mass at the start (or after the last refill to it), the reference the starvation adaptation of the basal rate is measured against.</param>
    public sealed record EnergyReserveState(double FatKg, double LeanKg, double FatReferenceKg);
}
