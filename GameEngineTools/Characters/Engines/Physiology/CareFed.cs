// CareFed.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Delivered to a toddler when its caregiver has given it food and water; the energy counts as eaten and the water goes into the stomach.</summary>
    public sealed record CareFed(WDateTime OccurredAt, HumanId Child, HumanId Caregiver, double Kcal, double WaterL) : IDomainEvent;
}
