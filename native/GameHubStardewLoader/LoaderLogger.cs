using System;
using System.IO;
using System.Text;
using GameHub.ModRuntime;

namespace GameHub.StardewLoader;

internal static class LoaderLogger
{
    private static readonly object Sync = new();
    private static StreamWriter? _writer;

    public static void Initialize(string logPath)
    {
        lock (Sync)
        {
            try
            {
                string? dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var stream = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex)
            {
                try { Console.Error.WriteLine($"[GameHubStardewLoader] Failed to open log file {logPath}: {ex}"); }
                catch { /* ignore */ }
            }
        }
    }

    public static void Write(string level, string source, string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level,-5}] [{source}] {message}";
        lock (Sync)
        {
            try
            {
                _writer?.WriteLine(line);
                _writer?.Flush();
            }
            catch
            {
                // Never throw from logging.
            }
        }
    }

    public static void Flush()
    {
        lock (Sync)
        {
            try { _writer?.Flush(); }
            catch { /* ignore */ }
        }
    }

    public static void Dispose()
    {
        lock (Sync)
        {
            try
            {
                _writer?.Flush();
                _writer?.Dispose();
                _writer = null;
            }
            catch
            {
                // ignore
            }
        }
    }
}

internal sealed class ModScopedLogger : IGameHubLogger
{
    private readonly string _modName;

    public ModScopedLogger(string modName)
    {
        _modName = modName;
    }

    public void Log(GhLogLevel level, string message)
    {
        string tag = level switch
        {
            GhLogLevel.Trace => "TRACE",
            GhLogLevel.Debug => "DEBUG",
            GhLogLevel.Info => "INFO",
            GhLogLevel.Warn => "WARN",
            GhLogLevel.Error => "ERROR",
            _ => "INFO"
        };
        LoaderLogger.Write(tag, _modName, message);
    }
}
