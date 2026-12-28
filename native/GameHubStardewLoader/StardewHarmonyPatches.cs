using System;
using System.Reflection;
using GameHub.ModRuntime;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Mods;

namespace GameHub.StardewLoader;

internal static class StardewHarmonyPatches
{
    private static readonly FieldInfo? SpriteBatchBeginCalledField =
        typeof(SpriteBatch).GetField("_beginCalled", BindingFlags.Instance | BindingFlags.NonPublic);

    private static uint _ticks;
    private static bool _gameLaunchedFired;
    private static bool _firstTickLogged;
    private static bool _firstTitleDrawLogged;
    private static bool _saveLoadedFired;
    private static IClickableMenu? _lastActiveMenu;

    public static void Install(Harmony harmony)
    {
        int installed = 0;

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "CreateContentManager", new[] { typeof(IServiceProvider), typeof(string) }),
            prefix: nameof(Game1_CreateContentManager_Prefix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "AfterLoadContent", Type.EmptyTypes),
            postfix: nameof(Game1_AfterLoadContent_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "_update", new[] { typeof(GameTime) }),
            prefix: nameof(Game1_Update_Prefix),
            postfix: nameof(Game1_Update_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "DrawWorld", new[] { typeof(GameTime), typeof(RenderTarget2D) }),
            postfix: nameof(Game1_DrawWorld_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "drawHUD", Type.EmptyTypes),
            postfix: nameof(Game1_DrawHud_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(
                typeof(ModHooks),
                nameof(ModHooks.OnRendered),
                new[] { typeof(RenderSteps), typeof(SpriteBatch), typeof(GameTime), typeof(RenderTarget2D) }),
            postfix: nameof(ModHooks_OnRendered_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(TitleMenu), "draw", new[] { typeof(SpriteBatch) }),
            postfix: nameof(TitleMenu_Draw_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "loadForNewGame", new[] { typeof(bool) }),
            postfix: nameof(Game1_LoadForNewGame_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "ExitToTitle", new[] { typeof(Action) }),
            postfix: nameof(Game1_ExitToTitle_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "CleanupReturningToTitle", Type.EmptyTypes),
            postfix: nameof(Game1_CleanupReturningToTitle_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "OnDayStarted", Type.EmptyTypes),
            postfix: nameof(Game1_OnDayStarted_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "newDayAfterFade", new[] { typeof(Action) }),
            prefix: nameof(Game1_NewDayAfterFade_Prefix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(Game1), "performWarpFarmer",
                new[] { typeof(LocationRequest), typeof(int), typeof(int), typeof(int) }),
            prefix: nameof(Game1_PerformWarpFarmer_Prefix),
            postfix: nameof(Game1_PerformWarpFarmer_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(InputState), "GetKeyboardState", Type.EmptyTypes),
            postfix: nameof(InputState_GetKeyboardState_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(InputState), "GetMouseState", Type.EmptyTypes),
            postfix: nameof(InputState_GetMouseState_Postfix));

        installed += PatchMethod(
            harmony,
            AccessTools.DeclaredMethod(typeof(InputState), "GetGamePadState", Type.EmptyTypes),
            postfix: nameof(InputState_GetGamePadState_Postfix));

        LoaderLogger.Write("INFO", "Harmony", $"Installed {installed}/16 Stardew Valley 1.6.15 runtime hooks.");
    }

    private static int PatchMethod(Harmony harmony, MethodBase? target, string? prefix = null, string? postfix = null)
    {
        if (target == null)
        {
            LoaderLogger.Write("ERROR", "Harmony", $"Target method NOT FOUND (prefix={prefix}, postfix={postfix})!");
            return 0;
        }

        try
        {
            var pre = prefix != null ? new HarmonyMethod(typeof(StardewHarmonyPatches), prefix) : null;
            var post = postfix != null ? new HarmonyMethod(typeof(StardewHarmonyPatches), postfix) : null;
            harmony.Patch(target, prefix: pre, postfix: post);
            LoaderLogger.Write("INFO", "Harmony", $"Patched {target.DeclaringType?.Name}.{target.Name}");
            return 1;
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", "Harmony", $"Failed to patch {target.DeclaringType?.Name}.{target.Name}: {ex}");
            return 0;
        }
    }

    private static bool Game1_CreateContentManager_Prefix(
        IServiceProvider serviceProvider,
        string rootDirectory,
        ref LocalizedContentManager __result)
    {
        __result = new GameHubContentManager(serviceProvider, rootDirectory, LoaderBootstrap.Events);
        return false;
    }

    private static void Game1_AfterLoadContent_Postfix()
    {
        FireGameLaunchedOnce("Game1.AfterLoadContent");
    }

    private static void Game1_Update_Prefix()
    {
        try
        {
            LoaderBootstrap.Input.UpdateAndDispatch(LoaderBootstrap.Events);
        }
        catch (Exception ex)
        {
            LoaderLogger.Write("ERROR", "Input", $"Input update failed: {ex}");
        }
    }

    private static void Game1_Update_Postfix()
    {
        if (!_gameLaunchedFired && Game1.smallFont != null && Game1.content != null)
        {
            FireGameLaunchedOnce("Game1._update fallback");
        }

        _ticks++;
        if (!_firstTickLogged)
        {
            _firstTickLogged = true;
            LoaderLogger.Write("INFO", "Loader", $"First UpdateTicked fired (Game1.version={Game1.version}, mods={LoaderBootstrap.ActiveModCount}).");
        }

        var tickArgs = new GhUpdateTickedEventArgs { Ticks = _ticks };
        LoaderBootstrap.Events.RaiseUpdateTicked(tickArgs);
        if (tickArgs.IsOneSecond)
        {
            LoaderBootstrap.Events.RaiseOneSecondUpdateTicked(tickArgs);
        }

        // Track active menu changes
        IClickableMenu? currentMenu = Game1.activeClickableMenu;
        if (!ReferenceEquals(currentMenu, _lastActiveMenu))
        {
            IClickableMenu? oldMenu = _lastActiveMenu;
            _lastActiveMenu = currentMenu;
            LoaderBootstrap.Events.RaiseMenuChanged(new GhMenuChangedEventArgs
            {
                OldMenu = oldMenu,
                NewMenu = currentMenu
            });
        }

        // Catch SaveLoaded when a save finishes loading via SaveGame.getLoadEnumerator
        if (!_saveLoadedFired && Game1.hasLoadedGame && Game1.gameMode == Game1.playingGameMode && Game1.player != null)
        {
            FireSaveLoadedOnce("Game1._update (hasLoadedGame)");
        }
    }

    private static void Game1_DrawWorld_Postfix()
    {
        if (!LoaderBootstrap.Events.HasRenderedWorldSubscribers) return;
        DispatchRenderEvent(Game1.spriteBatch, args => LoaderBootstrap.Events.RaiseRenderedWorld(args));
    }

    private static void Game1_DrawHud_Postfix()
    {
        if (!LoaderBootstrap.Events.HasRenderedHudSubscribers) return;
        DispatchRenderEvent(Game1.spriteBatch, args => LoaderBootstrap.Events.RaiseRenderedHud(args));
    }

    private static void ModHooks_OnRendered_Postfix(RenderSteps step, SpriteBatch sb)
    {
        if (step != RenderSteps.Menu) return;
        if (Game1.activeClickableMenu == null || !LoaderBootstrap.Events.HasRenderedActiveMenuSubscribers) return;
        DispatchRenderEvent(sb ?? Game1.spriteBatch, args => LoaderBootstrap.Events.RaiseRenderedActiveMenu(args));
    }

    private static void TitleMenu_Draw_Postfix(TitleMenu __instance, SpriteBatch b)
    {
        try
        {
            int count = LoaderBootstrap.ActiveModCount;
            if (!_firstTitleDrawLogged)
            {
                _firstTitleDrawLogged = true;
                LoaderLogger.Write("INFO", "Loader", $"First TitleMenu.draw rendered ({count} mods active).");
            }

            if (b == null || Game1.smallFont == null) return;

            bool isZh = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.zh;
            string label = isZh
                ? $"GameHub 模组加载器 v1.0 | 已加载 {count} 个模组"
                : $"GameHub Mod Loader v1.0 | {count} {(count == 1 ? "mod" : "mods")} active";
            Vector2 textSize = Game1.smallFont.MeasureString(label);
            int padX = 10;
            int padY = 5;
            int x = 14;
            int y = Math.Max(8, Game1.uiViewport.Height - (int)textSize.Y - padY * 2 - 10);

            if (Game1.staminaRect != null)
            {
                var bgRect = new Rectangle(x - padX, y - padY, (int)textSize.X + padX * 2, (int)textSize.Y + padY * 2);
                b.Draw(Game1.staminaRect, bgRect, Color.Black * 0.58f);
            }

            // Crisp drop shadow + warm white text
            b.DrawString(Game1.smallFont, label, new Vector2(x + 2, y + 2), Color.Black * 0.85f);
            b.DrawString(Game1.smallFont, label, new Vector2(x, y), new Color(255, 245, 210));
        }
        catch (Exception ex)
        {
            if (!_firstTitleDrawLogged)
            {
                _firstTitleDrawLogged = true;
                LoaderLogger.Write("WARN", "Loader", $"TitleMenu watermark draw error: {ex.Message}");
            }
        }
    }

    private static void Game1_LoadForNewGame_Postfix(bool loadedGame)
    {
        FireSaveLoadedOnce($"Game1.loadForNewGame(loadedGame={loadedGame})");
    }

    private static void Game1_ExitToTitle_Postfix()
    {
        FireReturnedToTitleOnce("Game1.ExitToTitle");
    }

    private static void Game1_CleanupReturningToTitle_Postfix()
    {
        FireReturnedToTitleOnce("Game1.CleanupReturningToTitle");
    }

    private static void Game1_OnDayStarted_Postfix()
    {
        LoaderLogger.Write("INFO", "Events", $"DayStarted ({Game1.currentSeason} {Game1.dayOfMonth}, Year {Game1.year})");
        LoaderBootstrap.Events.RaiseDayStarted();
    }

    private static void Game1_NewDayAfterFade_Prefix()
    {
        LoaderLogger.Write("INFO", "Events", $"DayEnding ({Game1.currentSeason} {Game1.dayOfMonth}, Year {Game1.year})");
        LoaderBootstrap.Events.RaiseDayEnding();
    }

    private static void Game1_PerformWarpFarmer_Prefix(out GameLocation? __state)
    {
        __state = Game1.currentLocation;
    }

    private static void Game1_PerformWarpFarmer_Postfix(GameLocation? __state)
    {
        GameLocation? newLoc = Game1.currentLocation;
        if (!ReferenceEquals(__state, newLoc) && newLoc != null)
        {
            LoaderBootstrap.Events.RaiseWarped(new GhWarpedEventArgs
            {
                Player = Game1.player,
                OldLocation = __state,
                NewLocation = newLoc
            });
        }
    }

    private static void InputState_GetKeyboardState_Postfix(ref KeyboardState __result)
    {
        __result = LoaderBootstrap.Input.FilterKeyboardState(__result);
    }

    private static void InputState_GetMouseState_Postfix(ref MouseState __result)
    {
        __result = LoaderBootstrap.Input.FilterMouseState(__result);
    }

    private static void InputState_GetGamePadState_Postfix(ref GamePadState __result)
    {
        __result = LoaderBootstrap.Input.FilterGamePadState(__result);
    }

    private static void FireGameLaunchedOnce(string source)
    {
        if (_gameLaunchedFired) return;
        _gameLaunchedFired = true;
        LoaderLogger.Write("INFO", "Events", $"GameLaunched firing from {source} (Game1.version={Game1.version})");
        LoaderBootstrap.Events.RaiseGameLaunched();
    }

    private static void FireSaveLoadedOnce(string source)
    {
        if (_saveLoadedFired) return;
        _saveLoadedFired = true;
        LoaderLogger.Write("INFO", "Events", $"SaveLoaded firing from {source}");
        LoaderBootstrap.Events.RaiseSaveLoaded();
    }

    private static void FireReturnedToTitleOnce(string source)
    {
        if (!_saveLoadedFired) return;
        _saveLoadedFired = false;
        LoaderLogger.Write("INFO", "Events", $"ReturnedToTitle firing from {source}");
        LoaderBootstrap.Events.RaiseReturnedToTitle();
    }

    private static void DispatchRenderEvent(SpriteBatch? spriteBatch, Action<GhRenderedEventArgs> raise)
    {
        if (spriteBatch == null) return;

        bool alreadyBegun = false;
        if (SpriteBatchBeginCalledField != null)
        {
            try
            {
                alreadyBegun = (bool)(SpriteBatchBeginCalledField.GetValue(spriteBatch) ?? false);
            }
            catch
            {
                alreadyBegun = false;
            }
        }

        if (alreadyBegun)
        {
            raise(new GhRenderedEventArgs { SpriteBatch = spriteBatch });
            return;
        }

        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        try
        {
            raise(new GhRenderedEventArgs { SpriteBatch = spriteBatch });
        }
        finally
        {
            spriteBatch.End();
        }
    }
}
