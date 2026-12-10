using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using GameHub.ModRuntime;
using HarmonyLib;
using StardewValley;

namespace GameHub.StardewLoader;

internal static class LoaderBootstrap
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static GameHubEventBus Events { get; } = new();
    public static GameHubInputService Input { get; } = new();
    public static GameHubModRegistryStore Registry { get; } = new();
    public static GameHubConsoleService ConsoleService { get; } = new();
    public static GameHubReflectionService ReflectionService { get; } = new();
    public static LoaderConfigFile LoaderConfig { get; private set; } = new();

    private static readonly List<LoadedModRecord> LoadedMods = new();
    public static int ActiveModCount => LoadedMods.Count;

    public static int Run(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        string modsRoot = Path.Combine(baseDir, "GameHubMods");

        Assembly sdvAsm = typeof(Game1).Assembly;
        LoaderLogger.Write("INFO", "Loader", $"Target Stardew assembly: {sdvAsm.FullName}");

        ConsoleService.RegisterCommand("mods", "Lists all loaded GameHub mods.", (_, _) =>
        {
            LoaderLogger.Write("INFO", "Console", $"Loaded GameHub mods ({LoadedMods.Count}):");
            foreach (var rec in LoadedMods)
                LoaderLogger.Write("INFO", "Console", $"  [{rec.Metadata.LoadOrder}] {rec.Metadata.PackageId} v{rec.Metadata.Version} ({rec.Metadata.Name})");
        });

        // 1. Load GameHubMods/gamehub_config.json if present
        LoadStructuredConfig(Path.Combine(modsRoot, "gamehub_config.json"));

        // 2. Install Harmony patches before StardewValley.Program.Main starts
        var harmony = new Harmony("com.gamehub.stardew.loader");
        StardewHarmonyPatches.Install(harmony);

        // 3. Discover and load all GameHub managed mods (*.ghmod.dll)
        List<PluginEntryDescriptor> descriptors = DiscoverPlugins(baseDir, modsRoot);
        LoaderLogger.Write("INFO", "Loader", $"Discovered {descriptors.Count} plugin descriptor(s).");

        foreach (var desc in descriptors.Where(d => d.Enabled).OrderBy(d => d.Order))
        {
            LoadSingleMod(baseDir, desc);
        }

        LoaderLogger.Write("INFO", "Loader", $"Initialized {LoadedMods.Count} GameHub mod(s). Handing off to StardewValley.Program.Main...");
        LoaderLogger.Flush();

        try
        {
            StardewValley.Program.Main(args);
            return 0;
        }
        finally
        {
            ShutdownAllMods();
        }
    }

    private static void LoadStructuredConfig(string configPath)
    {
        if (!File.Exists(configPath)) return;
        try
        {
            string json = File.ReadAllText(configPath);
            LoaderConfig = JsonSerializer.Deserialize<LoaderConfigFile>(json, JsonOptions) ?? new LoaderConfigFile();
            LoaderLogger.Write("INFO", "Loader",
                $"Loaded gamehub_config.json ({LoaderConfig.Sections.Count} section(s), {LoaderConfig.Mods.Count} mod override(s)).");
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("WARN", "Loader", $"Failed to parse {configPath}: {ex.Message}");
        }
    }

    private static List<PluginEntryDescriptor> DiscoverPlugins(string baseDir, string modsRoot)
    {
        string manifestPath = Path.Combine(modsRoot, "gamehub_plugins.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                string json = File.ReadAllText(manifestPath);
                var parsed = JsonSerializer.Deserialize<PluginsManifestFile>(json, JsonOptions);
                if (parsed?.Plugins != null)
                {
                    LoaderLogger.Write("INFO", "Loader", $"Loaded plugin manifest: {manifestPath} ({parsed.Plugins.Count} entries)");
                    return parsed.Plugins;
                }
            }
            catch (Exception ex)
            {
                LoaderLogger.Write("ERROR", "Loader", $"Failed to parse {manifestPath}: {ex}");
            }
        }

        // Fallback directory scan: GameHubMods/*/*.ghmod.dll
        var fallback = new List<PluginEntryDescriptor>();
        if (!Directory.Exists(modsRoot))
            return fallback;

        int order = 0;
        foreach (string modDir in Directory.GetDirectories(modsRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string pkgId = Path.GetFileName(modDir);
            foreach (string dll in Directory.GetFiles(modDir, "*.ghmod.dll", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                fallback.Add(new PluginEntryDescriptor
                {
                    PackageId = pkgId,
                    Name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(dll)),
                    Version = "1.0.0",
                    Entry = Path.GetRelativePath(baseDir, dll).Replace('\\', '/'),
                    Directory = Path.GetRelativePath(baseDir, modDir).Replace('\\', '/'),
                    ConfigFile = "config.json",
                    Order = order++,
                    Enabled = true
                });
            }
        }

        return fallback;
    }

    private static void LoadSingleMod(string baseDir, PluginEntryDescriptor desc)
    {
        string entryFull = Path.GetFullPath(Path.Combine(baseDir, desc.Entry.Replace('/', Path.DirectorySeparatorChar)));
        string modDirFull = !string.IsNullOrWhiteSpace(desc.Directory)
            ? Path.GetFullPath(Path.Combine(baseDir, desc.Directory.Replace('/', Path.DirectorySeparatorChar)))
            : (Path.GetDirectoryName(entryFull) ?? baseDir);

        Program.RegisterModDirectory(modDirFull);

        if (!File.Exists(entryFull))
        {
            LoaderLogger.Write("ERROR", desc.PackageId, $"Mod entry DLL missing: {entryFull}");
            return;
        }

        try
        {
            var sw = Stopwatch.StartNew();
            Assembly asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(entryFull);

            // Safety audit: reject any assembly trying to pull in SMAPI
            foreach (var r in asm.GetReferencedAssemblies())
            {
                if (r.Name != null && (r.Name.Contains("StardewModdingAPI", StringComparison.OrdinalIgnoreCase)
                                    || r.Name.Contains("SMAPI", StringComparison.OrdinalIgnoreCase)))
                {
                    LoaderLogger.Write("ERROR", desc.PackageId,
                        $"Refusing to load '{entryFull}': illegal SMAPI reference '{r.FullName}'. GameHub Stardew mods must target GameHub.ModRuntime only.");
                    return;
                }
            }

            Type[] modTypes;
            try
            {
                modTypes = asm.GetTypes()
                    .Where(t => t.IsPublic && !t.IsAbstract && !t.IsInterface && typeof(IGameHubMod).IsAssignableFrom(t))
                    .ToArray();
            }
            catch (ReflectionTypeLoadException rtle)
            {
                LoaderLogger.Write("WARN", desc.PackageId,
                    $"Partial type load in {Path.GetFileName(entryFull)}: {string.Join("; ", rtle.LoaderExceptions.Where(e => e != null).Select(e => e!.Message))}");
                modTypes = rtle.Types
                    .Where(t => t != null && t.IsPublic && !t.IsAbstract && !t.IsInterface && typeof(IGameHubMod).IsAssignableFrom(t))
                    .Cast<Type>()
                    .ToArray();
            }

            if (modTypes.Length == 0)
            {
                LoaderLogger.Write("WARN", desc.PackageId, $"No public IGameHubMod implementation found in '{entryFull}'.");
                return;
            }

            string resolvedName = !string.IsNullOrWhiteSpace(desc.Name)
                ? desc.Name
                : asm.GetCustomAttribute<AssemblyTitleAttribute>()?.Title ?? desc.PackageId;

            string resolvedVersion = !string.IsNullOrWhiteSpace(desc.Version)
                ? desc.Version
                : asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? asm.GetName().Version?.ToString(3)
                    ?? "1.0.0";

            var metadata = new GhModMetadata
            {
                PackageId = desc.PackageId,
                Name = resolvedName,
                Version = resolvedVersion,
                Directory = modDirFull,
                LoadOrder = desc.Order
            };

            Registry.AddMod(metadata);

            foreach (Type modType in modTypes)
            {
                if (Activator.CreateInstance(modType) is not IGameHubMod instance)
                {
                    LoaderLogger.Write("ERROR", desc.PackageId, $"Could not instantiate {modType.FullName}");
                    continue;
                }

                ScopedGameHubEvents scopedEvents = Events.CreateScope(desc.PackageId);
                var host = new GameHubHost(
                    metadata,
                    desc.ConfigFile,
                    scopedEvents,
                    Input,
                    Registry,
                    ConsoleService,
                    ReflectionService);

                instance.Initialize(host);

                LoadedMods.Add(new LoadedModRecord
                {
                    Metadata = metadata,
                    Assembly = asm,
                    Instance = instance,
                    ScopedEvents = scopedEvents,
                    EntryPath = entryFull
                });

                LoaderLogger.Write("INFO", desc.PackageId,
                    $"Loaded & initialized '{metadata.Name}' v{metadata.Version} ({modType.FullName}) in {sw.ElapsedMilliseconds} ms.");
            }
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", desc.PackageId, $"Failed to load/initialize '{entryFull}': {ex}");
        }
    }

    private static void ShutdownAllMods()
    {
        for (int i = LoadedMods.Count - 1; i >= 0; i--)
        {
            var rec = LoadedMods[i];
            try
            {
                rec.Instance.Shutdown();
                rec.ScopedEvents.UnsubscribeAll();
                LoaderLogger.Write("INFO", rec.Metadata.PackageId, "Shutdown complete.");
            }
            catch (Exception ex)
            {
                LoaderLogger.Write("ERROR", rec.Metadata.PackageId, $"Exception during Shutdown(): {ex}");
            }
        }
    }
}
