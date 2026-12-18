// MilkRequested.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Emitted by a nursing-age infant each tick for the milk it needs; the scene routes it to the mother.</summary>
    public sealed record MilkRequested(WDateTime OccurredAt, HumanId Child, double Kcal) : IDomainEvent;
}
