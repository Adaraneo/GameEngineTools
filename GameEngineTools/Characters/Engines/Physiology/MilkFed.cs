// MilkFed.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Delivered to an infant when its mother has given the milk it asked for.</summary>
    public sealed record MilkFed(WDateTime OccurredAt, HumanId Child, HumanId Mother, double Kcal) : IDomainEvent;
}
