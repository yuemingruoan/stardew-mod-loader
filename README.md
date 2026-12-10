# GameHub Stardew Valley Mod Loader (`com.gamehub.stardew.loader`)

Native GameHub managed mod loader for **Stardew Valley 1.6.15+** (`steam:413150`), built cleanly on `GameHub.ModRuntime` and `Lib.Harmony` with **zero SMAPI dependency**.

## Architecture

- **Standard Manifest Interfaces Only**: exposes strictly `gamehub.plugin`, `gamehub.assets`, `gamehub.writeback`, and `gamehub.config`.
- **Self-Contained .NET 6.0.32 Host**: launches via `GameHubStardewLoader.exe` on Stardew Valley's bundled .NET 6.0.32 runtime (`hostfxr.dll` / `coreclr.dll`), overlaying runtime files cleanly through SandboxFS.
- **Asset Pipeline**: subclasses `StardewValley.LocalizedContentManager` (`GameHubContentManager`) via `Game1.CreateContentManager` to intercept all generic `Load<T>` calls cleanly and dispatch `IGameHubEvents.AssetRequested` (`LoadFrom` + priority-ordered `Edit`) plus `InvalidateCache`.
- **Mod Runtime**: discovers and initializes managed `*.ghmod.dll` assemblies implementing `GameHub.ModRuntime.IGameHubMod`, exposing `Log`, `Config`, `Events`, `Input` (with suppression), `Content`, `Registry` (with `DispatchProxy` duck-typed API interop), `Console`, and `Reflection`.

## Building

```powershell
dotnet build native/GameHubStardewLoader/GameHubStardewLoader.csproj -c Release -m
node ../../mod-sdk/Mod-SDK/bin/gh-loader.mjs validate .
node ../../mod-sdk/Mod-SDK/bin/gh-loader.mjs pack .
```

## License

Licensed under the Apache License, Version 2.0. See `LICENSE`.
