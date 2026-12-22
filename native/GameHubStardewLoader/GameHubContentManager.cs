using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameHub.ModRuntime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace GameHub.StardewLoader;

internal sealed class GameHubContentManager : LocalizedContentManager
{
    private static readonly object RegistryLock = new();
    private static readonly List<WeakReference<GameHubContentManager>> ActiveManagers = new();
    private static readonly PropertyInfo? LoadedAssetsProp =
        typeof(ContentManager).GetProperty("LoadedAssets", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    [ThreadStatic]
    private static HashSet<string>? _inProgressAssets;

    private readonly GameHubEventBus _events;
    private readonly HashSet<string> _processedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _cacheKeyToNormalized = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _localLock = new();

    public GameHubContentManager(
        IServiceProvider serviceProvider,
        string rootDirectory,
        CultureInfo currentCulture,
        GameHubEventBus events)
        : base(serviceProvider, rootDirectory, currentCulture)
    {
        _events = events;
        TrackInstance(this);
    }

    public GameHubContentManager(
        IServiceProvider serviceProvider,
        string rootDirectory,
        GameHubEventBus events)
        : base(serviceProvider, rootDirectory)
    {
        _events = events;
        TrackInstance(this);
    }

    private static void TrackInstance(GameHubContentManager manager)
    {
        lock (RegistryLock)
        {
            ActiveManagers.RemoveAll(wr => !wr.TryGetTarget(out _));
            ActiveManagers.Add(new WeakReference<GameHubContentManager>(manager));
        }
    }

    public override LocalizedContentManager CreateTemporary()
    {
        return new GameHubContentManager(ServiceProvider, RootDirectory, CurrentCulture, _events);
    }

    public override bool DoesAssetExist<T>(string assetName)
    {
        if (string.IsNullOrWhiteSpace(assetName))
            return false;

        if (base.DoesAssetExist<T>(assetName))
            return true;

        if (!_events.HasAssetRequestedSubscribers)
            return false;

        try
        {
            var probe = new GhAssetRequestedEventArgs
            {
                AssetName = GhAssetRequestedEventArgs.Normalize(assetName),
                DataType = typeof(T)
            };
            _events.RaiseAssetRequested(probe);
            return probe.Loader != null;
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("WARN", "Content", $"DoesAssetExist<{typeof(T).Name}>({assetName}) probe failed: {ex.Message}");
            return false;
        }
    }

    public override T LoadImpl<T>(string baseAssetName, string localizedAssetName, LanguageCode languageCode)
    {
        string normalized = GhAssetRequestedEventArgs.Normalize(baseAssetName);
        var loadedDict = LoadedAssets;

        // Fast path: already loaded and processed by GameHub mods.
        lock (_localLock)
        {
            if (_processedKeys.Contains(localizedAssetName)
                && loadedDict.TryGetValue(localizedAssetName, out object? cached)
                && cached is T typedCached)
            {
                return typedCached;
            }
        }

        // Prevent re-entrant recursion on the exact same asset.
        _inProgressAssets ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!_inProgressAssets.Add(normalized))
        {
            return base.LoadImpl<T>(baseAssetName, localizedAssetName, languageCode);
        }

        try
        {
            GhAssetRequestedEventArgs? args = null;
            if (_events.HasAssetRequestedSubscribers)
            {
                args = new GhAssetRequestedEventArgs
                {
                    AssetName = normalized,
                    DataType = typeof(T)
                };
                _events.RaiseAssetRequested(args);
            }

            T asset;
            bool loadedFromMod = false;

            if (args?.Loader != null)
            {
                object raw = args.Loader();
                if (raw is T typed)
                {
                    asset = typed;
                    loadedFromMod = true;
                }
                else
                {
                    LoaderLogger.Write("WARN", "Content",
                        $"AssetRequested loader for '{normalized}' returned {raw?.GetType().FullName ?? "null"} instead of {typeof(T).FullName}; falling back to vanilla.");
                    asset = base.LoadImpl<T>(baseAssetName, localizedAssetName, languageCode);
                }
            }
            else
            {
                asset = base.LoadImpl<T>(baseAssetName, localizedAssetName, languageCode);
            }

            if (args != null && args.Editors.Count > 0 && asset != null)
            {
                var ordered = args.Editors
                    .OrderBy(e => (int)e.Priority)
                    .ToList();

                foreach (var (editor, _) in ordered)
                {
                    try
                    {
                        editor(asset);
                    }
                    catch (Exception ex)
                    {
                        LoaderLogger.Write("ERROR", "Content",
                            $"AssetRequested editor failed for '{normalized}' ({typeof(T).Name}): {ex}");
                    }
                }
            }

            lock (_localLock)
            {
                if (loadedFromMod || !loadedDict.ContainsKey(localizedAssetName))
                {
                    loadedDict[localizedAssetName] = asset!;
                }
                _processedKeys.Add(localizedAssetName);
                _cacheKeyToNormalized[localizedAssetName] = normalized;
            }

            return asset;
        }
        finally
        {
            _inProgressAssets.Remove(normalized);
        }
    }

    public int InvalidateMatching(Func<string, bool> predicate)
    {
        int removed = 0;
        var loadedDict = LoadedAssets;

        lock (_localLock)
        {
            var keysToRemove = new List<string>();
            foreach (string key in loadedDict.Keys)
            {
                string norm = _cacheKeyToNormalized.TryGetValue(key, out string? mapped)
                    ? mapped
                    : StripLocaleSuffix(GhAssetRequestedEventArgs.Normalize(key));

                if (predicate(norm) || predicate(GhAssetRequestedEventArgs.Normalize(key)))
                    keysToRemove.Add(key);
            }

            foreach (string key in keysToRemove)
            {
                loadedDict.Remove(key);
                _processedKeys.Remove(key);
                _cacheKeyToNormalized.Remove(key);
                removed++;
            }
        }

        return removed;
    }

    public static int InvalidateAllManagers(Func<string, bool> predicate)
    {
        int total = 0;
        var visited = new HashSet<ContentManager>();

        lock (RegistryLock)
        {
            ActiveManagers.RemoveAll(wr => !wr.TryGetTarget(out _));
            foreach (var wr in ActiveManagers)
            {
                if (wr.TryGetTarget(out var mgr) && visited.Add(mgr))
                    total += mgr.InvalidateMatching(predicate);
            }
        }

        // Also check Game1.content and Game1.game1.xTileContent in case any vanilla ContentManager exists.
        total += InvalidateRawContentManager(Game1.content, visited, predicate);
        if (Game1.game1 != null)
            total += InvalidateRawContentManager(Game1.game1.xTileContent, visited, predicate);

        return total;
    }

    private static int InvalidateRawContentManager(ContentManager? manager, HashSet<ContentManager> visited, Func<string, bool> predicate)
    {
        if (manager == null || !visited.Add(manager))
            return 0;

        if (manager is GameHubContentManager gh)
            return gh.InvalidateMatching(predicate);

        try
        {
            if (LoadedAssetsProp?.GetValue(manager) is Dictionary<string, object> dict)
            {
                var toRemove = dict.Keys
                    .Where(k => predicate(StripLocaleSuffix(GhAssetRequestedEventArgs.Normalize(k)))
                             || predicate(GhAssetRequestedEventArgs.Normalize(k)))
                    .ToList();
                foreach (string k in toRemove)
                    dict.Remove(k);
                return toRemove.Count;
            }
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("WARN", "Content", $"InvalidateRawContentManager failed: {ex.Message}");
        }

        return 0;
    }

    internal static string StripLocaleSuffix(string normalizedKey)
    {
        // Stardew localized asset names end with e.g. ".zh-CN", ".de-DE", ".ja-JP", ".pt-BR", ".es-ES", ".ru-RU", etc.
        int dot = normalizedKey.LastIndexOf('.');
        if (dot > 0 && dot >= normalizedKey.Length - 6)
        {
            string suffix = normalizedKey.Substring(dot + 1);
            if (suffix.Contains('-'))
                return normalizedKey.Substring(0, dot);
        }
        return normalizedKey;
    }
}

internal sealed class GameHubContentService : IGameHubContent
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _modDirectory;
    private readonly string _modId;

    public GameHubContentService(string modDirectory, string modId)
    {
        _modDirectory = modDirectory;
        _modId = modId;
    }

    public string GetModAssetPath(string relativePath)
    {
        string cleaned = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        string direct = Path.GetFullPath(Path.Combine(_modDirectory, cleaned));
        if (File.Exists(direct) || Directory.Exists(direct))
            return direct;

        string underAssets = Path.GetFullPath(Path.Combine(_modDirectory, "assets", cleaned));
        if (File.Exists(underAssets) || Directory.Exists(underAssets))
            return underAssets;

        return direct;
    }

    public T LoadModAsset<T>(string relativePath) where T : notnull
    {
        string fullPath = GetModAssetPath(relativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Mod '{_modId}' asset not found: '{relativePath}' (resolved: '{fullPath}')", fullPath);

        Type targetType = typeof(T);
        string ext = Path.GetExtension(fullPath).ToLowerInvariant();

        if (targetType == typeof(Texture2D))
        {
            GraphicsDevice gd = Game1.graphics?.GraphicsDevice
                ?? throw new InvalidOperationException("GraphicsDevice is not initialized yet; load textures after GameLaunched.");
            using var fs = File.OpenRead(fullPath);
            Texture2D tex = Texture2D.FromStream(gd, fs);
            PremultiplyAlpha(tex);
            return (T)(object)tex;
        }

        if (targetType == typeof(string))
        {
            return (T)(object)File.ReadAllText(fullPath);
        }

        if (targetType == typeof(byte[]))
        {
            return (T)(object)File.ReadAllBytes(fullPath);
        }

        if (ext == ".json")
        {
            string json = File.ReadAllText(fullPath);
            T? deserialized = JsonSerializer.Deserialize<T>(json, JsonOptions);
            if (deserialized == null)
                throw new InvalidDataException($"Deserializing JSON mod asset '{fullPath}' as {targetType.FullName} returned null.");
            return deserialized;
        }

        if (ext == ".xnb")
        {
            string dir = Path.GetDirectoryName(fullPath) ?? _modDirectory;
            string assetNoExt = Path.GetFileNameWithoutExtension(fullPath);
            using var temp = new LocalizedContentManager(Game1.content.ServiceProvider, dir, Game1.content.CurrentCulture);
            return temp.Load<T>(assetNoExt);
        }

        throw new NotSupportedException($"LoadModAsset<{targetType.FullName}> does not support extension '{ext}' for '{relativePath}'.");
    }

    public T LoadGameAsset<T>(string assetName) where T : notnull
    {
        if (Game1.content == null)
            throw new InvalidOperationException("Game1.content is not initialized yet.");
        return Game1.content.Load<T>(assetName);
    }

    public bool InvalidateCache(string assetName)
    {
        string target = GhAssetRequestedEventArgs.Normalize(assetName);
        return GameHubContentManager.InvalidateAllManagers(
            k => string.Equals(k, target, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    public int InvalidateCache(Func<string, bool> predicate)
    {
        if (predicate == null) return 0;
        return GameHubContentManager.InvalidateAllManagers(predicate);
    }

    private static void PremultiplyAlpha(Texture2D texture)
    {
        Color[] data = new Color[texture.Width * texture.Height];
        texture.GetData(data);
        for (int i = 0; i < data.Length; i++)
        {
            Color c = data[i];
            if (c.A < 255)
            {
                if (c.A == 0)
                {
                    data[i] = Color.Transparent;
                }
                else
                {
                    float a = c.A / 255f;
                    data[i] = new Color(
                        (byte)Math.Round(c.R * a),
                        (byte)Math.Round(c.G * a),
                        (byte)Math.Round(c.B * a),
                        c.A);
                }
            }
        }
        texture.SetData(data);
    }
}
