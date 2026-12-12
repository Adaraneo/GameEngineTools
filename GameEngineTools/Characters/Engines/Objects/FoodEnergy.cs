// FoodEnergy.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Engines.Objects
{
    using GameEngineTools.World.Objects;
    using GameEngineTools.World.Objects.Crops;
    using GameEngineTools.World.Work;

    /// <summary>The energy of one portion of food: kcal per 100 g from the object or its catalog type, times the grams eaten.</summary>
    public static class FoodEnergy
    {
        /// <summary>Energy of what one meal takes from the object in kcal (a stock gives one unit, anything else is eaten whole); null when no energy density or no weight is known.</summary>
        public static double? PortionKcal(WorldObject o, WorkCatalog catalog, CropConfig crop)
        {
            var per100 = o.NutritionalProfile?.KcalPer100g ?? catalog.KcalPer100g(o.TypeId);
            if (per100 is not { } density)
                return null;

            var typed = catalog.Type(o.TypeId) is not null;
            var grams = o.IsStock ? crop.GramsPerUnit : o.WeightGrams > 0 ? o.WeightGrams : typed ? catalog.WeightGrams(o.TypeId) : 0.0;
            return grams > 0.0 ? density * grams / 100.0 : null;
        }
    }
}
