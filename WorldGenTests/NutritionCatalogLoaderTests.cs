// NutritionCatalogLoaderTests.cs
// Copyright (c) 50PSoftware

using GameEngineTools.World.Data;
using GameEngineTools.World.Objects;

namespace WorldGenTests;

[TestClass]
public class NutritionCatalogLoaderTests
{
    [TestMethod]
    public void Load_EmbeddedDefaultCatalog_ParsesWithoutError()
    {
        var catalog = NutritionCatalogLoader.Load();

        Assert.IsTrue(catalog.Count > 0);
    }

    [TestMethod]
    public void Load_EmbeddedDefaultCatalog_CoversHungerThirstRest_ForForestMountainAndAny()
    {
        var catalog = NutritionCatalogLoader.Load();

        foreach (var biome in new[] { "Forest", "Mountain", "Plains", "Coastline" })
        {
            foreach (var need in new[] { AffordanceType.Hunger, AffordanceType.Thirst, AffordanceType.Rest })
            {
                var hasMatch = catalog.Any(t => t.AffordanceType == need &&
                    (string.Equals(t.Biome, biome, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(t.Biome, "Any", StringComparison.OrdinalIgnoreCase)));
                Assert.IsTrue(hasMatch, $"No catalog template covers {need} for biome '{biome}' (directly or via Any).");
            }
        }
    }

    [TestMethod]
    public void Parse_ValidCsv_ReturnsExpectedTemplate()
    {
        const string csv = """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            test_food;Test Food;Forest;Hunger;0.5;100;600;true;20;5;2;;10;;;
            """;

        var templates = NutritionCatalogLoader.Parse(csv);

        Assert.AreEqual(1, templates.Count);
        var t = templates[0];
        Assert.AreEqual("test_food", t.TemplateId);
        Assert.AreEqual("Test Food", t.DisplayName);
        Assert.AreEqual("Forest", t.Biome);
        Assert.AreEqual(AffordanceType.Hunger, t.AffordanceType);
        Assert.AreEqual(0.5, t.Satisfaction, 1e-9);
        Assert.AreEqual(100, t.WeightGrams);
        Assert.AreEqual(600, t.RespawnMinutes);
        Assert.IsTrue(t.Pickable);
        Assert.AreEqual(20.0, t.CalorieGain);
        Assert.AreEqual(5.0, t.ProteinGain);
        Assert.AreEqual(2.0, t.IronGain);
        Assert.IsNull(t.VitaminDGain);
        Assert.AreEqual(10.0, t.HydrationGain);
        Assert.IsNull(t.HemeIronFraction);
        Assert.IsNull(t.VitaminCMilligrams);
    }

    [TestMethod]
    public void Parse_SkipsCommentAndBlankLines()
    {
        const string csv = """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            # this is a comment

            a;A;Any;Rest;0.25;0;0;false;;;;;;;;
            """;

        var templates = NutritionCatalogLoader.Parse(csv);

        Assert.AreEqual(1, templates.Count);
    }

    [TestMethod]
    public void Parse_DuplicateTemplateId_Throws()
    {
        const string csv = """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            dup;A;Any;Rest;0.25;0;0;false;;;;;;;;
            dup;B;Any;Rest;0.25;0;0;false;;;;;;;;
            """;

        Assert.Throws<FormatException>(() => NutritionCatalogLoader.Parse(csv));
    }

    [TestMethod]
    public void Parse_WrongColumnCount_Throws()
    {
        const string csv = """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            bad;Missing Columns;Any;Rest;0.25
            """;

        Assert.Throws<FormatException>(() => NutritionCatalogLoader.Parse(csv));
    }

    [TestMethod]
    public void Parse_KcalPer100gColumn_IsReadWhenGivenAndNullWhenEmpty()
    {
        const string csv = """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            sourced;Sourced;Any;Hunger;0.5;100;600;true;20;;;;;;;327
            unsourced;Unsourced;Any;Hunger;0.5;100;600;true;20;;;;;;;
            """;

        var templates = NutritionCatalogLoader.Parse(csv);

        Assert.AreEqual(327.0, templates[0].KcalPer100g);
        Assert.IsNull(templates[1].KcalPer100g);
    }

    [TestMethod]
    public void EmbeddedCatalog_GivesTheSourcedEnergyOfItsSourcedRows()
    {
        var all = NutritionCatalogLoader.Load();

        // Blueberries, raw: 57 kcal per 100 g (USDA FDC 171711), the stand-in for forest berries.
        Assert.AreEqual(57.0, all.Single(x => x.TemplateId == "forest_berries").KcalPer100g);
        Assert.AreEqual(327.0, all.Single(x => x.TemplateId == "plains_grain").KcalPer100g);
    }

    [TestMethod]
    public void Load_DiskOverride_TakesPrecedenceOverEmbedded()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"worldgen_test_nutrition_{Guid.NewGuid():N}.csv");
        File.WriteAllText(tempPath, """
            TemplateId;DisplayName;Biome;AffordanceType;Satisfaction;WeightGrams;RespawnMinutes;Pickable;CalorieGain;ProteinGain;IronGain;VitaminDGain;HydrationGain;HemeIronFraction;VitaminCMilligrams;KcalPer100g
            only_one;Only One;Any;Rest;0.25;0;0;false;;;;;;;;
            """);

        try
        {
            var catalog = NutritionCatalogLoader.Load(tempPath);
            Assert.AreEqual(1, catalog.Count);
            Assert.AreEqual("only_one", catalog[0].TemplateId);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }
}
