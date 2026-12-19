// ToddlerCareRequested.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Emitted by a weaned child under the protected age each tick for the milk, food and water its caregiver should give; the scene routes it.</summary>
    public sealed record ToddlerCareRequested(WDateTime OccurredAt, HumanId Child, double MilkKcal, double FoodKcal, double WaterL) : IDomainEvent;
}
