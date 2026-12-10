using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameHub.ModRuntime;

namespace GameHub.StardewLoader;

internal sealed class PluginsManifestFile
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("loader_version")]
    public string LoaderVersion { get; set; } = "1.0.0";

    [JsonPropertyName("plugins")]
    public List<PluginEntryDescriptor> Plugins { get; set; } = new();
}

internal sealed class PluginEntryDescriptor
{
    [JsonPropertyName("package_id")]
    public string PackageId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("entry")]
    public string Entry { get; set; } = "";

    [JsonPropertyName("directory")]
    public string Directory { get; set; } = "";

    [JsonPropertyName("config_file")]
    public string ConfigFile { get; set; } = "config.json";

    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
}

internal sealed class LoaderConfigFile
{
    [JsonPropertyName("sections")]
    public Dictionary<string, Dictionary<string, JsonElement>> Sections { get; set; } = new();

    [JsonPropertyName("mods")]
    public Dictionary<string, Dictionary<string, JsonElement>> Mods { get; set; } = new();
}

internal sealed class LoadedModRecord
{
    public GhModMetadata Metadata { get; init; } = null!;
    public Assembly Assembly { get; init; } = null!;
    public IGameHubMod Instance { get; init; } = null!;
    public ScopedGameHubEvents ScopedEvents { get; init; } = null!;
    public string EntryPath { get; init; } = "";
}
