// GameHub Stardew Valley Mod Loader (com.gamehub.stardew.loader v1.0.0)
// Standard interfaces only: gamehub.plugin, gamehub.assets, gamehub.writeback, gamehub.config.

const plugins = [];
const assets = [];
const writebacks = [];
const configs = [];

function normalizePath(p) {
  return String(p || "").replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
}

function baseName(p) {
  const norm = normalizePath(p);
  const idx = norm.lastIndexOf("/");
  return idx >= 0 ? norm.slice(idx + 1) : norm;
}

export function init(ctx) {
  const modCount = Array.isArray(ctx.mods) ? ctx.mods.length : 0;
  sdk.log.info(`Initializing ${ctx.self.name} v${ctx.self.version} for ${ctx.game.id} (${modCount} active mod(s))`);
}

export function handle(call) {
  const payload = call.payload || {};

  switch (call.interface) {
    case "gamehub.plugin": {
      const kind = payload.kind || "managed";
      if (kind !== "managed") {
        sdk.diag.warn({
          code: "STARDEW_UNSUPPORTED_PLUGIN_KIND",
          message: `Ignoring non-managed plugin kind "${kind}" from ${call.from}; Stardew loader executes managed .NET GameHub.ModRuntime plugins.`,
          packages: [call.from],
        });
        return { registered: false };
      }

      const entryNorm = normalizePath(payload.entry);
      const dirNorm = payload.dir ? normalizePath(payload.dir) : "";
      let relEntry;

      if (dirNorm) {
        if (entryNorm.startsWith(`${dirNorm}/`)) {
          relEntry = entryNorm.slice(dirNorm.length + 1);
        } else {
          relEntry = baseName(entryNorm);
        }
      } else {
        relEntry = baseName(entryNorm);
      }

      const runtimePath = `GameHubMods/${call.from}/${relEntry}`;
      plugins.push({
        from: call.from,
        order: call.order,
        entry: entryNorm,
        dir: dirNorm,
        relEntry,
        runtimePath,
        configFile: payload.config_file || "config.json",
        enabled: payload.enabled_by_default !== false,
      });

      return { registered: true, runtime_path: runtimePath };
    }

    case "gamehub.assets": {
      assets.push({
        from: call.from,
        order: call.order,
        dir: normalizePath(payload.dir),
        mount: payload.mount ? normalizePath(payload.mount) : "",
        include: Array.isArray(payload.include) ? payload.include : undefined,
        exclude: Array.isArray(payload.exclude) ? payload.exclude : undefined,
      });
      return null;
    }

    case "gamehub.writeback": {
      writebacks.push({
        from: call.from,
        order: call.order,
        root: payload.root || "game_dir",
        path: normalizePath(payload.path),
        subtree: Boolean(payload.subtree),
        persist: payload.persist !== false,
      });
      return null;
    }

    case "gamehub.config": {
      configs.push({
        from: call.from,
        order: call.order,
        section: payload.section || "",
        entries: payload.entries || {},
      });
      return null;
    }

    default:
      throw new Error(`Unsupported interface "${call.interface}"`);
  }
}

const byOrder = (a, b) => a.order - b.order;

export function prepare(ctx) {
  const selfId = ctx.self.package_id;

  // 1. Overlay all loader runtime binaries & manifests from files/ into game_dir.
  const loaderFiles = sdk.fs.listDir("package", "files");
  for (const fileName of loaderFiles) {
    if (fileName === ".gitkeep") continue;
    sdk.vfs.overlay({
      owner: selfId,
      from: { root: "package", path: `files/${fileName}` },
      target: { root: "game_dir", path: fileName },
    });
  }

  // 2. Intercept Steam/direct launch of Stardew Valley.exe via read-only VFS overlay
  //    (leaves real Stardew Valley.exe untouched on disk) AND setExecutable for direct hosts.
  //    GameHubStardewLoader.exe embeds "GameHubStardewLoader.dll" as its .NET 6 apphost target.
  sdk.vfs.overlay({
    owner: selfId,
    from: { root: "package", path: "files/GameHubStardewLoader.exe" },
    target: { root: "game_dir", path: "Stardew Valley.exe" },
  });
  sdk.launch.setExecutable({ root: "game_dir", path: "GameHubStardewLoader.exe" });

  // 3. Persistent loader log & Stardew Valley error logs writeback.
  sdk.vfs.writeback({
    owner: selfId,
    root: "game_dir",
    path: "gamehub_stardew_loader.log",
    subtree: false,
    persist: true,
  });
  sdk.vfs.writeback({
    owner: selfId,
    root: "app_data_roaming",
    path: "StardewValley/ErrorLogs",
    subtree: true,
    persist: true,
  });

  // 4. Overlay managed plugins into GameHubMods/<package_id>/ and emit gamehub_plugins.json.
  const sortedPlugins = [...plugins].sort(byOrder);
  const pluginManifestEntries = [];

  for (const p of sortedPlugins) {
    const targetDir = `GameHubMods/${p.from}`;
    if (p.dir) {
      sdk.vfs.overlay({
        owner: p.from,
        from: { root: `mod:${p.from}`, path: p.dir },
        target: { root: "game_dir", path: targetDir },
        exclude: ["**/.DS_Store", "**/Thumbs.db"],
      });
      // If entry lived outside dir, overlay the entry DLL explicitly as well.
      if (!p.entry.startsWith(`${p.dir}/`)) {
        sdk.vfs.overlay({
          owner: p.from,
          from: { root: `mod:${p.from}`, path: p.entry },
          target: { root: "game_dir", path: p.runtimePath },
        });
      }
    } else {
      sdk.vfs.overlay({
        owner: p.from,
        from: { root: `mod:${p.from}`, path: p.entry },
        target: { root: "game_dir", path: p.runtimePath },
      });
    }

    // Persistent Band 2 writeback for each mod's config file.
    sdk.vfs.writeback({
      owner: p.from,
      root: "game_dir",
      path: `${targetDir}/${normalizePath(p.configFile)}`,
      subtree: false,
      persist: true,
    });

    pluginManifestEntries.push({
      package_id: p.from,
      name: "",
      version: "",
      entry: p.runtimePath,
      directory: targetDir,
      config_file: normalizePath(p.configFile),
      order: p.order,
      enabled: p.enabled,
    });
  }

  sdk.fs.writeJson("session", "gamehub_plugins.json", {
    schema_version: 1,
    loader_version: ctx.self.version,
    plugins: pluginManifestEntries,
  });
  sdk.vfs.overlay({
    owner: selfId,
    from: { root: "session", path: "gamehub_plugins.json" },
    target: { root: "game_dir", path: "GameHubMods/gamehub_plugins.json" },
  });

  // 5. Overlay mod assets (preserving deterministic override order).
  for (const a of [...assets].sort(byOrder)) {
    const targetPath =
      a.mount === "Content" || a.mount.startsWith("Content/")
        ? a.mount
        : `GameHubMods/${a.from}/${a.mount || "assets"}`;

    const spec = {
      owner: a.from,
      from: { root: `mod:${a.from}`, path: a.dir },
      target: { root: "game_dir", path: targetPath },
    };
    if (a.include) spec.include = a.include;
    if (a.exclude) spec.exclude = a.exclude;
    sdk.vfs.overlay(spec);
  }

  // 6. Merge structured gamehub.config overrides and emit GameHubMods/gamehub_config.json.
  const mergedSections = {};
  const mergedMods = {};
  for (const c of [...configs].sort(byOrder)) {
    if (!mergedMods[c.from]) mergedMods[c.from] = {};
    Object.assign(mergedMods[c.from], c.entries);
    if (c.section) {
      if (!mergedSections[c.section]) mergedSections[c.section] = {};
      Object.assign(mergedSections[c.section], c.entries);
    }
  }
  sdk.fs.writeJson("session", "gamehub_config.json", {
    sections: mergedSections,
    mods: mergedMods,
  });
  sdk.vfs.overlay({
    owner: selfId,
    from: { root: "session", path: "gamehub_config.json" },
    target: { root: "game_dir", path: "GameHubMods/gamehub_config.json" },
  });

  // 7. Register explicit gamehub.writeback paths.
  for (const wb of [...writebacks].sort(byOrder)) {
    sdk.vfs.writeback({
      owner: wb.from,
      root: wb.root,
      path: wb.path,
      subtree: wb.subtree,
      persist: wb.persist,
    });
  }

  sdk.log.info(
    `Prepared Stardew Valley session: plugins=${sortedPlugins.length}, assets=${assets.length}, configs=${configs.length}, writebacks=${writebacks.length}`,
  );
}
