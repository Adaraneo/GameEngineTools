// FoodConsumed.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Objects
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Fired when a character eats or drinks something with energy; <c>Kcal</c> is null when the catalog has no energy value for it.</summary>
    public sealed record FoodConsumed(
        WDateTime OccurredAt,
        HumanId Actor,
        string ObjectId,
        double? Kcal) : IDomainEvent;
}
