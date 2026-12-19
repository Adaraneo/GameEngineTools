// Program.cs
// Copyright (c) 50PSoftware

using System.Diagnostics;
using GameEngineTools;
using GameEngineTools.Dialogue.Hosting;
using GameEngineTools.World.Simulation;
using GameEngineTools.World.Utils.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WorldMonitor;
using WorldObserver.Simulation;

// Numbers are written the same way everywhere.
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
MonitorOptions options;
try
{
    options = MonitorOptions.Load(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

Console.WriteLine($"WorldMonitor: profile {options.ProfileName} — {options.Run.Characters} characters, {options.Run.Days} days, tick {options.Run.TickStepMinutes} min{(options.Seed is { } seed ? $", seed {seed}" : ", unseeded")}.");

// The engine reads its config and SourceFiles (and keeps world.db) under the working directory. Each run gets its own copy,
// so several monitors can run at the same time without touching each other's world.
var outputDir = Path.GetFullPath(options.OutputDir, AppContext.BaseDirectory);
string runDir;
try
{
    runDir = RunDirectory.Create(options.WorldDb, options.Barter, options.Planet, options.ConfigOverrides);
}
catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

// Logs go next to the report, outside the run directory (which is deleted).
var logsRoot = options.WriteLogs ? Path.Combine(outputDir, $"logs-{options.ProfileName}-{DateTime.Now:yyyyMMdd-HHmmss}-p{Environment.ProcessId}") : null;
Directory.SetCurrentDirectory(runDir);

var collector = new Collector(options.SampleEveryHours, options.Run.Days, options.Thresholds.HungerLevel, options.FarmPeriodDays);
var stopwatch = Stopwatch.StartNew();
var progress = new Progress(options.Run.Days, stopwatch);

try
{
await using (var runtime = await GameEngineToolsRuntime.StartAsync(
    consoleLogs: false,
    logsRoot: logsRoot,
    writeJsonLines: logsRoot is not null,
    writeTextLogs: false,
    configureServices: static s => s.AddLexicalAcquisition()))
{
    var jobs = options.Run.Occupations?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var world = WorldBootstrap.Build(
        runtime, Math.Max(1, options.Run.Characters), options.Run.Couples, options.Seed, options.Run.SubstepMinutes,
        jobs, options.Run.ToolShare ?? GameEngineTools.World.Work.ToolOwnership.DefaultPersonalShare);
    if (options.Run.ForcePregnancy)
    {
        var forced = ForcedPregnancies.Apply(world.Characters, options.Run.Couples, world.Clock.Now.Date);
        Console.WriteLine($"Forced pregnancies: {forced} (day 270 of 280).");
    }

    var objects = runtime.Services.GetRequiredService<GameEngineTools.World.Objects.IWorldObjectProvider>();
    collector.FarmSampler = () => objects.GetAllObjects();
    collector.ToolStats = () => world.Orchestrator.ToolLoans;
    collector.LocationOf = id => world.Locations.GetLocation(id);
    collector.ToddlerCare = () => world.Orchestrator.ToddlerCare;

    var worldConfig = options.Run.Seasons
        ? GameEngineTools.Config.WorldSettings.Load(Path.Combine(runDir, "appsettings.World.json"))
        : null;

    // Captured by OnTick; assigned right after the options are built (before RunAsync).
    SimulationScene scene = null!;
    var names = new Dictionary<GameEngineTools.Characters.Core.HumanId, GameEngineTools.Narrative.NarrativeCharacterInfo>();
    var sceneOptions = new SimulationSceneOptions
    {
        AstroConfig = worldConfig?.GetSection("World:Astro").Get<GameEngineTools.World.Core.Astro.AstroConfig>(),
        UniverseConfig = worldConfig?.GetSection("World:Universe").Get<GameEngineTools.World.Core.Astro.UniverseConfig>(),
        Characters = world.Characters,
        LocationService = world.Locations,
        SimulationDays = options.Run.Days,
        TickStep = WTimeSpan.FromMinutes(Math.Max(1, options.Run.TickStepMinutes)),
        InternalSubstep = WTimeSpan.FromMinutes(Math.Max(1, options.Run.SubstepMinutes)),
        DefaultCharacterLod = options.Lod,
        ObjectSnapshotCache = world.ObjectCache,
        WriteBuffer = world.WriteBuffer,
        RespawnScheduler = world.Respawn,
        CropGrowth = runtime.Services.GetService<GameEngineTools.World.Objects.Crops.CropGrowthService>(),
        Weather = runtime.Services.GetService<Microsoft.Extensions.Options.IOptions<GameEngineTools.World.Weather.WeatherConfig>>()?.Value,
        WeatherSeed = options.Seed ?? 0,
        OnTick = (now, characters) =>
        {
            world.Orchestrator.OnTick(now, characters);
            if (options.Run.Births)
            {
                collector.NewbornsThisTick = WorldBirths.Introduce(now, characters, runtime.Services, world, scene, names);
            }

            collector.Record(now, characters);
            progress.Update(collector.WorldDays, collector.Samples.Count > 0 ? collector.Samples[^1].Stress.Average() : null, collector.Ticks);
        },
    };

    Console.WriteLine(sceneOptions.Weather is { Enabled: true } && sceneOptions.AstroConfig is not null ? "Weather: on" : "Weather: off");
    if (sceneOptions.AstroConfig is { } astro)
        Console.WriteLine(sceneOptions.UniverseConfig is { } uni ? $"Climate: planet physics, greenhouse warming {uni.PlanetGreenhouseWarmingK:F1} K." : $"Climate: base {astro.BaseTemperatureCelsius:F1} C, seasonal amplitude {astro.SeasonalAmplitudeCelsius:F1} C.");
    scene = new SimulationScene(world.Clock, sceneOptions, world.Lod);
    scene.RunAsync().GetAwaiter().GetResult();
}
}
finally
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    RunDirectory.TryDelete(runDir);
}

stopwatch.Stop();
progress.Finish();

var checks = Report.Evaluate(options.Thresholds, collector);
var markdown = Report.Build(options, collector, stopwatch.Elapsed, checks);

Directory.CreateDirectory(outputDir);
var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}-p{Environment.ProcessId}";
var reportPath = Path.Combine(outputDir, $"report-{options.ProfileName}-{stamp}.md");
File.WriteAllText(reportPath, markdown);
File.WriteAllText(Path.Combine(outputDir, $"samples-{options.ProfileName}-{stamp}.csv"), Report.BuildCsv(collector));
File.WriteAllText(Path.Combine(outputDir, $"personality-{options.ProfileName}-{stamp}.csv"), PersonalityReport.BuildCsv(collector));

Console.WriteLine();
Console.WriteLine(markdown);
Console.WriteLine($"Report written to {reportPath}");

return checks.Any(c => !c.Passed) ? 2 : 0;
