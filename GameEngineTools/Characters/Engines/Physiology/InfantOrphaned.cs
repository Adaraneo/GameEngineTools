// InfantOrphaned.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Physiology
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.World.Utils.Time;

    /// <summary>Delivered to a nursing-age infant whose mother has died, so no milk can come.</summary>
    public sealed record InfantOrphaned(WDateTime OccurredAt, HumanId Child) : IDomainEvent;
}
