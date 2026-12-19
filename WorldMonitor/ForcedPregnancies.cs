// ForcedPregnancies.cs
// Copyright (c) 50PSoftware

namespace WorldMonitor
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Starts every woman of a couple on day 270 of a term of 280, so a short run reaches births.</summary>
    public static class ForcedPregnancies
    {
        private const int DaysPregnant = 270;
        private const int TermDays = 280;

        /// <summary>Couples are built as consecutive woman, man pairs at the start of the roster; returns how many women were set.</summary>
        public static int Apply(IReadOnlyList<IHuman> characters, int couples, WDateOnly today)
        {
            var set = 0;
            for (var c = 0; c < couples && c * 2 + 1 < characters.Count; c++)
            {
                var woman = characters[c * 2];
                var man = characters[c * 2 + 1];
                var pregnancy = new PregnancyState(man.Id, today.AddDays(-DaysPregnant), today.AddDays(TermDays - DaysPregnant), Discovered: true, DiscoveredOn: today.AddDays(-DaysPregnant + 60), DaysPregnant: DaysPregnant);
                woman.RestoreSnapshot(woman.Snapshot with { Physiology = woman.Snapshot.Physiology with { Pregnancy = pregnancy } });
                set++;
            }

            return set;
        }
    }
}
