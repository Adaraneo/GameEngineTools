// NewbornIntroducer.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Generation
{
    using System;
    using System.Collections.Generic;
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;
    using GameEngineTools.Characters.Hosting;
    using GameEngineTools.World.Utils.Time;

    /// <summary>
    /// Turns a <see cref="ChildBorn"/> event into a live newborn: generates it from both parents, creates it and wires the family bonds.
    /// Placing it in the world and adding it to the scene stay with the caller.
    /// </summary>
    public sealed class NewbornIntroducer
    {
        private readonly IChildBlueprintGenerator _generator;
        private readonly IHumanFactory _factory;
        private readonly FamilyGraph _familyGraph;

        /// <summary>Initializes the introducer with the generation and family services.</summary>
        public NewbornIntroducer(IChildBlueprintGenerator generator, IHumanFactory factory, FamilyGraph familyGraph)
        {
            _generator = generator;
            _factory = factory;
            _familyGraph = familyGraph;
        }

        /// <summary>Creates the newborn of a <see cref="ChildBorn"/> in the mother's last outbox, or returns null when there is none or the father is not among the characters.</summary>
        public IHuman? TryIntroduce(IHuman mother, IReadOnlyList<IHuman> characters, WDateTime now)
        {
            ArgumentNullException.ThrowIfNull(mother);
            ArgumentNullException.ThrowIfNull(characters);

            ChildBorn? birth = null;
            foreach (var ev in mother.LastOutbox)
            {
                if (ev is ChildBorn cb)
                {
                    birth = cb;
                    break;
                }
            }

            if (birth is null)
            {
                return null;
            }

            IHuman? father = null;
            foreach (var c in characters)
            {
                if (c.Id == birth.ParentB)
                {
                    father = c;
                    break;
                }
            }

            if (father is null)
            {
                return null;
            }

            var blueprint = _generator.Generate(parentA: father, parentB: mother, bornOn: now.Date, seed: null);
            var newborn = _factory.Create(blueprint);

            FamilyBuilder.WireNewborn(_familyGraph, father, mother, newborn, now);
            newborn.FlushInbox();
            return newborn;
        }
    }
}
