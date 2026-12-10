using System;
using System.Collections.Generic;
using GameHub.ModRuntime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace GameHub.StardewLoader;

internal sealed class GameHubInputService : IGameHubInput
{
    private static readonly Dictionary<GhButton, Keys> ButtonToKey = new()
    {
        [GhButton.A] = Keys.A, [GhButton.B] = Keys.B, [GhButton.C] = Keys.C, [GhButton.D] = Keys.D,
        [GhButton.E] = Keys.E, [GhButton.F] = Keys.F, [GhButton.G] = Keys.G, [GhButton.H] = Keys.H,
        [GhButton.I] = Keys.I, [GhButton.J] = Keys.J, [GhButton.K] = Keys.K, [GhButton.L] = Keys.L,
        [GhButton.M] = Keys.M, [GhButton.N] = Keys.N, [GhButton.O] = Keys.O, [GhButton.P] = Keys.P,
        [GhButton.Q] = Keys.Q, [GhButton.R] = Keys.R, [GhButton.S] = Keys.S, [GhButton.T] = Keys.T,
        [GhButton.U] = Keys.U, [GhButton.V] = Keys.V, [GhButton.W] = Keys.W, [GhButton.X] = Keys.X,
        [GhButton.Y] = Keys.Y, [GhButton.Z] = Keys.Z,
        [GhButton.D0] = Keys.D0, [GhButton.D1] = Keys.D1, [GhButton.D2] = Keys.D2, [GhButton.D3] = Keys.D3,
        [GhButton.D4] = Keys.D4, [GhButton.D5] = Keys.D5, [GhButton.D6] = Keys.D6, [GhButton.D7] = Keys.D7,
        [GhButton.D8] = Keys.D8, [GhButton.D9] = Keys.D9,
        [GhButton.F1] = Keys.F1, [GhButton.F2] = Keys.F2, [GhButton.F3] = Keys.F3, [GhButton.F4] = Keys.F4,
        [GhButton.F5] = Keys.F5, [GhButton.F6] = Keys.F6, [GhButton.F7] = Keys.F7, [GhButton.F8] = Keys.F8,
        [GhButton.F9] = Keys.F9, [GhButton.F10] = Keys.F10, [GhButton.F11] = Keys.F11, [GhButton.F12] = Keys.F12,
        [GhButton.Escape] = Keys.Escape, [GhButton.Tab] = Keys.Tab, [GhButton.Space] = Keys.Space,
        [GhButton.Enter] = Keys.Enter, [GhButton.Backspace] = Keys.Back, [GhButton.Delete] = Keys.Delete,
        [GhButton.Insert] = Keys.Insert, [GhButton.Home] = Keys.Home, [GhButton.End] = Keys.End,
        [GhButton.PageUp] = Keys.PageUp, [GhButton.PageDown] = Keys.PageDown,
        [GhButton.Up] = Keys.Up, [GhButton.Down] = Keys.Down, [GhButton.Left] = Keys.Left, [GhButton.Right] = Keys.Right,
        [GhButton.LeftShift] = Keys.LeftShift, [GhButton.RightShift] = Keys.RightShift,
        [GhButton.LeftControl] = Keys.LeftControl, [GhButton.RightControl] = Keys.RightControl,
        [GhButton.LeftAlt] = Keys.LeftAlt, [GhButton.RightAlt] = Keys.RightAlt,
        [GhButton.OemTilde] = Keys.OemTilde, [GhButton.OemMinus] = Keys.OemMinus, [GhButton.OemPlus] = Keys.OemPlus,
        [GhButton.OemOpenBrackets] = Keys.OemOpenBrackets, [GhButton.OemCloseBrackets] = Keys.OemCloseBrackets,
        [GhButton.OemSemicolon] = Keys.OemSemicolon, [GhButton.OemQuotes] = Keys.OemQuotes,
        [GhButton.OemComma] = Keys.OemComma, [GhButton.OemPeriod] = Keys.OemPeriod,
        [GhButton.OemQuestion] = Keys.OemQuestion, [GhButton.OemPipe] = Keys.OemPipe,
    };

    private static readonly Dictionary<Keys, GhButton> KeyToButton = BuildReverseKeyMap();

    private static readonly (GhButton Gh, Buttons Pad)[] GamepadMappings =
    {
        (GhButton.ControllerA, Buttons.A),
        (GhButton.ControllerB, Buttons.B),
        (GhButton.ControllerX, Buttons.X),
        (GhButton.ControllerY, Buttons.Y),
        (GhButton.ControllerBack, Buttons.Back),
        (GhButton.ControllerStart, Buttons.Start),
        (GhButton.LeftShoulder, Buttons.LeftShoulder),
        (GhButton.RightShoulder, Buttons.RightShoulder),
        (GhButton.LeftTrigger, Buttons.LeftTrigger),
        (GhButton.RightTrigger, Buttons.RightTrigger),
        (GhButton.LeftStick, Buttons.LeftStick),
        (GhButton.RightStick, Buttons.RightStick),
        (GhButton.DPadUp, Buttons.DPadUp),
        (GhButton.DPadDown, Buttons.DPadDown),
        (GhButton.DPadLeft, Buttons.DPadLeft),
        (GhButton.DPadRight, Buttons.DPadRight),
    };

    private readonly HashSet<GhButton> _prevDown = new();
    private readonly HashSet<GhButton> _currDown = new();
    private readonly HashSet<GhButton> _suppressed = new();
    private readonly List<GhButton> _pressedThisTick = new();
    private readonly List<GhButton> _releasedThisTick = new();

    private static Dictionary<Keys, GhButton> BuildReverseKeyMap()
    {
        var map = new Dictionary<Keys, GhButton>(ButtonToKey.Count);
        foreach (var kv in ButtonToKey)
            map[kv.Value] = kv.Key;
        return map;
    }

    public bool IsDown(GhButton button)
    {
        if (button == GhButton.None) return false;
        return _currDown.Contains(button) && !_suppressed.Contains(button);
    }

    public void Suppress(GhButton button)
    {
        if (button == GhButton.None) return;
        _suppressed.Add(button);
    }

    public GhCursorPosition GetCursorPosition()
    {
        try
        {
            float sx = Game1.getMouseX(true);
            float sy = Game1.getMouseY(true);
            float ax = Game1.getMouseX(false) + Game1.viewport.X;
            float ay = Game1.getMouseY(false) + Game1.viewport.Y;
            int tx = (int)Math.Floor(ax / Game1.tileSize);
            int ty = (int)Math.Floor(ay / Game1.tileSize);
            Vector2 grab = Game1.player != null ? Game1.player.GetGrabTile() : new Vector2(tx, ty);
            return new GhCursorPosition
            {
                ScreenX = sx,
                ScreenY = sy,
                AbsoluteX = ax,
                AbsoluteY = ay,
                TileX = tx,
                TileY = ty,
                GrabTileX = (int)grab.X,
                GrabTileY = (int)grab.Y
            };
        }
        catch
        {
            return new GhCursorPosition();
        }
    }

    public void UpdateAndDispatch(GameHubEventBus events)
    {
        _currDown.Clear();

        KeyboardState kb = Keyboard.GetState();
        foreach (Keys k in kb.GetPressedKeys())
        {
            if (KeyToButton.TryGetValue(k, out GhButton btn))
                _currDown.Add(btn);
        }

        MouseState ms = Mouse.GetState();
        if (ms.LeftButton == ButtonState.Pressed) _currDown.Add(GhButton.MouseLeft);
        if (ms.RightButton == ButtonState.Pressed) _currDown.Add(GhButton.MouseRight);
        if (ms.MiddleButton == ButtonState.Pressed) _currDown.Add(GhButton.MouseMiddle);
        if (ms.XButton1 == ButtonState.Pressed) _currDown.Add(GhButton.MouseX1);
        if (ms.XButton2 == ButtonState.Pressed) _currDown.Add(GhButton.MouseX2);

        GamePadState gp = GamePad.GetState(Game1.playerOneIndex);
        if (gp.IsConnected)
        {
            foreach (var (gh, pad) in GamepadMappings)
            {
                if (gp.IsButtonDown(pad))
                    _currDown.Add(gh);
            }
        }

        // Clear suppressions for buttons that have been physically released.
        if (_suppressed.Count > 0)
            _suppressed.RemoveWhere(b => !_currDown.Contains(b));

        _pressedThisTick.Clear();
        _releasedThisTick.Clear();

        foreach (GhButton b in _currDown)
        {
            if (!_prevDown.Contains(b))
                _pressedThisTick.Add(b);
        }
        foreach (GhButton b in _prevDown)
        {
            if (!_currDown.Contains(b))
                _releasedThisTick.Add(b);
        }

        _prevDown.Clear();
        foreach (GhButton b in _currDown)
            _prevDown.Add(b);

        if (_pressedThisTick.Count == 0 && _releasedThisTick.Count == 0)
            return;

        GhCursorPosition cursor = GetCursorPosition();

        foreach (GhButton b in _pressedThisTick)
        {
            events.RaiseButtonPressed(new GhButtonEventArgs
            {
                Button = b,
                Cursor = cursor,
                IsPressed = true
            });
        }

        foreach (GhButton b in _releasedThisTick)
        {
            events.RaiseButtonReleased(new GhButtonEventArgs
            {
                Button = b,
                Cursor = cursor,
                IsPressed = false
            });
        }
    }

    public KeyboardState FilterKeyboardState(KeyboardState state)
    {
        if (_suppressed.Count == 0) return state;

        Keys[] pressed = state.GetPressedKeys();
        if (pressed.Length == 0) return state;

        List<Keys>? kept = null;
        for (int i = 0; i < pressed.Length; i++)
        {
            Keys k = pressed[i];
            bool suppress = KeyToButton.TryGetValue(k, out GhButton btn) && _suppressed.Contains(btn);
            if (suppress)
            {
                if (kept == null)
                {
                    kept = new List<Keys>(pressed.Length - 1);
                    for (int j = 0; j < i; j++) kept.Add(pressed[j]);
                }
            }
            else if (kept != null)
            {
                kept.Add(k);
            }
        }

        if (kept == null) return state;
        return new KeyboardState(kept.ToArray(), state.CapsLock, state.NumLock);
    }

    public MouseState FilterMouseState(MouseState state)
    {
        if (_suppressed.Count == 0) return state;

        ButtonState left = _suppressed.Contains(GhButton.MouseLeft) ? ButtonState.Released : state.LeftButton;
        ButtonState right = _suppressed.Contains(GhButton.MouseRight) ? ButtonState.Released : state.RightButton;
        ButtonState mid = _suppressed.Contains(GhButton.MouseMiddle) ? ButtonState.Released : state.MiddleButton;
        ButtonState x1 = _suppressed.Contains(GhButton.MouseX1) ? ButtonState.Released : state.XButton1;
        ButtonState x2 = _suppressed.Contains(GhButton.MouseX2) ? ButtonState.Released : state.XButton2;

        if (left == state.LeftButton && right == state.RightButton && mid == state.MiddleButton
            && x1 == state.XButton1 && x2 == state.XButton2)
            return state;

        return new MouseState(
            state.X, state.Y, state.ScrollWheelValue,
            left, mid, right, x1, x2,
            state.HorizontalScrollWheelValue);
    }

    public GamePadState FilterGamePadState(GamePadState state)
    {
        if (_suppressed.Count == 0 || !state.IsConnected) return state;

        bool changed = false;
        Buttons mask = 0;
        foreach (var (gh, pad) in GamepadMappings)
        {
            if (state.IsButtonDown(pad))
            {
                if (_suppressed.Contains(gh))
                    changed = true;
                else
                    mask |= pad;
            }
        }

        if (!changed) return state;

        float lt = _suppressed.Contains(GhButton.LeftTrigger) ? 0f : state.Triggers.Left;
        float rt = _suppressed.Contains(GhButton.RightTrigger) ? 0f : state.Triggers.Right;
        var dpad = new GamePadDPad(
            _suppressed.Contains(GhButton.DPadUp) ? ButtonState.Released : state.DPad.Up,
            _suppressed.Contains(GhButton.DPadDown) ? ButtonState.Released : state.DPad.Down,
            _suppressed.Contains(GhButton.DPadLeft) ? ButtonState.Released : state.DPad.Left,
            _suppressed.Contains(GhButton.DPadRight) ? ButtonState.Released : state.DPad.Right);

        return new GamePadState(
            state.ThumbSticks,
            new GamePadTriggers(lt, rt),
            new GamePadButtons(mask),
            dpad);
    }
}
