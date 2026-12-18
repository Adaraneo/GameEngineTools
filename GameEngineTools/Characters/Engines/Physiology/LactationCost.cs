// LactationCost.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Delivered to a mother for the energy of the milk she has given; it is taken from her energy reserve and keeps her lactating.</summary>
    public sealed record LactationCost(WDateTime OccurredAt, HumanId Mother, HumanId Child, double Kcal) : IDomainEvent;
}
