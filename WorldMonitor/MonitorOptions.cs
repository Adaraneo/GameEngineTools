// MonitorOptions.cs
// Copyright (c) 50PSoftware

namespace WorldMonitor
{
    using GameEngineTools.Characters.Hosting;
    using Microsoft.Extensions.Configuration;

    /// <summary>One named speed/size preset of a run.</summary>
    public sealed record RunProfile(int Characters = 6, int Days = 5, int TickStepMinutes = 64, int SubstepMinutes = 15, int Couples = 0, bool Seasons = false, int? Seed = null, string? WorldDb = null, bool Barter = false, string? CharacterLod = null, string? Planet = null, string? Occupations = null, double? ToolShare = null, bool Births = false, bool ForcePregnancy = false);

    /// <summary>Pass/fail limits; a missing value means the check is not made.</summary>
    public sealed record Thresholds(double? MaxMedianStress = null, double? MinSleepWithPrivacyPercent = null, int? MaxDeaths = null, int? MaxEarlyDeaths = null, double EarlyDeathDays = 10, double? MaxChronicStressPercent = null, double ChronicStressLevel = 80, double HungerLevel = 80);

    /// <summary>The <c>WorldMonitor</c> section of appsettings.json, with command-line overrides applied.</summary>
    public sealed record MonitorOptions(string ProfileName, RunProfile Run, double SampleEveryHours, string OutputDir, Thresholds Thresholds, string? WorldDb = null, bool Barter = false, int? Seed = null, int FarmPeriodDays = 30, CognitiveResolutionLevel Lod = CognitiveResolutionLevel.Nearby, string? Planet = null, IReadOnlyList<string>? ConfigOverrides = null, bool WriteLogs = false)
    {
        /// <summary>Reads appsettings.json; <c>--profile X</c>, <c>--days N</c>, <c>--characters N</c>, <c>--tick N</c>, <c>--substep N</c>, <c>--out DIR</c>, <c>--world-db FILE</c>, <c>--barter true</c>, <c>--seasons true</c>, <c>--births true</c> (children born in the run join the world; default off, a newborn is not fed yet), <c>--force-pregnancy true</c> (every woman of a couple starts at day 270 of her term, to test births in a short run), <c>--seed N</c>, <c>--lod Player|Nearby|Background</c>, <c>--planet Name</c>, <c>--occupations a,b,c</c> (the jobs given round-robin; default the city list), <c>--tool-share X</c> (share of the tools that become personal, 0 to 1; default a third), <c>--logs true</c> (write the engine's JSONL logs into the output folder for LogReader; default off), <c>--set Section:Key=value</c> (repeatable) override it; each is also a profile key (or a WorldMonitor key for WorldDb, Barter, Seed, CharacterLod, FarmPeriodDays, Planet, ConfigOverrides, WriteLogs).</summary>
        public static MonitorOptions Load(string[] args)
        {
            var overrides = ParseArgs(args);
            var config = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                .Build();
            var section = config.GetSection("WorldMonitor");

            var profileName = overrides.GetValueOrDefault("profile") ?? section["Profile"] ?? "Quick";
            var profileSection = section.GetSection("Profiles").GetSection(profileName);
            if (!profileSection.Exists())
                throw new InvalidOperationException($"Profile '{profileName}' is not defined under WorldMonitor:Profiles in appsettings.json.");

            var profile = profileSection.Get<RunProfile>() ?? new RunProfile();
            profile = profile with
            {
                Characters = IntOverride(overrides, "characters", profile.Characters),
                Days = IntOverride(overrides, "days", profile.Days),
                TickStepMinutes = IntOverride(overrides, "tick", profile.TickStepMinutes),
                SubstepMinutes = IntOverride(overrides, "substep", profile.SubstepMinutes),
                Couples = IntOverride(overrides, "couples", profile.Couples),
                Seasons = overrides.TryGetValue("seasons", out var seasonsText) ? seasonsText is "true" or "1" : profile.Seasons,
                Births = overrides.TryGetValue("births", out var birthsText) ? birthsText is "true" or "1" : profile.Births,
                ForcePregnancy = overrides.TryGetValue("force-pregnancy", out var forceText) ? forceText is "true" or "1" : profile.ForcePregnancy,
                Occupations = overrides.GetValueOrDefault("occupations") ?? profile.Occupations,
                ToolShare = overrides.TryGetValue("tool-share", out var shareText) && double.TryParse(shareText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var shareValue) ? shareValue : profile.ToolShare,
            };

            // A command-line value wins over the profile, the profile over the WorldMonitor section.
            var worldDb = overrides.GetValueOrDefault("world-db") ?? profile.WorldDb ?? section["WorldDb"];
            var barter = overrides.TryGetValue("barter", out var barterText) ? barterText is "true" or "1" : profile.Barter || section.GetValue("Barter", false);
            var seed = overrides.TryGetValue("seed", out var seedText) && int.TryParse(seedText, out var seedValue) ? seedValue : profile.Seed ?? section.GetValue<int?>("Seed");
            var lodText = overrides.GetValueOrDefault("lod") ?? profile.CharacterLod ?? section["CharacterLod"] ?? nameof(CognitiveResolutionLevel.Nearby);
            if (!Enum.TryParse<CognitiveResolutionLevel>(lodText, ignoreCase: true, out var lod))
                throw new InvalidOperationException($"CharacterLod '{lodText}' is not one of {string.Join(", ", Enum.GetNames<CognitiveResolutionLevel>())}.");
            var planet = overrides.GetValueOrDefault("planet") ?? profile.Planet ?? section["Planet"];
            var configOverrides = (section.GetSection("ConfigOverrides").Get<string[]>() ?? Array.Empty<string>()).Concat(SetArgs(args)).ToList();
            var writeLogs = overrides.TryGetValue("logs", out var logsText) ? logsText is "true" or "1" : section.GetValue("WriteLogs", false);
            var farmPeriodDays = section.GetValue("FarmPeriodDays", 30);
            if (farmPeriodDays < 1)
                throw new InvalidOperationException("FarmPeriodDays must be positive.");

            var sampleEveryHours = section.GetValue("SampleEveryHours", 6.0);
            if (sampleEveryHours <= 0 || profile.Days < 1 || profile.Characters < 1 || profile.TickStepMinutes < 1 || profile.SubstepMinutes < 1)
                throw new InvalidOperationException("SampleEveryHours, Days, Characters, TickStepMinutes and SubstepMinutes must all be positive.");

            return new MonitorOptions(
                profileName,
                profile,
                sampleEveryHours,
                overrides.GetValueOrDefault("out") ?? section["OutputDir"] ?? "reports",
                section.GetSection("Thresholds").Get<Thresholds>() ?? new Thresholds(),
                worldDb,
                barter,
                seed,
                farmPeriodDays,
                lod,
                string.IsNullOrWhiteSpace(planet) ? null : planet,
                configOverrides,
                writeLogs);
        }

        private static int IntOverride(Dictionary<string, string> overrides, string key, int fallback)
            => overrides.TryGetValue(key, out var text) && int.TryParse(text, out var value) ? value : fallback;

        // Every "--set Key=value" on the command line, in order.
        private static IEnumerable<string> SetArgs(string[] args)
            => Enumerable.Range(0, Math.Max(0, args.Length - 1)).Where(i => string.Equals(args[i], "--set", StringComparison.OrdinalIgnoreCase)).Select(i => args[i + 1]);

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i + 1 < args.Length; i++)
            {
                if (args[i].StartsWith("--", StringComparison.Ordinal))
                    result[args[i][2..]] = args[i + 1];
            }

            return result;
        }
    }
}
