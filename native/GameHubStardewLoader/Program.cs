using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Threading.Tasks;

namespace GameHub.StardewLoader;

internal static class Program
{
    private static readonly ConcurrentBag<string> ModSearchDirectories = new();
    private static string _baseDir = "";

    internal static void RegisterModDirectory(string dir)
    {
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            ModSearchDirectories.Add(dir);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        _baseDir = AppContext.BaseDirectory;
        string logPath = Path.Combine(_baseDir, "gamehub_stardew_loader.log");

        // Ensure working directory is game_dir so Stardew's Content/ relative paths resolve reliably.
        try
        {
            if (!Directory.Exists(Path.Combine(Environment.CurrentDirectory, "Content"))
                && Directory.Exists(Path.Combine(_baseDir, "Content")))
            {
                Environment.CurrentDirectory = _baseDir;
            }
        }
        catch
        {
            // Ignore; logged once logger initializes.
        }

        LoaderLogger.Initialize(logPath);
        LoaderLogger.Write("INFO", "Loader", "=== GameHub Stardew Valley Mod Loader v1.0.0 starting ===");
        LoaderLogger.Write("INFO", "Loader", $"BaseDirectory={_baseDir}");
        LoaderLogger.Write("INFO", "Loader", $"CurrentDirectory={Environment.CurrentDirectory}");
        LoaderLogger.Write("INFO", "Loader", $"Runtime={RuntimeInformation.FrameworkDescription} | OS={RuntimeInformation.OSDescription} | Arch={RuntimeInformation.ProcessArchitecture}");
        LoaderLogger.Write("INFO", "Loader", $"Args=[{string.Join(" ", args)}]");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LoaderLogger.Write("ERROR", "Loader", $"UNHANDLED EXCEPTION (IsTerminating={e.IsTerminating}): {e.ExceptionObject}");
            LoaderLogger.Flush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LoaderLogger.Write("ERROR", "Loader", $"UNOBSERVED TASK EXCEPTION: {e.Exception}");
            LoaderLogger.Flush();
        };

        AssemblyLoadContext.Default.Resolving += ResolveManagedAssembly;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += ResolveNativeLibrary;

        try
        {
            return RunBootstrapped(args);
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", "Loader", $"FATAL BOOTSTRAP EXCEPTION: {ex}");
            LoaderLogger.Flush();
            return 1;
        }
        finally
        {
            LoaderLogger.Write("INFO", "Loader", "=== GameHub Stardew Valley Mod Loader exiting ===");
            LoaderLogger.Dispose();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunBootstrapped(string[] args)
    {
        return LoaderBootstrap.Run(args);
    }

    private static Assembly? ResolveManagedAssembly(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;
        if (string.IsNullOrEmpty(simpleName))
            return null;

        // Reuse an already-loaded assembly of the same simple name to preserve type identity.
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                return loaded;
        }

        string fileName = simpleName + ".dll";

        // 1. Probe game_dir (AppContext.BaseDirectory)
        string baseCandidate = Path.Combine(_baseDir, fileName);
        if (File.Exists(baseCandidate))
        {
            LoaderLogger.Write("DEBUG", "Resolver", $"Resolved {simpleName} -> {baseCandidate}");
            return context.LoadFromAssemblyPath(baseCandidate);
        }

        // 2. Probe registered mod directories
        foreach (string modDir in ModSearchDirectories)
        {
            string modCandidate = Path.Combine(modDir, fileName);
            if (File.Exists(modCandidate))
            {
                LoaderLogger.Write("DEBUG", "Resolver", $"Resolved {simpleName} -> {modCandidate}");
                return context.LoadFromAssemblyPath(modCandidate);
            }
        }

        return null;
    }

    private static IntPtr ResolveNativeLibrary(Assembly assembly, string libraryName)
    {
        string[] candidates =
        {
            Path.Combine(_baseDir, libraryName),
            Path.Combine(_baseDir, libraryName + ".dll"),
            Path.Combine(_baseDir, "runtimes", "win-x64", "native", libraryName),
            Path.Combine(_baseDir, "runtimes", "win-x64", "native", libraryName + ".dll"),
        };

        foreach (string path in candidates)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle))
                return handle;
        }

        return IntPtr.Zero;
    }
}
