// EnergyReserveState.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    /// <summary>The body's physical energy stores: adipose mass and the rest of the body (fat-free mass); weight is their sum (see docs/plans/energy-reserve.md).</summary>
    /// <param name="FatKg">Fat mass in kg, the first fuel; never below the configured minimum.</param>
    /// <param name="LeanKg">Fat-free mass in kg (muscle, organs, bone, body water), burned when fat runs low.</param>
    /// <param name="FatReferenceKg">Fat mass the body defends: set from the start body and moved slowly towards the actual fat; appetite feedback and the starvation adaptation of the basal rate are measured against it.</param>
    public sealed record EnergyReserveState(double FatKg, double LeanKg, double FatReferenceKg);
}
