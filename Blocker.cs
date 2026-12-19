using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PeripeteiaModConfigurator;

/// <summary>
/// Opening and closing the menu, and keeping the game (and other mods) from reacting to the keys and mouse used in it.
/// While it's open:
///  - the game's controls read nothing: its Keybind (down/justNowDown/justNowUp, GetKey*Virt) and Axisbind
///    (getValue/digitalOnly/digitalAndAnalog) are answered "not pressed" / 0, so typing a value doesn't walk, jump
///    or open the pause menu;
///  - Unity's Input.GetKey*/GetMouseButton*/GetAxis* answer "not pressed" too, for other mods that read keys
///    directly (the dodge key, the sabre's block buttons...); the menu itself reads with Bypass set;
///  - the mouse is free (the game's own CameraPivot.FreeMouse/LockLook lists, and the cursor kept unlocked), the
///    player can't shoot (PlayerShootScript.cantShoot), and the game is paused (PauseGame).
/// Blocking lasts one frame past closing, so the Esc that closed the menu doesn't also open the game's pause menu.
/// </summary>
internal static class Blocker
{
    public static bool Open { get; private set; }

    /// <summary>The menu itself is reading the keyboard and mouse.</summary>
    public static bool Bypass;

    private static int _closedFrame = -100;
    private static Harmony _harmony;
    private static CameraPivot _cam;
    private static PlayerShootScript _shoot;
    private static float _pausedFrom = -1f;
    // The game's UI clicks, switched off while the menu is open. Every UI event system is switched off (UnityExplorer
    // brings its own), and on closing the one that was in charge is put first again: Unity only runs the first.
    private static readonly System.Collections.Generic.List<EventSystem> _events = new();
    private static EventSystem _eventsFirst;
    private static bool _eventsLogged;

    public static bool Blocking => Open || Time.frameCount <= _closedFrame + 1;

    private static bool BlockUnityInput => Blocking && !Bypass;

    // ------------------------------------------------------------------ hooks

    public static void Patch()
    {
        _harmony = new Harmony(Plugin.Guid);
        int game = 0, unity = 0;

        var bind = new HarmonyMethod(typeof(Blocker), nameof(BindPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "down", "justNowDown", "justNowUp" })
            if (TryPatch(AccessTools.Method(typeof(Keybind), n, Type.EmptyTypes), bind)) game++;
        foreach (var n in new[] { "GetKeyVirt", "GetKeyDownVirt", "GetKeyUpVirt" })
            if (TryPatch(AccessTools.Method(typeof(Keybind), n, new[] { typeof(KeyCode) }), bind)) game++;
        var axis = new HarmonyMethod(typeof(Blocker), nameof(AxisPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "getValue", "digitalOnly", "digitalAndAnalog" })
            if (TryPatch(AccessTools.Method(typeof(Axisbind), n, Type.EmptyTypes), axis)) game++;

        var key = new HarmonyMethod(typeof(Blocker), nameof(InputPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "GetKey", "GetKeyDown", "GetKeyUp" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(KeyCode) }), key)) unity++;
        foreach (var n in new[] { "GetMouseButton", "GetMouseButtonDown", "GetMouseButtonUp" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(int) }), key)) unity++;
        var axisIn = new HarmonyMethod(typeof(Blocker), nameof(InputAxisPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "GetAxis", "GetAxisRaw" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(string) }), axisIn)) unity++;

        bool cursor = TryPatch(typeof(Cursor).GetProperty(nameof(Cursor.lockState))?.GetSetMethod(),
                          new HarmonyMethod(typeof(Blocker), nameof(LockStatePrefix)))
                      & TryPatch(typeof(Cursor).GetProperty(nameof(Cursor.visible))?.GetSetMethod(),
                          new HarmonyMethod(typeof(Blocker), nameof(VisiblePrefix)));

        Plugin.L.LogInfo($"Input hooks: game controls {game}/9, Unity input {unity}/8, cursor {cursor}");
    }

    private static bool TryPatch(MethodBase method, HarmonyMethod prefix)
    {
        if (method == null) return false;
        try
        {
            _harmony.Patch(method, prefix);
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogWarning($"Could not hook {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
            return false;
        }
    }

    private static bool BindPrefix(ref bool __result)
    {
        if (!Blocking) return true;
        __result = false;
        return false;
    }

    private static bool AxisPrefix(ref float __result)
    {
        if (!Blocking) return true;
        __result = 0f;
        return false;
    }

    private static bool InputPrefix(ref bool __result)
    {
        if (!BlockUnityInput) return true;
        __result = false;
        return false;
    }

    private static bool InputAxisPrefix(ref float __result)
    {
        if (!BlockUnityInput) return true;
        __result = 0f;
        return false;
    }

    private static void LockStatePrefix(ref CursorLockMode value)
    {
        if (Open) value = CursorLockMode.None;
    }

    private static void VisiblePrefix(ref bool value)
    {
        if (Open) value = true;
    }

    // ------------------------------------------------------------------ open / close


    public static void SetOpen(bool open)
    {
        if (open == Open) return;
        if (open)
        {
            Catalog.Refresh();
            Window.OnOpen();
            Open = true;
            Grab();
        }
        else
        {
            Window.OnClose();
            Open = false;
            _closedFrame = Time.frameCount;
            Release();
        }
        if (Util.Alive(Plugin.Window)) Plugin.Window.enabled = open;
    }

    private static void Grab()
    {
        var key = Plugin.Root;
        try
        {
            var pm = Player();
            if (pm is not null)
            {
                var cam = pm.camPivot;
                if (Util.Alive(cam))
                {
                    cam.FreeMouse(key);
                    cam.LockLook(key);
                    _cam = cam;
                }
                var sh = pm.playerShoot;
                if (Util.Alive(sh))
                {
                    sh.cantShoot(key);
                    _shoot = sh;
                }
            }
        }
        catch (Exception e) { Util.Warn("open", e); }
        if (Plugin.PauseGame.Value && Time.timeScale > 0f)
        {
            _pausedFrom = Time.timeScale;
            Time.timeScale = 0f;
        }
        try
        {
            // Clicks in this window must not also press the game's menu buttons behind it.
            _eventsFirst = EventSystem.current;
            foreach (var es in UnityEngine.Object.FindObjectsOfType<EventSystem>())
            {
                if (!Util.Alive(es) || !es.enabled) continue;
                es.enabled = false;
                _events.Add(es);
            }
            if (!_eventsLogged)
            {
                _eventsLogged = true;
                Plugin.L.LogInfo($"UI event systems paused while open: {string.Join(", ", _events.ConvertAll(es => es.name))} (in charge: {(Util.Alive(_eventsFirst) ? _eventsFirst.name : "none")})");
            }
        }
        catch (Exception e) { Util.Warn("ui off", e); }
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private static void Release()
    {
        var key = Plugin.Root;
        try
        {
            if (Util.Alive(_cam))
            {
                _cam.LockMouse(key);
                _cam.UnlockLook(key);
            }
            if (Util.Alive(_shoot)) _shoot.allowShoot(key);
            if (_pausedFrom > 0f && Time.timeScale == 0f) Time.timeScale = _pausedFrom;
            // Back in gameplay (not the main menu or the game's own pause menu): hand the mouse back to the camera.
            if (Player() is not null && Time.timeScale > 0f)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
        catch (Exception e) { Util.Warn("close", e); }
        finally
        {
            _cam = null;
            _shoot = null;
            try
            {
                foreach (var es in _events)
                    if (Util.Alive(es)) es.enabled = true;
                if (Util.Alive(_eventsFirst) && _eventsFirst.enabled) EventSystem.current = _eventsFirst;
            }
            catch (Exception e) { Util.Warn("ui on", e); }
            _events.Clear();
            _eventsFirst = null;
            _pausedFrom = -1f;
        }
    }

    public static void LateTick()
    {
        if (!Open) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private static PlayerMovement Player()
    {
        try
        {
            foreach (var pm in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
                if (Util.Alive(pm) && !pm.onMainMenu) return pm;
        }
        catch { }
        return null;
    }
}
