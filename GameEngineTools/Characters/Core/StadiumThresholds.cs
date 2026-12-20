// StadiumThresholds.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Core
{
    /// <summary>
    /// Age boundaries (in years, inclusive lower bound) for each <see cref="StadiumType"/>; bound from <c>Characters:Stadium</c>.
    /// </summary>
    /// <remarks>
    /// The one source of the boundaries: <see cref="Current"/> is set once at start-up (the runtime does it from the configuration) and read by
    /// <see cref="StadiumResolver"/>, so the behavior gate, the escort and the generators always agree on who is a baby.
    /// </remarks>
    public sealed record StadiumThresholds(
        int ChildMin,
        int TeenagerMin,
        int AdultMin,
        int MidAgedMin,
        int OldMin)
    {
        private static StadiumThresholds _current = Default;

        /// <summary>Parameterless constructor for configuration binding — all fields use the defaults.</summary>
        public StadiumThresholds() : this(3, 12, 18, 40, 65) { }

        /// <summary>The boundaries every stage lookup uses; <see cref="Default"/> until <see cref="Configure"/> is called.</summary>
        public static StadiumThresholds Current => _current;

        /// <summary>
        /// Default thresholds: Baby 0-2, Child 3-11, Teenager 12-17,
        /// Adult 18-39, MidAged 40-64, Old 65+.
        /// </summary>
        public static StadiumThresholds Default => new(
            ChildMin: 3,
            TeenagerMin: 12,
            AdultMin: 18,
            MidAgedMin: 40,
            OldMin: 65);

        /// <summary>Sets the boundaries every stage lookup uses.</summary>
        /// <param name="thresholds">The boundaries; they must rise from child to old.</param>
        public static void Configure(StadiumThresholds thresholds)
        {
            if (!(0 < thresholds.ChildMin && thresholds.ChildMin < thresholds.TeenagerMin && thresholds.TeenagerMin < thresholds.AdultMin
                && thresholds.AdultMin < thresholds.MidAgedMin && thresholds.MidAgedMin < thresholds.OldMin))
            {
                throw new System.ArgumentException("Stage boundaries must be positive and rise from ChildMin to OldMin.", nameof(thresholds));
            }

            _current = thresholds;
        }

        /// <summary>Restores the default boundaries (test isolation).</summary>
        public static void Reset() => _current = Default;
    }
}
