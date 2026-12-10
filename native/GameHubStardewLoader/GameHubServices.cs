using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameHub.ModRuntime;
using StardewValley;

namespace GameHub.StardewLoader;

internal sealed class GameHubConfigService : IGameHubConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _modDirectory;
    private readonly string _configFileName;
    private readonly string _modId;

    public GameHubConfigService(string modDirectory, string configFileName, string modId)
    {
        _modDirectory = modDirectory;
        _configFileName = string.IsNullOrWhiteSpace(configFileName) ? "config.json" : configFileName;
        _modId = modId;
    }

    public T Read<T>() where T : class, new()
    {
        string path = ResolvePath(_configFileName);
        if (!File.Exists(path))
        {
            var fresh = new T();
            TryWrite(path, fresh);
            return fresh;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            T? parsed = JsonSerializer.Deserialize<T>(json, JsonOptions);
            if (parsed != null)
                return parsed;
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("WARN", _modId, $"Failed to read config '{path}': {ex.Message}; using defaults.");
        }

        return new T();
    }

    public void Write<T>(T config) where T : class
    {
        string path = ResolvePath(_configFileName);
        TryWrite(path, config);
    }

    public T? ReadJsonFile<T>(string relativePath) where T : class
    {
        string path = ResolvePath(relativePath);
        if (!File.Exists(path))
            return null;

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("WARN", _modId, $"Failed to read JSON file '{path}': {ex.Message}");
            return null;
        }
    }

    public void WriteJsonFile<T>(string relativePath, T data) where T : class
    {
        string path = ResolvePath(relativePath);
        TryWrite(path, data);
    }

    private string ResolvePath(string relativePath)
    {
        string cleaned = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(_modDirectory, cleaned));
    }

    private void TryWrite<T>(string path, T data) where T : class
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(path, json + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", _modId, $"Failed to write JSON file '{path}': {ex.Message}");
        }
    }
}

internal sealed class GameHubModRegistryStore
{
    private readonly List<GhModMetadata> _mods = new();
    private readonly Dictionary<string, GhModMetadata> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, object> _apis = new(StringComparer.OrdinalIgnoreCase);

    public void AddMod(GhModMetadata metadata)
    {
        _mods.Add(metadata);
        _byId[metadata.PackageId] = metadata;
    }

    public IReadOnlyList<GhModMetadata> GetLoadedMods() => _mods.AsReadOnly();
    public bool IsLoaded(string packageId) => _byId.ContainsKey(packageId);
    public GhModMetadata? Get(string packageId) => _byId.TryGetValue(packageId, out var m) ? m : null;

    public void RegisterApi(string ownerPackageId, object api)
    {
        if (api == null) throw new ArgumentNullException(nameof(api));
        _apis[ownerPackageId] = api;
        LoaderLogger.Write("INFO", ownerPackageId, $"Registered mod API ({api.GetType().FullName})");
    }

    public object? GetApiObject(string packageId)
    {
        return _apis.TryGetValue(packageId, out object? api) ? api : null;
    }

    public T? GetApi<T>(string packageId) where T : class
    {
        if (!_apis.TryGetValue(packageId, out object? api))
            return null;

        if (api is T direct)
            return direct;

        if (typeof(T).IsInterface)
        {
            try
            {
                return DuckApiProxy.Create<T>(api);
            }
            catch (Exception ex)
            {
                LoaderLogger.Write("WARN", "Registry",
                    $"Failed to create duck-typed API proxy for '{packageId}' as {typeof(T).FullName}: {ex.Message}");
            }
        }

        return null;
    }

    public IGameHubModRegistry CreateScope(string ownerPackageId) => new ScopedModRegistry(this, ownerPackageId);

    private sealed class ScopedModRegistry : IGameHubModRegistry
    {
        private readonly GameHubModRegistryStore _store;
        private readonly string _ownerId;

        public ScopedModRegistry(GameHubModRegistryStore store, string ownerId)
        {
            _store = store;
            _ownerId = ownerId;
        }

        public IReadOnlyList<GhModMetadata> GetLoadedMods() => _store.GetLoadedMods();
        public bool IsLoaded(string packageId) => _store.IsLoaded(packageId);
        public GhModMetadata? Get(string packageId) => _store.Get(packageId);
        public void RegisterApi(object api) => _store.RegisterApi(_ownerId, api);
        public T? GetApi<T>(string packageId) where T : class => _store.GetApi<T>(packageId);
        public object? GetApiObject(string packageId) => _store.GetApiObject(packageId);
    }
}

/// <summary>
/// Allows mods to consume another mod's registered API using a locally declared interface
/// without requiring a compile-time assembly reference to the provider mod.
/// </summary>
public class DuckApiProxy : DispatchProxy
{
    private object _target = null!;
    private Type _targetType = null!;

    internal static T Create<T>(object target) where T : class
    {
        object proxyObj = DispatchProxy.Create<T, DuckApiProxy>();
        var proxy = (DuckApiProxy)proxyObj;
        proxy._target = target;
        proxy._targetType = target.GetType();
        return (T)proxyObj;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod == null) return null;
        args ??= Array.Empty<object?>();

        MethodInfo? resolved = ResolveMethod(targetMethod, args);
        if (resolved == null)
        {
            throw new MissingMethodException(_targetType.FullName, targetMethod.Name);
        }

        ParameterInfo[] destParams = resolved.GetParameters();
        object?[] convertedArgs = new object?[destParams.Length];
        for (int i = 0; i < destParams.Length; i++)
        {
            if (i < args.Length)
            {
                convertedArgs[i] = ConvertArg(args[i], destParams[i].ParameterType);
            }
            else if (destParams[i].HasDefaultValue)
            {
                convertedArgs[i] = destParams[i].DefaultValue;
            }
        }

        try
        {
            return resolved.Invoke(_target, convertedArgs);
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            throw tie.InnerException;
        }
    }

    private MethodInfo? ResolveMethod(MethodInfo ifaceMethod, object?[] args)
    {
        var candidates = _targetType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == ifaceMethod.Name)
            .ToList();

        if (candidates.Count == 1)
            return candidates[0];

        ParameterInfo[] srcParams = ifaceMethod.GetParameters();
        foreach (var c in candidates)
        {
            var cp = c.GetParameters();
            if (cp.Length == srcParams.Length)
            {
                bool match = true;
                for (int i = 0; i < cp.Length; i++)
                {
                    if (cp[i].ParameterType != srcParams[i].ParameterType
                        && !cp[i].ParameterType.IsAssignableFrom(srcParams[i].ParameterType)
                        && !(typeof(Delegate).IsAssignableFrom(cp[i].ParameterType) && typeof(Delegate).IsAssignableFrom(srcParams[i].ParameterType)))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return c;
            }
        }

        return candidates.FirstOrDefault(c => c.GetParameters().Length >= args.Length);
    }

    private static object? ConvertArg(object? value, Type targetType)
    {
        if (value == null || targetType.IsInstanceOfType(value))
            return value;

        if (value is Delegate del && typeof(Delegate).IsAssignableFrom(targetType))
        {
            return Delegate.CreateDelegate(targetType, del.Target, del.Method, throwOnBindFailure: false) ?? value;
        }

        return value;
    }
}

internal sealed class GameHubConsoleService : IGameHubConsole
{
    private readonly ConcurrentDictionary<string, (string Doc, Action<string, string[]> Callback)> _commands =
        new(StringComparer.OrdinalIgnoreCase);

    public GameHubConsoleService()
    {
        RegisterCommand("help", "Lists all registered GameHub console commands.", (_, _) =>
        {
            foreach (var kv in _commands.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                LoaderLogger.Write("INFO", "Console", $"  {kv.Key} - {kv.Value.Doc}");
        });
    }

    public void RegisterCommand(string name, string documentation, Action<string, string[]> callback)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        _commands[name.Trim()] = (documentation ?? "", callback);
    }

    public void ExecuteCommand(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return;

        string[] tokens = SplitArgs(commandLine);
        if (tokens.Length == 0) return;

        string cmd = tokens[0];
        string[] args = tokens.Length > 1 ? tokens[1..] : Array.Empty<string>();

        if (!_commands.TryGetValue(cmd, out var entry))
        {
            LoaderLogger.Write("WARN", "Console", $"Unknown command '{cmd}'. Type 'help' to list commands.");
            return;
        }

        try
        {
            entry.Callback(cmd, args);
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", "Console", $"Command '{cmd}' failed: {ex}");
        }
    }

    private static string[] SplitArgs(string line)
    {
        var list = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        foreach (char ch in line)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    list.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
            list.Add(current.ToString());

        return list.ToArray();
    }
}

internal sealed class GameHubReflectionService : IGameHubReflection
{
    private const BindingFlags AllFlags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    public T GetFieldValue<T>(object target, string fieldName)
    {
        FieldInfo field = FindField(target, fieldName, out object? instance);
        object? value = field.GetValue(instance);
        return value is T typed ? typed : (T)Convert.ChangeType(value!, typeof(T));
    }

    public void SetFieldValue<T>(object target, string fieldName, T value)
    {
        FieldInfo field = FindField(target, fieldName, out object? instance);
        field.SetValue(instance, value);
    }

    public T GetPropertyValue<T>(object target, string propertyName)
    {
        PropertyInfo prop = FindProperty(target, propertyName, out object? instance);
        object? value = prop.GetValue(instance);
        return value is T typed ? typed : (T)Convert.ChangeType(value!, typeof(T));
    }

    public void SetPropertyValue<T>(object target, string propertyName, T value)
    {
        PropertyInfo prop = FindProperty(target, propertyName, out object? instance);
        prop.SetValue(instance, value);
    }

    public object? InvokeMethod(object target, string methodName, params object?[] args)
    {
        Type type = target is Type t ? t : target.GetType();
        object? instance = target is Type ? null : target;
        args ??= Array.Empty<object?>();

        for (Type? cur = type; cur != null; cur = cur.BaseType)
        {
            var candidates = cur.GetMethods(AllFlags | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == methodName && m.GetParameters().Length == args.Length)
                .ToList();

            foreach (var m in candidates)
            {
                var pars = m.GetParameters();
                bool match = true;
                for (int i = 0; i < pars.Length; i++)
                {
                    if (args[i] != null && !pars[i].ParameterType.IsInstanceOfType(args[i]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                    return m.Invoke(instance, args);
            }
        }

        throw new MissingMethodException(type.FullName, methodName);
    }

    private static FieldInfo FindField(object target, string name, out object? instance)
    {
        Type type = target is Type t ? t : target.GetType();
        instance = target is Type ? null : target;

        for (Type? cur = type; cur != null; cur = cur.BaseType)
        {
            FieldInfo? f = cur.GetField(name, AllFlags | BindingFlags.DeclaredOnly);
            if (f != null) return f;
        }

        throw new MissingFieldException(type.FullName, name);
    }

    private static PropertyInfo FindProperty(object target, string name, out object? instance)
    {
        Type type = target is Type t ? t : target.GetType();
        instance = target is Type ? null : target;

        for (Type? cur = type; cur != null; cur = cur.BaseType)
        {
            PropertyInfo? p = cur.GetProperty(name, AllFlags | BindingFlags.DeclaredOnly);
            if (p != null) return p;
        }

        throw new MissingMemberException(type.FullName, name);
    }
}

internal sealed class GameHubHost : IGameHubHost
{
    public string GameId => "steam:413150";

    public string GameVersion
    {
        get
        {
            try { return string.IsNullOrWhiteSpace(Game1.version) ? "1.6.15" : Game1.version; }
            catch { return "1.6.15"; }
        }
    }

    public string ModId { get; }
    public string ModVersion { get; }
    public string ModName { get; }
    public string ModDirectory { get; }
    public string UserdataDirectory { get; }

    public IGameHubLogger Log { get; }
    public IGameHubConfig Config { get; }
    public IGameHubEvents Events { get; }
    public IGameHubInput Input { get; }
    public IGameHubContent Content { get; }
    public IGameHubModRegistry Registry { get; }
    public IGameHubConsole Console { get; }
    public IGameHubReflection Reflection { get; }

    public GameHubHost(
        GhModMetadata metadata,
        string configFileName,
        ScopedGameHubEvents scopedEvents,
        GameHubInputService input,
        GameHubModRegistryStore registryStore,
        GameHubConsoleService console,
        GameHubReflectionService reflection)
    {
        ModId = metadata.PackageId;
        ModVersion = metadata.Version;
        ModName = metadata.Name;
        ModDirectory = metadata.Directory;
        UserdataDirectory = metadata.Directory;

        Log = new ModScopedLogger(metadata.Name);
        Config = new GameHubConfigService(metadata.Directory, configFileName, metadata.PackageId);
        Events = scopedEvents;
        Input = input;
        Content = new GameHubContentService(metadata.Directory, metadata.PackageId);
        Registry = registryStore.CreateScope(metadata.PackageId);
        Console = console;
        Reflection = reflection;
    }
}
