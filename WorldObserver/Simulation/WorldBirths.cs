// WorldBirths.cs
// Copyright (c) 50PSoftware

namespace WorldObserver.Simulation
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Logging;
    using GameEngineTools.Narrative;
    using GameEngineTools.World.Simulation;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;

    /// <summary>Brings the newborns of a tick into the live world: creates them, places them with the mother and adds them to the scene.</summary>
    public static class WorldBirths
    {
        /// <summary>
        /// Scans this tick's outboxes for a <see cref="GameEngineTools.Characters.Engines.Physiology.ChildBorn"/> and introduces each newborn;
        /// needs both parents present. Returns the newborns so the caller can count or log them.
        /// </summary>
        public static IReadOnlyList<IHuman> Introduce(
            WDateTime now,
            IReadOnlyList<IHuman> characters,
            IServiceProvider services,
            WorldContext ctx,
            SimulationScene scene,
            IDictionary<HumanId, NarrativeCharacterInfo> names)
        {
            var introducer = services.GetRequiredService<NewbornIntroducer>();
            var log = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(WorldBirths));
            List<IHuman>? born = null;

            foreach (var mother in characters)
            {
                var newborn = introducer.TryIntroduce(mother, characters, now);
                if (newborn is null)
                {
                    continue;
                }

                var motherLocation = ctx.Locations.GetLocation(mother.Id);
                if (motherLocation is not null)
                {
                    ctx.Locations.MoveCharacter(newborn.Id, motherLocation);
                    ctx.Orchestrator.InvalidateLocation(motherLocation);
                }

                LogBirth(log, mother, newborn, characters, motherLocation, ctx.Locations.GetLocation(newborn.Id));
                names[newborn.Id] = new NarrativeCharacterInfo(newborn.Identity.FirstName.Original, newborn.Biology);
                scene.AddCharacter(newborn);
                (born ??= new List<IHuman>()).Add(newborn);
            }

            return born ?? (IReadOnlyList<IHuman>)Array.Empty<IHuman>();
        }

        private static void LogBirth(ILogger log, IHuman mother, IHuman newborn, IReadOnlyList<IHuman> characters, string? motherLocation, string? childLocation)
        {
            var fatherId = mother.LastOutbox.OfType<ChildBorn>().Select(b => b.ParentB).FirstOrDefault();
            var father = characters.FirstOrDefault(c => c.Id == fatherId);
            using (log.BeginCharacterScope(mother.Id.Value, nameof(WorldBirths)))
            {
                log.ChildIntroduced(
                    mother.Id.Value.ToString(),
                    mother.Identity.FirstName.Original,
                    newborn.Id.Value.ToString(),
                    newborn.Identity.FirstName.Original,
                    newborn.Biology.ToString(),
                    fatherId.Value.ToString(),
                    father?.Identity.FirstName.Original ?? "?",
                    motherLocation ?? "unplaced",
                    childLocation ?? "unplaced");
            }
        }
    }
}
