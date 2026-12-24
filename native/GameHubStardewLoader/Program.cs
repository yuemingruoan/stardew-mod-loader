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

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    internal static void RegisterModDirectory(string dir)
    {
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            ModSearchDirectories.Add(dir);
    }

    private static string GetLoaderVersion()
    {
        Assembly asm = typeof(Program).Assembly;
        string? infoVersion = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIdx = infoVersion.IndexOf('+');
            return plusIdx >= 0 ? infoVersion.Substring(0, plusIdx) : infoVersion;
        }

        return asm.GetName().Version?.ToString(3) ?? "1.0.3";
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

        string loaderVersion = GetLoaderVersion();
        LoaderLogger.Initialize(logPath);
        LoaderLogger.Write("INFO", "Loader", $"=== GameHub Stardew Valley Mod Loader v{loaderVersion} starting ===");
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

        int exitCode = 1;
        try
        {
            exitCode = RunBootstrapped(args);
            if (exitCode == 0 && Environment.ExitCode != 0)
            {
                exitCode = Environment.ExitCode;
            }
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", "Loader", $"FATAL BOOTSTRAP EXCEPTION: {ex}");
            LoaderLogger.Flush();
            exitCode = 1;
        }
        finally
        {
            LoaderLogger.Write("INFO", "Loader", $"=== GameHub Stardew Valley Mod Loader exiting (exitCode={exitCode}) ===");
            LoaderLogger.Dispose();
        }

        if (exitCode == 0 && OperatingSystem.IsWindows())
        {
            // Flush stdio before terminating cleanly with status 0 so Wine's .NET 6 / FNA / SDL2 / Zink
            // DLL_PROCESS_DETACH teardown cannot turn a normal in-game quit into exit code -1 (POSIX 255).
            try
            {
                Console.Out.Flush();
                Console.Error.Flush();
            }
            catch
            {
                // Ignore stdio flush errors if redirected or detached.
            }

            try
            {
                TerminateProcess(GetCurrentProcess(), 0);
            }
            catch
            {
                // Fall back to standard managed return if Win32 P/Invoke is unavailable.
            }
        }

        return exitCode;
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
