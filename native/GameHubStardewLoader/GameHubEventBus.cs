using System;
using System.Collections.Generic;
using GameHub.ModRuntime;

namespace GameHub.StardewLoader;

internal sealed class GameHubEventBus
{
    private readonly object _lock = new();

    private readonly List<(string ModId, EventHandler<GhGameLaunchedEventArgs> Handler)> _gameLaunched = new();
    private readonly List<(string ModId, EventHandler<GhUpdateTickedEventArgs> Handler)> _updateTicked = new();
    private readonly List<(string ModId, EventHandler<GhUpdateTickedEventArgs> Handler)> _oneSecondUpdateTicked = new();
    private readonly List<(string ModId, EventHandler<GhSaveLoadedEventArgs> Handler)> _saveLoaded = new();
    private readonly List<(string ModId, EventHandler<GhReturnedToTitleEventArgs> Handler)> _returnedToTitle = new();
    private readonly List<(string ModId, EventHandler<GhDayStartedEventArgs> Handler)> _dayStarted = new();
    private readonly List<(string ModId, EventHandler<GhDayEndingEventArgs> Handler)> _dayEnding = new();
    private readonly List<(string ModId, EventHandler<GhWarpedEventArgs> Handler)> _warped = new();
    private readonly List<(string ModId, EventHandler<GhButtonEventArgs> Handler)> _buttonPressed = new();
    private readonly List<(string ModId, EventHandler<GhButtonEventArgs> Handler)> _buttonReleased = new();
    private readonly List<(string ModId, EventHandler<GhMenuChangedEventArgs> Handler)> _menuChanged = new();
    private readonly List<(string ModId, EventHandler<GhRenderedEventArgs> Handler)> _renderedWorld = new();
    private readonly List<(string ModId, EventHandler<GhRenderedEventArgs> Handler)> _renderedHud = new();
    private readonly List<(string ModId, EventHandler<GhRenderedEventArgs> Handler)> _renderedActiveMenu = new();
    private readonly List<(string ModId, EventHandler<GhAssetRequestedEventArgs> Handler)> _assetRequested = new();

    public bool HasRenderedWorldSubscribers { get { lock (_lock) return _renderedWorld.Count > 0; } }
    public bool HasRenderedHudSubscribers { get { lock (_lock) return _renderedHud.Count > 0; } }
    public bool HasRenderedActiveMenuSubscribers { get { lock (_lock) return _renderedActiveMenu.Count > 0; } }
    public bool HasAssetRequestedSubscribers { get { lock (_lock) return _assetRequested.Count > 0; } }

    internal void Add<T>(List<(string ModId, EventHandler<T> Handler)> list, string modId, EventHandler<T>? handler) where T : EventArgs
    {
        if (handler == null) return;
        lock (_lock) list.Add((modId, handler));
    }

    internal void Remove<T>(List<(string ModId, EventHandler<T> Handler)> list, string modId, EventHandler<T>? handler) where T : EventArgs
    {
        if (handler == null) return;
        lock (_lock)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].ModId == modId && list[i].Handler == handler)
                {
                    list.RemoveAt(i);
                    break;
                }
            }
        }
    }

    public void UnsubscribeAll(string modId)
    {
        lock (_lock)
        {
            _gameLaunched.RemoveAll(x => x.ModId == modId);
            _updateTicked.RemoveAll(x => x.ModId == modId);
            _oneSecondUpdateTicked.RemoveAll(x => x.ModId == modId);
            _saveLoaded.RemoveAll(x => x.ModId == modId);
            _returnedToTitle.RemoveAll(x => x.ModId == modId);
            _dayStarted.RemoveAll(x => x.ModId == modId);
            _dayEnding.RemoveAll(x => x.ModId == modId);
            _warped.RemoveAll(x => x.ModId == modId);
            _buttonPressed.RemoveAll(x => x.ModId == modId);
            _buttonReleased.RemoveAll(x => x.ModId == modId);
            _menuChanged.RemoveAll(x => x.ModId == modId);
            _renderedWorld.RemoveAll(x => x.ModId == modId);
            _renderedHud.RemoveAll(x => x.ModId == modId);
            _renderedActiveMenu.RemoveAll(x => x.ModId == modId);
            _assetRequested.RemoveAll(x => x.ModId == modId);
        }
    }

    private void Dispatch<T>(List<(string ModId, EventHandler<T> Handler)> list, string eventName, T args) where T : EventArgs
    {
        (string ModId, EventHandler<T> Handler)[] snapshot;
        lock (_lock)
        {
            if (list.Count == 0) return;
            snapshot = list.ToArray();
        }

        foreach (var (modId, handler) in snapshot)
        {
            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                LoaderLogger.Write("ERROR", modId, $"Exception in {eventName} handler: {ex}");
            }
        }
    }

    public void RaiseGameLaunched() => Dispatch(_gameLaunched, nameof(IGameHubEvents.GameLaunched), new GhGameLaunchedEventArgs());
    public void RaiseUpdateTicked(GhUpdateTickedEventArgs args) => Dispatch(_updateTicked, nameof(IGameHubEvents.UpdateTicked), args);
    public void RaiseOneSecondUpdateTicked(GhUpdateTickedEventArgs args) => Dispatch(_oneSecondUpdateTicked, nameof(IGameHubEvents.OneSecondUpdateTicked), args);
    public void RaiseSaveLoaded() => Dispatch(_saveLoaded, nameof(IGameHubEvents.SaveLoaded), new GhSaveLoadedEventArgs());
    public void RaiseReturnedToTitle() => Dispatch(_returnedToTitle, nameof(IGameHubEvents.ReturnedToTitle), new GhReturnedToTitleEventArgs());
    public void RaiseDayStarted() => Dispatch(_dayStarted, nameof(IGameHubEvents.DayStarted), new GhDayStartedEventArgs());
    public void RaiseDayEnding() => Dispatch(_dayEnding, nameof(IGameHubEvents.DayEnding), new GhDayEndingEventArgs());
    public void RaiseWarped(GhWarpedEventArgs args) => Dispatch(_warped, nameof(IGameHubEvents.Warped), args);
    public void RaiseButtonPressed(GhButtonEventArgs args) => Dispatch(_buttonPressed, nameof(IGameHubEvents.ButtonPressed), args);
    public void RaiseButtonReleased(GhButtonEventArgs args) => Dispatch(_buttonReleased, nameof(IGameHubEvents.ButtonReleased), args);
    public void RaiseMenuChanged(GhMenuChangedEventArgs args) => Dispatch(_menuChanged, nameof(IGameHubEvents.MenuChanged), args);
    public void RaiseRenderedWorld(GhRenderedEventArgs args) => Dispatch(_renderedWorld, nameof(IGameHubEvents.RenderedWorld), args);
    public void RaiseRenderedHud(GhRenderedEventArgs args) => Dispatch(_renderedHud, nameof(IGameHubEvents.RenderedHud), args);
    public void RaiseRenderedActiveMenu(GhRenderedEventArgs args) => Dispatch(_renderedActiveMenu, nameof(IGameHubEvents.RenderedActiveMenu), args);
    public void RaiseAssetRequested(GhAssetRequestedEventArgs args) => Dispatch(_assetRequested, nameof(IGameHubEvents.AssetRequested), args);

    public ScopedGameHubEvents CreateScope(string modId) => new(this, modId);

    internal List<(string, EventHandler<GhGameLaunchedEventArgs>)> GameLaunchedList => _gameLaunched;
    internal List<(string, EventHandler<GhUpdateTickedEventArgs>)> UpdateTickedList => _updateTicked;
    internal List<(string, EventHandler<GhUpdateTickedEventArgs>)> OneSecondUpdateTickedList => _oneSecondUpdateTicked;
    internal List<(string, EventHandler<GhSaveLoadedEventArgs>)> SaveLoadedList => _saveLoaded;
    internal List<(string, EventHandler<GhReturnedToTitleEventArgs>)> ReturnedToTitleList => _returnedToTitle;
    internal List<(string, EventHandler<GhDayStartedEventArgs>)> DayStartedList => _dayStarted;
    internal List<(string, EventHandler<GhDayEndingEventArgs>)> DayEndingList => _dayEnding;
    internal List<(string, EventHandler<GhWarpedEventArgs>)> WarpedList => _warped;
    internal List<(string, EventHandler<GhButtonEventArgs>)> ButtonPressedList => _buttonPressed;
    internal List<(string, EventHandler<GhButtonEventArgs>)> ButtonReleasedList => _buttonReleased;
    internal List<(string, EventHandler<GhMenuChangedEventArgs>)> MenuChangedList => _menuChanged;
    internal List<(string, EventHandler<GhRenderedEventArgs>)> RenderedWorldList => _renderedWorld;
    internal List<(string, EventHandler<GhRenderedEventArgs>)> RenderedHudList => _renderedHud;
    internal List<(string, EventHandler<GhRenderedEventArgs>)> RenderedActiveMenuList => _renderedActiveMenu;
    internal List<(string, EventHandler<GhAssetRequestedEventArgs>)> AssetRequestedList => _assetRequested;
}

internal sealed class ScopedGameHubEvents : IGameHubEvents
{
    private readonly GameHubEventBus _bus;
    private readonly string _modId;

    public ScopedGameHubEvents(GameHubEventBus bus, string modId)
    {
        _bus = bus;
        _modId = modId;
    }

    public event EventHandler<GhGameLaunchedEventArgs>? GameLaunched
    {
        add => _bus.Add(_bus.GameLaunchedList, _modId, value);
        remove => _bus.Remove(_bus.GameLaunchedList, _modId, value);
    }

    public event EventHandler<GhUpdateTickedEventArgs>? UpdateTicked
    {
        add => _bus.Add(_bus.UpdateTickedList, _modId, value);
        remove => _bus.Remove(_bus.UpdateTickedList, _modId, value);
    }

    public event EventHandler<GhUpdateTickedEventArgs>? OneSecondUpdateTicked
    {
        add => _bus.Add(_bus.OneSecondUpdateTickedList, _modId, value);
        remove => _bus.Remove(_bus.OneSecondUpdateTickedList, _modId, value);
    }

    public event EventHandler<GhSaveLoadedEventArgs>? SaveLoaded
    {
        add => _bus.Add(_bus.SaveLoadedList, _modId, value);
        remove => _bus.Remove(_bus.SaveLoadedList, _modId, value);
    }

    public event EventHandler<GhReturnedToTitleEventArgs>? ReturnedToTitle
    {
        add => _bus.Add(_bus.ReturnedToTitleList, _modId, value);
        remove => _bus.Remove(_bus.ReturnedToTitleList, _modId, value);
    }

    public event EventHandler<GhDayStartedEventArgs>? DayStarted
    {
        add => _bus.Add(_bus.DayStartedList, _modId, value);
        remove => _bus.Remove(_bus.DayStartedList, _modId, value);
    }

    public event EventHandler<GhDayEndingEventArgs>? DayEnding
    {
        add => _bus.Add(_bus.DayEndingList, _modId, value);
        remove => _bus.Remove(_bus.DayEndingList, _modId, value);
    }

    public event EventHandler<GhWarpedEventArgs>? Warped
    {
        add => _bus.Add(_bus.WarpedList, _modId, value);
        remove => _bus.Remove(_bus.WarpedList, _modId, value);
    }

    public event EventHandler<GhButtonEventArgs>? ButtonPressed
    {
        add => _bus.Add(_bus.ButtonPressedList, _modId, value);
        remove => _bus.Remove(_bus.ButtonPressedList, _modId, value);
    }

    public event EventHandler<GhButtonEventArgs>? ButtonReleased
    {
        add => _bus.Add(_bus.ButtonReleasedList, _modId, value);
        remove => _bus.Remove(_bus.ButtonReleasedList, _modId, value);
    }

    public event EventHandler<GhMenuChangedEventArgs>? MenuChanged
    {
        add => _bus.Add(_bus.MenuChangedList, _modId, value);
        remove => _bus.Remove(_bus.MenuChangedList, _modId, value);
    }

    public event EventHandler<GhRenderedEventArgs>? RenderedWorld
    {
        add => _bus.Add(_bus.RenderedWorldList, _modId, value);
        remove => _bus.Remove(_bus.RenderedWorldList, _modId, value);
    }

    public event EventHandler<GhRenderedEventArgs>? RenderedHud
    {
        add => _bus.Add(_bus.RenderedHudList, _modId, value);
        remove => _bus.Remove(_bus.RenderedHudList, _modId, value);
    }

    public event EventHandler<GhRenderedEventArgs>? RenderedActiveMenu
    {
        add => _bus.Add(_bus.RenderedActiveMenuList, _modId, value);
        remove => _bus.Remove(_bus.RenderedActiveMenuList, _modId, value);
    }

    public event EventHandler<GhAssetRequestedEventArgs>? AssetRequested
    {
        add => _bus.Add(_bus.AssetRequestedList, _modId, value);
        remove => _bus.Remove(_bus.AssetRequestedList, _modId, value);
    }

    public void UnsubscribeAll() => _bus.UnsubscribeAll(_modId);
}
