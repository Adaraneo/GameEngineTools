// WorldBirths.cs
// Copyright (c) 50PSoftware

namespace WorldObserver.Simulation
{
    using System;
    using System.Collections.Generic;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Generation;
    using GameEngineTools.Narrative;
    using GameEngineTools.World.Simulation;
    using GameEngineTools.World.Utils.Time;
    using Microsoft.Extensions.DependencyInjection;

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

                names[newborn.Id] = new NarrativeCharacterInfo(newborn.Identity.FirstName.Original, newborn.Biology);
                scene.AddCharacter(newborn);
                (born ??= new List<IHuman>()).Add(newborn);
            }

            return born ?? (IReadOnlyList<IHuman>)Array.Empty<IHuman>();
        }
    }
}
