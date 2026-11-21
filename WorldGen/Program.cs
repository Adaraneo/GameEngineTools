using System.Globalization;
using System.Reflection;
using GameEngineTools.World.Data;
using WorldGen;
using WorldGen.Generation;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Printed unconditionally, before arg parsing/errors too, as in TerraGen: a pasted bug report always names the build that produced it.
var toolVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
Console.WriteLine($"WorldGen {toolVersion ?? "(neznámá verze)"}");
// Keep console number formatting consistent with TerraGen's own fix — an ambient comma-decimal
// locale (e.g. Czech) would otherwise print values that don't round-trip through the
// InvariantCulture parsers this tool's own CLI args use.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var options = CliOptions.Parse(args);
if (options is null)
{
    CliOptions.PrintUsage();
    return 1;
}

if (!File.Exists(options.TerrainDbPath))
{
    Console.Error.WriteLine($"terrain.db nenalezena: {options.TerrainDbPath}");
    Console.Error.WriteLine("Spusť napřed terragen — worldgen umísťuje lokace jen na už vygenerovaný terén.");
    return 1;
}

using var terrainDb = new SqliteWorldDatabase(options.TerrainDbPath);
WorldDatabaseSeeder.InitializeTerrainDatabase(terrainDb);

var summaries = terrainDb.ListHeightmaps();
if (summaries.Count == 0)
{
    Console.Error.WriteLine($"V {options.TerrainDbPath} nejsou žádné vygenerované dlaždice.");
    Console.Error.WriteLine("Spusť napřed terragen — worldgen umísťuje lokace jen na už vygenerovaný terén.");
    return 1;
}

// Materializes each tile's graph-derived river data (Stage 4, docs/plans/river-network-graph-model.md)
// so RoadPathfinder's TerrainHeightmap.RiverOrder sees rivers even for a tile whose RiverMask column
// TileGenerator no longer writes — one DB read of the whole (sparse) graph, reused for every tile.
var riverReaches = terrainDb.LoadAllReaches();
var riverOxbows = terrainDb.LoadAllOxbows();
var tiles = summaries
    .Select(s => terrainDb.LoadHeightmap(s.Id))
    .Where(t => t is not null)
    .Select(t => RiverNetworkRasterizer.MaterializeOnto(riverReaches, riverOxbows, t!))
    .ToList();

Console.WriteLine($"Nalezeno {tiles.Count} dlaždic terénu v {options.TerrainDbPath}.");

var catalog = NutritionCatalogLoader.Load(options.NutritionCsvPath);
var catalogSource = options.NutritionCsvPath is not null && File.Exists(options.NutritionCsvPath)
    ? options.NutritionCsvPath
    : "vestavěný výchozí katalog";
Console.WriteLine($"Katalog jídla/pití/odpočinku: {catalog.Count} vzorů ({catalogSource}).");

// worldgen genuinely creates world.db when it doesn't exist yet — unlike TerraGen (which stays
// terrain-only), adding locations/connections/objects to a world.db is its entire purpose.
// The generated world lives in world.gen.db; world.db, the one hosts play in, is made from it at the end, so a reset can always return to what was generated.
// A world.db from before this split becomes the first world.gen.db (kept as it is, so generation still adds to what was there).
var genPath = WorldBaselineFiles.PathFor(options.WorldDbPath);
if (!File.Exists(genPath) && File.Exists(options.WorldDbPath))
{
    WorldBaselineFiles.Publish(options.WorldDbPath, genPath);
    Console.WriteLine($"Existující {options.WorldDbPath} převzat jako základ {genPath}.");
}

using var worldDb = new SqliteWorldDatabase(genPath);
WorldDatabaseSeeder.Initialize(worldDb);

var rng = options.Seed is { } seed ? new Random(seed) : new Random();

// Reads the SAME appsettings.World.json TerraGen reads for this planet, so the tectonic plate
// layout WorldGen samples for danger weighting is automatically the exact one the terrain being
// placed on was generated with — no matching CLI flags to keep in sync by hand across two tools.
var planet = WorldGen.PlanetSettings.Load(options.TerrainDbPath);
var tectonicPlateCount = options.TectonicPlateCount ?? planet.TectonicPlateCount;
if (tectonicPlateCount > 0)
    Console.WriteLine($"Tektonické desky: {tectonicPlateCount} (seed={planet.Seed}, poloměr={planet.PlanetRadiusMeters / 1000.0:0.0} km).");

// Measured from this run's OWN loaded terrain tiles (below sea level = ocean) rather than trusting
// planet.PlanetOceanFraction's config TARGET — TerraGen's noise only trends toward that target on
// average across seeds (docs/plans/planet-physics-driven-climate.md), so the actually-generated
// planet can differ meaningfully from it. Falls back to the config target when no tiles loaded.
var measuredOceanFraction = tiles.Count > 0
    ? tiles.SelectMany(t => t.Values).Count(v => v < 0f) / (double)tiles.Sum(t => t.Values.Length)
    : planet.PlanetOceanFraction;
Console.WriteLine($"Naměřený poměr oceán/pevnina: {measuredOceanFraction:0.00} (cíl z appsettings.World.json: {planet.PlanetOceanFraction:0.00}).");

// Per-hemisphere split (tile CENTER latitude decides the bucket) feeds the DOMINANT real driver of hemispheric asymmetry (Yang et al. 2025: land/ocean, not eccentricity) that Stage 4 originally left out.
var (northOceanFraction, southOceanFraction) = MeasureOceanFractionByHemisphere(tiles, planet.PlanetRadiusMeters, measuredOceanFraction);
if (Math.Abs(northOceanFraction - southOceanFraction) > 0.01)
    Console.WriteLine($"Oceán/pevnina podle polokoule: sever={northOceanFraction:0.00}, jih={southOceanFraction:0.00}.");

// Derived from the planet's own star/albedo/greenhouse/obliquity physics (docs/plans/planet-physics-driven-climate.md
// Stage 3/4) instead of the old hardcoded 27C/-25C — --equator-temp-c/--pole-temp-c override for manual tuning.
var (derivedEquatorC, derivedPoleC) = PlanetaryTemperatureModel.DeriveEquatorPoleTemperatures(planet, options.EpochKyr);
var equatorTemperatureC = options.EquatorTemperatureC ?? derivedEquatorC;
var poleTemperatureC = options.PoleTemperatureC ?? derivedPoleC;
Console.WriteLine($"Klima: rovník={equatorTemperatureC:0.0}°C, póly={poleTemperatureC:0.0}°C (epoch={options.EpochKyr:0} kyr).");

// Eccentricity/perihelion-timing hemispheric asymmetry (docs/plans/planet-physics-driven-climate.md
// Stage 4) -- 0 for both hemispheres unless the planet's OrbitEccentricity/PeriapsisPhase make one
// hemisphere's winter coincide with perihelion, so this is silent for every existing circular-orbit
// world.
var northPoleTemperatureC = poleTemperatureC + HemisphericAsymmetryModel.PoleOffsetC(planet, isNorthernHemisphere: true, northOceanFraction);
var southPoleTemperatureC = poleTemperatureC + HemisphericAsymmetryModel.PoleOffsetC(planet, isNorthernHemisphere: false, southOceanFraction);
if (Math.Abs(northPoleTemperatureC - southPoleTemperatureC) > 0.01)
    Console.WriteLine($"Hemisférická asymetrie: severní pól={northPoleTemperatureC:0.0}°C, jižní pól={southPoleTemperatureC:0.0}°C.");

var genOptions = new WorldContentGenerator.Options(
    Count: options.Count,
    Region: options.Region,
    MinDistanceMeters: options.MinDistanceMeters,
    ConnectionsPerLocation: options.ConnectionsPerLocation,
    MountainThresholdMeters: options.MountainThresholdMeters,
    CoastRadiusMeters: options.CoastRadiusMeters,
    TectonicPlateCount: tectonicPlateCount,
    TectonicSeed: planet.Seed,
    PlanetRadiusMeters: planet.PlanetRadiusMeters,
    EquatorTemperatureCelsius: equatorTemperatureC,
    PoleTemperatureCelsius: poleTemperatureC,
    NorthPoleTemperatureCelsius: northPoleTemperatureC,
    SouthPoleTemperatureCelsius: southPoleTemperatureC,
    HasRings: planet.HasRings,
    RingMeanOpticalDepth: planet.RingMeanOpticalDepth,
    RingShadowHalfWidthDeg: planet.PlanetObliquityDeg,
    // --koppen switches the Desert/Jungle/Savanna/Plains split to a real Koppen-Geiger classification
    // (Stage 7/8/9) instead of the ad hoc humidity+temperature thresholds -- off by default, existing
    // worlds/tests keep generating identically without it.
    Planet: options.Koppen ? planet : null,
    OceanFraction: measuredOceanFraction,
    NorthOceanFraction: northOceanFraction,
    SouthOceanFraction: southOceanFraction,
    // Reuses the planet's own seed (already read from the same appsettings.World.json TerraGen
    // reads) so the climate map is reproducible per-planet without a separate CLI flag — same
    // convention as TectonicSeed above.
    ClimateSeed: planet.Seed,
    GenerateHouses: options.GenerateHouses,
    GenerateSheds: options.GenerateHouses && options.GenerateSheds,
    GenerateCemetery: options.GenerateCemetery,
    GenerateProductionChain: options.GenerateProductionChain,
    GenerateWorkplaces: options.GenerateWorkplaces,
    FarmedPeople: options.FarmedPeople,
    Crops: WorldGen.PlanetSettings.LoadCrops(options.TerrainDbPath));

Console.WriteLine($"Generuji {options.Count} lokací v regionu '{options.Region}'...");

var result = WorldContentGenerator.Generate(worldDb, tiles, genOptions, rng, catalog);

WorldBaselineFiles.Publish(genPath, options.WorldDbPath);

Console.WriteLine($"Hotovo — {result.LocationsPlaced}/{options.Count} lokací, {result.ConnectionsCreated} spojení, " +
                   $"{result.ObjectsCreated} objektů uloženo do {genPath}; pracovní {options.WorldDbPath} z něj vytvořen znovu.");
if (result.CemeteryLocationId is not null)
    Console.WriteLine($"Hřbitov: {result.CemeteryLocationId}");
if (result.LocationsPlaced < options.Count)
    Console.WriteLine($"Poznámka: {options.Count - result.LocationsPlaced} lokací se nepodařilo umístit " +
                       "(nedostatek volné souše, nebo moc málo místa při zadaném --min-distance).");

return 0;

/// <summary>Ocean fraction measured separately for tiles centered north vs south of the equator — see docs/plans/planet-physics-driven-climate.md Stage 4's land/ocean hemispheric-asymmetry addendum.</summary>
static (double North, double South) MeasureOceanFractionByHemisphere(
    IReadOnlyList<TerrainHeightmap> tiles, double planetRadiusMeters, double fallback)
{
    long northLand = 0, northTotal = 0, southLand = 0, southTotal = 0;
    foreach (var tile in tiles)
    {
        var centerX = tile.OriginX + tile.Width * tile.CellSizeMeters / 2.0;
        var centerY = tile.OriginY + tile.Height * tile.CellSizeMeters / 2.0;
        var (latDeg, _) = PlanetGeometry.OffsetToLatLon(centerX, centerY, planetRadiusMeters);
        var landCells = tile.Values.Count(v => v >= 0f);
        if (latDeg >= 0.0) { northLand += landCells; northTotal += tile.Values.Length; }
        else { southLand += landCells; southTotal += tile.Values.Length; }
    }

    var north = northTotal > 0 ? 1.0 - northLand / (double)northTotal : fallback;
    var south = southTotal > 0 ? 1.0 - southLand / (double)southTotal : fallback;
    return (north, south);
}

/// <summary>Parsed and validated CLI arguments for one WorldGen run.</summary>
internal sealed class CliOptions
{
    public required string WorldDbPath { get; init; }
    public required string TerrainDbPath { get; init; }
    public required int Count { get; init; }
    public string Region { get; init; } = "Wilds";
    public double MinDistanceMeters { get; init; } = 150.0;
    public int ConnectionsPerLocation { get; init; } = 2;
    public double MountainThresholdMeters { get; init; } = 300.0;
    public double CoastRadiusMeters { get; init; } = 60.0;
    /// <summary><c>null</c> means "use the planet's own appsettings.World.json tectonic plate
    /// count" (whatever TerraGen was run with) — same override convention as TerraGen's own
    /// <c>--tectonic-plates</c>.</summary>
    public int? TectonicPlateCount { get; init; }
    /// <summary>Thousands of years from the config's own un-shifted obliquity/eccentricity/perihelion state — see PlanetaryTemperatureModel's Milankovitch term. 0 (default) disables it.</summary>
    public double EpochKyr { get; init; }
    /// <summary>Overrides the physically-derived equator temperature for this one run. Null (default) uses PlanetaryTemperatureModel's derived value.</summary>
    public double? EquatorTemperatureC { get; init; }
    /// <summary>Overrides the physically-derived pole temperature for this one run. Null (default) uses PlanetaryTemperatureModel's derived value.</summary>
    public double? PoleTemperatureC { get; init; }
    /// <summary>Off by default. Switches the Desert/Jungle/Savanna/Plains split to a real Koppen-Geiger classification (KoppenWiring, Stage 7) instead of the ad hoc humidity+temperature thresholds.</summary>
    public bool Koppen { get; init; }
    public int? Seed { get; init; }
    /// <summary>Disk override for the food/drink/rest catalog. Defaults to <c>.\Nutrition.csv</c>
    /// in the current directory when present, else <c>null</c> (embedded default catalog is used).</summary>
    public string? NutritionCsvPath { get; init; }
    /// <summary>Whether Village/Town settlements get Rest-type house sub-locations
    /// (<c>--no-houses</c> disables). On by default so a plain run is ready for a character
    /// simulation (e.g. GameSandbox) to assign homes from.</summary>
    public bool GenerateHouses { get; init; } = true;
    /// <summary>Whether every house gets a tool shed beside it (<c>--no-sheds</c> disables); needs houses.</summary>
    public bool GenerateSheds { get; init; } = true;
    /// <summary>Whether a single deterministic-id cemetery location is created
    /// (<c>--no-cemetery</c> disables).</summary>
    public bool GenerateCemetery { get; init; } = true;
    /// <summary>Whether every village and town gets two fields in rotation with a seed bin and a food store
    /// (<c>--no-production</c> disables).</summary>
    public bool GenerateProductionChain { get; init; } = true;
    /// <summary>Whether settlements and houses get workstations, benches, beds and tables (<c>--no-workplaces</c> disables).</summary>
    public bool GenerateWorkplaces { get; init; } = true;
    /// <summary>People each village and town farm feeds (<c>--farm-people N</c>); <c>null</c> means the settlement's capacity.</summary>
    public int? FarmedPeople { get; init; }

    public static void PrintUsage()
    {
        Console.WriteLine("""
            WorldGen — generátor lokací, spojení a affordances do world.db

            Použití (spouštěj přímo ve složce s databázemi, --world-db/--terrain-db se obvykle nezadávají):
              WorldGen --count <N>
                        [--world-db <cesta>, výchozí .\world.db v aktuální složce]
                        [--terrain-db <cesta>, výchozí .\terrain.db v aktuální složce]
                        [--region <název, výchozí "Wilds">]
                        [--min-distance <metry, výchozí 150>]
                        [--connections <počet nejbližších sousedů, výchozí 2>]
                        [--mountain-threshold <metry nadmořské výšky, výchozí 300>]
                        [--coast-radius <metry, výchozí 60>]
                        [--tectonic-plates <počet, výchozí = hodnota z appsettings.World.json>]
                        [--epoch-kyr <tisíce let od aktuálního stavu obliquity/excentricity, výchozí 0>]
                        [--equator-temp-c <°C, výchozí = odvozeno z fyziky planety>]
                        [--pole-temp-c <°C, výchozí = odvozeno z fyziky planety>]
                        [--koppen]
                        [--seed <celé číslo, výchozí náhodné>]
                        [--nutrition-csv <cesta>, výchozí .\Nutrition.csv v aktuální složce,
                                            jinak vestavěný výchozí katalog]
                        [--no-houses] [--no-sheds] [--no-cemetery] [--no-production] [--no-workplaces] [--farm-people N]

            Kromě samotných osad (ve výchozím nastavení) přidá ke každé vesnici/městu pár
            obytných Rest lokací ("domů"), jeden hřbitov na deterministickém id
            "<region>_cemetery" a řetězec pole→mlýn→pekárna u největší vygenerované osady —
            přesně to, co potřebuje simulace postav (např. GameSandbox) k přiřazení domovů,
            pohřbívání a potravinové ekonomiky bez ručně psaného obsahu. Kterýkoli z --no-*
            přepínačů daný krok vypne.

            Lokace umisťuje výhradně na pozice pokryté už vygenerovanými dlaždicemi v terrain.db
            (spusť napřed terragen) — nikdy negeneruje nový terén. --world-db se VYTVOŘÍ, pokud
            ještě neexistuje (na rozdíl od TerraGenu, který se world.db nikdy nedotýká).

            Každá lokace se klasifikuje podle výšky, sklonu a lehkého klimatického modelu (teplota
            ze zeměpisné šířky + nadmořské výšky, vlhkost z nezávislé šumové vrstvy — žádné
            sezónnosti/větru, viz WorldGen.Generation.ClimateModel). Rovníková/pólová teplota se
            teď odvozuje z fyziky planety (hvězda, albedo, skleníkový jev, obliquity — viz
            PlanetaryTemperatureModel a docs/plans/planet-physics-driven-climate.md), --equator-temp-c
            / --pole-temp-c ji jen přebijí pro tento běh. --koppen (vypnuto výchozí) nahradí
            Desert/Jungle/Savanna/Plains rozdělení skutečnou Köppen-Geigerovou klasifikací (Peel 2007)
            se sezónní teplotní amplitudou a škálováním srážek podle teploty planety (viz KoppenWiring,
            SeasonalTemperatureAmplitudeModel, PrecipitationScaleModel) — bez něj se použijí dnešní
            ad-hoc prahy beze změny. Mountain (nad
            --mountain-threshold) → Tundra (pod bodem mrazu) → Coastline (do --coast-radius od
            vody) → Desert/Jungle (horko+sucho/horko+vlhko) → Savanna/Plains (plochý terén, dle
            vlhkosti) → Forest (zbytek, svažitý terén). Dostane náhodně jednu ze tří úrovní
            osídlení — tábor/vesnice/město — váženou podle biomu (hory/poušť/tundra/džungle =
            většinou tábor, pobřeží/planiny/savana = častěji vesnice nebo město). Silniční síť je
            hierarchická, ne jen nejbližší soused: města mezi sebou tvoří minimální kostru (každé
            dosáhne na každé, nejmíň hran), každá vesnice se připojí k nejbližšímu městu a každý
            tábor k nejbližší vesnici nebo městu (podle toho, co je blíž) — navíc si každá lokace
            přidá pár lokálních spojení k nejbližším sousedům stejné úrovně. Vzdálenosti počítá
            RoadPathfinder (vyhýbá se prudkým svahům a — po `terragen --rivers` — i řekám).

            --tectonic-plates > 0 (čte se automaticky z appsettings.World.json, stejně jako v
            TerraGenu — přepínač jen přebíjí hodnotu pro tento běh) zvyšuje DangerLevel lokací
            blízko sbíhavých/rozbíhavých hranic desek.

            Jídlo/pití/odpočinek pro každou lokaci se vybírá z katalogu v Nutrition.csv podle
            biomu dané lokace (Forest/Mountain/Plains/Coastline/Any) — zkopíruj vestavěný soubor
            vedle databází a uprav/přidej řádky, žádná změna kódu není potřeba.
            """);
    }

    public static CliOptions? Parse(string[] args)
    {
        string? worldDbPath = null;
        string? terrainDbPath = null;
        int? count = null;
        var region = "Wilds";
        var minDistance = 150.0;
        var connections = 2;
        var mountainThreshold = 300.0;
        var coastRadius = 60.0;
        int? tectonicPlateCount = null;
        var epochKyr = 0.0;
        double? equatorTemperatureC = null;
        double? poleTemperatureC = null;
        var koppen = false;
        int? seed = null;
        string? nutritionCsvPath = null;
        var generateHouses = true;
        var generateSheds = true;
        var generateCemetery = true;
        var generateProductionChain = true;
        var generateWorkplaces = true;
        int? farmedPeople = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--world-db" when i + 1 < args.Length:
                    worldDbPath = args[++i];
                    break;
                case "--terrain-db" when i + 1 < args.Length:
                    terrainDbPath = args[++i];
                    break;
                case "--count" when i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c):
                    count = c;
                    break;
                case "--region" when i + 1 < args.Length:
                    region = args[++i];
                    break;
                case "--min-distance" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var md):
                    minDistance = md;
                    break;
                case "--connections" when i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var conn):
                    connections = conn;
                    break;
                case "--mountain-threshold" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var mt):
                    mountainThreshold = mt;
                    break;
                case "--coast-radius" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var cr):
                    coastRadius = cr;
                    break;
                case "--tectonic-plates" when i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tp):
                    tectonicPlateCount = tp;
                    break;
                case "--epoch-kyr" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var ek):
                    epochKyr = ek;
                    break;
                case "--equator-temp-c" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var eqt):
                    equatorTemperatureC = eqt;
                    break;
                case "--pole-temp-c" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var pt):
                    poleTemperatureC = pt;
                    break;
                case "--koppen":
                    koppen = true;
                    break;
                case "--seed" when i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s):
                    seed = s;
                    break;
                case "--nutrition-csv" when i + 1 < args.Length:
                    nutritionCsvPath = args[++i];
                    break;
                case "--farm-people" when i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var fp) && fp > 0:
                    farmedPeople = fp;
                    break;
                case "--no-houses":
                    generateHouses = false;
                    break;
                case "--no-sheds":
                    generateSheds = false;
                    break;
                case "--no-cemetery":
                    generateCemetery = false;
                    break;
                case "--no-production":
                    generateProductionChain = false;
                    break;
                case "--no-workplaces":
                    generateWorkplaces = false;
                    break;
                default:
                    Console.Error.WriteLine($"Neznámý nebo neúplný argument: {args[i]}");
                    return null;
            }
        }

        if (count is null)
        {
            Console.Error.WriteLine("Chybí povinný argument --count.");
            return null;
        }
        if (count <= 0)
        {
            Console.Error.WriteLine("--count musí být kladné.");
            return null;
        }
        if (minDistance < 0 || connections < 0)
        {
            Console.Error.WriteLine("--min-distance a --connections nesmí být záporné.");
            return null;
        }
        if (coastRadius < 0)
        {
            Console.Error.WriteLine("--coast-radius nesmí být záporné.");
            return null;
        }
        if (tectonicPlateCount < 0)
        {
            Console.Error.WriteLine("--tectonic-plates nesmí být záporné.");
            return null;
        }

        worldDbPath ??= Path.Combine(Directory.GetCurrentDirectory(), "world.db");
        terrainDbPath ??= Path.Combine(Directory.GetCurrentDirectory(), "terrain.db");
        // No --nutrition-csv given: fall back to a conventional Nutrition.csv in the current
        // directory if present, same disk-override spirit as appsettings.World.json's search —
        // NutritionCatalogLoader itself falls back further to the embedded default catalog.
        nutritionCsvPath ??= Path.Combine(Directory.GetCurrentDirectory(), "Nutrition.csv");

        return new CliOptions
        {
            WorldDbPath = worldDbPath,
            TerrainDbPath = terrainDbPath,
            Count = count.Value,
            Region = region,
            MinDistanceMeters = minDistance,
            ConnectionsPerLocation = connections,
            MountainThresholdMeters = mountainThreshold,
            CoastRadiusMeters = coastRadius,
            TectonicPlateCount = tectonicPlateCount,
            EpochKyr = epochKyr,
            EquatorTemperatureC = equatorTemperatureC,
            PoleTemperatureC = poleTemperatureC,
            Koppen = koppen,
            Seed = seed,
            NutritionCsvPath = nutritionCsvPath,
            GenerateHouses = generateHouses,
            GenerateSheds = generateSheds,
            GenerateCemetery = generateCemetery,
            GenerateProductionChain = generateProductionChain,
            FarmedPeople = farmedPeople,
            GenerateWorkplaces = generateWorkplaces,
        };
    }
}
