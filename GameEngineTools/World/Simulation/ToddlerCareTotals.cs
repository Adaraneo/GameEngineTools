// ToddlerCareTotals.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.World.Simulation
{
    /// <summary>What one weaned toddler has been given by its caregivers so far, for a monitor to report.</summary>
    public sealed class ToddlerCareTotals
    {
        /// <summary>World days on which at least one care request was routed.</summary>
        public int Days { get; internal set; }

        /// <summary>Energy given as the mother's milk.</summary>
        public double MilkKcal { get; internal set; }

        /// <summary>Energy given as food (also the share a non-nursing caregiver gives instead of milk).</summary>
        public double FoodKcal { get; internal set; }

        /// <summary>Water given, in litres.</summary>
        public double WaterL { get; internal set; }
    }
}
