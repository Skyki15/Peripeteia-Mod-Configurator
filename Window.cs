using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PeripeteiaModConfigurator;

/// <summary>Always-on component: the hotkey and the menu's input.</summary>
public class McmController : MonoBehaviour
{
    public McmController(IntPtr ptr) : base(ptr) { }

    public void Update()
    {
        try
        {
            // Opened only by the Mod Configurator button on the game's menus (no key since 1.1.0).
            if (Blocker.Open) Window.HandleInput();
        }
        catch (Exception e) { Util.Warn("update", e); }
        try { MenuButton.Tick(); }
        catch (Exception e) { Util.Warn("menu button", e); }
    }

    public void LateUpdate()
    {
        try { Blocker.LateTick(); }
        catch (Exception e) { Util.Warn("late", e); }
    }
}

/// <summary>Paints the menu (only enabled while it's open).</summary>
public class McmWindow : MonoBehaviour
{
    public McmWindow(IntPtr ptr) : base(ptr) { }

    public void OnGUI() => Window.Paint();
}

/// <summary>
/// The menu. This game build was stripped of most of Unity's IMGUI (layout groups, scroll views, sliders, text
/// fields, DrawTexture, and its click handling), so - like the cheat menu - Unity's GUI is only used to PAINT, during
/// the Repaint event, with labels on colored backgrounds. Clicks, dragging, scrolling and typing are handled from the
/// raw keyboard and mouse in Update, hit-testing what was painted last frame.
///
/// Left: the mods (with a search box that also searches settings). Right: the selected mod's settings by section,
/// one row each: a switch (on/off), a slider with a value box (numbers with a range), a value box with -/+ (other
/// numbers), arrows to step through the choices (enums, lists), a key button (press a key; Esc = none), or a text box.
/// Below them, what the setting under the mouse does, its default and range, and other users of a key.
/// </summary>
internal static class Window
{
    private const float W = 1000f, H = 660f, Pad = 12f, TitleH = 30f, LeftW = 250f, ModRowH = 28f, LineH = 30f;
    private const float DescH = 110f, ScrollW = 14f, NameW = 300f, DefaultW = 64f;

    private static Vector2 _pos;
    private static bool _placed;
    private static Vector2 _mouse;
    private static bool _dragWindow, _dragThumb;
    private static Vector2 _dragOffset;

    private static string _query = "";
    private static bool _searchFocus;
    private static int _modIndex;
    private static string _modGuid = "";
    private static int _modTop, _modMaxTop, _lineTop, _lineMaxTop;
    private static Rect _modList, _lineList, _lineTrack;

    private static Setting _hover, _edit, _capture, _drag;
    private static string _editText = "";
    private static Rect _dragTrack;
    private static bool _dragSaveWas;

    private static string _flash = "", _confirmGuid = "";
    private static float _flashUntil, _confirmUntil;

    private struct Click
    {
        public Rect R;
        public Action Do;
    }

    private struct SliderHit
    {
        public Rect Track;
        public Setting S;
    }

    private struct BoxHit
    {
        public Rect R;
        public Setting S; // null: the search box
    }

    private struct Line
    {
        public string Header;
        public Setting S;
    }

    private static readonly List<Click> Clicks = new();
    private static readonly List<SliderHit> Sliders = new();
    private static readonly List<BoxHit> Boxes = new();
    private static readonly List<ModEntry> Shown = new();
    private static readonly List<Line> Lines = new();
    private static readonly List<string> Sections = new();
    private static KeyCode[] _keys;

    public static bool Capturing => _capture != null;

    public static void Flash(string message)
    {
        _flash = message;
        _flashUntil = Time.unscaledTime + 5f;
    }

    public static void OnOpen()
    {
        _hover = _edit = _capture = _drag = null;
        _searchFocus = _dragWindow = _dragThumb = false;
    }

    public static void OnClose()
    {
        if (_edit != null) Commit();
        EndDrag();
        _capture = null;
        _searchFocus = false;
    }

    private static float Scale() =>
        Mathf.Clamp(Screen.height / 1080f, 0.75f, 3f) * Mathf.Clamp(Plugin.UiScale.Value, 0.5f, 2.5f);

    private static Vector2 MouseGui(float s)
    {
        var m = Input.mousePosition;
        return new Vector2(m.x / s, (Screen.height - m.y) / s);
    }

    // ------------------------------------------------------------------ input (Update)

    public static void HandleInput()
    {
        Blocker.Bypass = true;
        try { ReadInput(); }
        catch (Exception e) { Util.Warn("input", e); }
        finally { Blocker.Bypass = false; }
    }

    private static void ReadInput()
    {
        float s = Scale();
        var m = MouseGui(s);

        if (_capture != null)
        {
            CaptureKey();
            return;
        }
        if (_edit != null || _searchFocus) Type();
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            Blocker.SetOpen(false);
            return;
        }

        if (Input.GetMouseButtonDown(0)) Press(m);
        if (!Input.GetMouseButton(0))
        {
            EndDrag();
            _dragWindow = _dragThumb = false;
        }
        if (_dragWindow)
        {
            _pos = m - _dragOffset;
            _pos.x = Mathf.Clamp(_pos.x, 0f, Mathf.Max(0f, Screen.width / s - W));
            _pos.y = Mathf.Clamp(_pos.y, 0f, Mathf.Max(0f, Screen.height / s - 60f));
        }
        if (_drag != null) SlideTo(m.x);
        if (_dragThumb && _lineTrack.height > 0f)
            _lineTop = Mathf.Clamp(Mathf.RoundToInt((m.y - _lineTrack.y) / _lineTrack.height * _lineMaxTop), 0, _lineMaxTop);

        float wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f)
        {
            if (_modList.Contains(m)) _modTop = Mathf.Clamp(_modTop - Math.Sign(wheel) * 2, 0, _modMaxTop);
            else if (_lineList.Contains(m)) _lineTop = Mathf.Clamp(_lineTop - Math.Sign(wheel) * 3, 0, _lineMaxTop);
        }
    }

    private static void Press(Vector2 m)
    {
        if (new Rect(_pos.x, _pos.y, W, TitleH).Contains(m))
        {
            _dragWindow = true;
            _dragOffset = m - _pos;
            return;
        }
        foreach (var b in Boxes)
        {
            if (!b.R.Contains(m)) continue;
            if (b.S == null)
            {
                if (_edit != null) Commit();
                _searchFocus = true;
            }
            else if (b.S != _edit)
            {
                if (_edit != null) Commit();
                _searchFocus = false;
                BeginEdit(b.S);
            }
            return;
        }
        // Clicking anywhere else finishes typing.
        if (_edit != null) Commit();
        _searchFocus = false;

        foreach (var sl in Sliders)
        {
            if (!sl.Track.Contains(m)) continue;
            BeginDrag(sl.S, sl.Track);
            SlideTo(m.x);
            return;
        }
        if (_lineMaxTop > 0 && _lineTrack.Contains(m))
        {
            _dragThumb = true;
            return;
        }
        for (int i = Clicks.Count - 1; i >= 0; i--)
        {
            if (!Clicks[i].R.Contains(m)) continue;
            try { Clicks[i].Do(); }
            catch (Exception e) { Util.Warn("click", e); }
            return;
        }
    }

    /// <summary>Typing into the search box or a value box (Input.inputString: the characters typed this frame).</summary>
    private static void Type()
    {
        foreach (char c in Input.inputString ?? "")
        {
            if (c == '\b')
            {
                if (_searchFocus)
                {
                    if (_query.Length > 0) _query = _query.Substring(0, _query.Length - 1);
                }
                else if (_editText.Length > 0) _editText = _editText.Substring(0, _editText.Length - 1);
            }
            else if (c == '\n' || c == '\r')
            {
                if (_searchFocus) _searchFocus = false;
                else Commit();
                return;
            }
            else if (!char.IsControl(c))
            {
                if (_searchFocus)
                {
                    if (_query.Length < 40)
                    {
                        _query += c;
                        _modTop = _lineTop = 0;
                    }
                }
                else if (_editText.Length < 200) _editText += c;
            }
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (_searchFocus)
            {
                if (_query.Length > 0) _query = "";
                else _searchFocus = false;
            }
            else _edit = null; // typed value dropped
        }
    }

    private static void BeginEdit(Setting s)
    {
        _edit = s;
        var v = s.Entry.BoxedValue;
        _editText = s.Entry.SettingType == typeof(string) ? v as string ?? "" : Catalog.Format(s, v);
    }

    private static void Commit()
    {
        var s = _edit;
        _edit = null;
        if (s == null) return;
        if (!Catalog.SetText(s, _editText)) Flash($"\"{_editText}\" isn't a valid value for {s.Label}.");
    }

    private static void BeginDrag(Setting s, Rect track)
    {
        _drag = s;
        _dragTrack = track;
        var cfg = s.Mod.Config;
        _dragSaveWas = cfg.SaveOnConfigSet;
        cfg.SaveOnConfigSet = false; // live while dragging, saved once on release
    }

    private static void SlideTo(float x)
    {
        var s = _drag;
        if (s == null || _dragTrack.width <= 0f) return;
        double t = Mathf.Clamp01((x - _dragTrack.x) / _dragTrack.width);
        double v = s.Min + t * (s.Max - s.Min);
        if (s.Step > 0) v = s.Min + Math.Round((v - s.Min) / s.Step) * s.Step;
        Catalog.SetNumber(s, v, save: false);
    }

    private static void EndDrag()
    {
        var s = _drag;
        if (s == null) return;
        _drag = null;
        try
        {
            var cfg = s.Mod.Config;
            cfg.SaveOnConfigSet = _dragSaveWas;
            cfg.Save();
        }
        catch (Exception e) { Util.Warn("save", e); }
    }

    /// <summary>Binding a key: the next key pressed (Esc = no key; a click cancels).</summary>
    private static void CaptureKey()
    {
        _keys ??= Enum.GetValues(typeof(KeyCode)).Cast<KeyCode>()
            .Where(k => k != KeyCode.None && k != KeyCode.Escape && k != KeyCode.Mouse0 && k != KeyCode.Mouse1 && k < KeyCode.JoystickButton0)
            .Distinct().ToArray();
        var s = _capture;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Catalog.Set(s, KeyCode.None);
            _capture = null;
            return;
        }
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
        {
            _capture = null;
            return;
        }
        foreach (var k in _keys)
        {
            if (!Input.GetKeyDown(k)) continue;
            Catalog.Set(s, k);
            _capture = null;
            var users = Catalog.KeyUsers(s, k);
            if (users.Count > 0) Flash($"{k} is also used by {string.Join(", ", users)}.");
            return;
        }
    }

    // ------------------------------------------------------------------ painting (OnGUI, Repaint only)

    public static void Paint()
    {
        if (!Blocker.Open) return;
        var ev = Event.current;
        if (ev == null || ev.type != EventType.Repaint) return;
        try
        {
            Styles.Ensure();
            float s = Scale();
            if (!_placed)
            {
                _placed = true;
                _pos = new Vector2(Mathf.Max(0f, (Screen.width / s - W) / 2f), Mathf.Max(0f, (Screen.height / s - H) / 2f));
            }
            _mouse = MouseGui(s);
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));
            Clicks.Clear();
            Sliders.Clear();
            Boxes.Clear();
            Draw();
            GUI.matrix = prev;
        }
        catch (Exception e) { Util.Warn("paint", e); }
    }

    private static Rect R(float x, float y, float w, float h) => new(_pos.x + x, _pos.y + y, w, h);

    private static void Draw()
    {
        GUI.Label(R(0f, 0f, W, H), "", Styles.WindowBg);
        GUI.Label(R(0f, 0f, W, TitleH), "PERIPETEIA MOD CONFIGURATOR", Styles.Title);
        GUI.Label(R(W - 360f, 0f, 350f, TitleH), "Esc = close   ·   drag here to move", Styles.TitleHint);

        Shown.Clear();
        foreach (var m in Catalog.Mods)
            if (_query.Length == 0 || Catalog.Matches(m, _query)) Shown.Add(m);
        int found = Shown.FindIndex(m => m.Guid == _modGuid);
        _modIndex = found >= 0 ? found : 0;
        if (Shown.Count > 0) _modGuid = Shown[_modIndex].Guid;

        DrawModList(R(Pad, TitleH + 10f, LeftW, H - TitleH - 10f - Pad));
        float rx = Pad + LeftW + Pad;
        var right = R(rx, TitleH + 10f, W - rx - Pad, H - TitleH - 10f - Pad);
        _hover = null;
        if (Shown.Count == 0)
        {
            _lineList = _lineTrack = Rect.zero;
            GUI.Label(new Rect(right.x, right.y, right.width, 24f),
                _query.Length > 0 ? "Nothing matches your search." : "No mods found.", Styles.Dim);
            DrawDescription(new Rect(right.x, right.yMax - DescH, right.width, DescH));
            return;
        }
        DrawMod(Shown[_modIndex], right);
    }

    private static void DrawModList(Rect area)
    {
        var search = new Rect(area.x, area.y, area.width, 26f);
        bool focus = _searchFocus;
        if (_query.Length == 0 && !focus) GUI.Label(search, "Search mods and settings...", search.Contains(_mouse) ? Styles.BoxHover : Styles.BoxEmpty);
        else GUI.Label(search, _query + Caret(focus), focus ? Styles.BoxFocus : Styles.Box);
        Boxes.Add(new BoxHit { R = search, S = null });

        var list = new Rect(area.x, area.y + 34f, area.width, area.height - 34f);
        _modList = list;
        int visible = Mathf.Max(1, (int)(list.height / ModRowH));
        _modMaxTop = Mathf.Max(0, Shown.Count - visible);
        _modTop = Mathf.Clamp(_modTop, 0, _modMaxTop);
        float rowW = list.width - (_modMaxTop > 0 ? ScrollW + 4f : 0f);
        for (int k = 0; k < visible && _modTop + k < Shown.Count; k++)
        {
            int i = _modTop + k;
            var mod = Shown[i];
            var r = new Rect(list.x, list.y + k * ModRowH, rowW, ModRowH - 3f);
            bool on = i == _modIndex;
            string label = mod.Settings.Count == 0 ? mod.Name + "  ·  no settings" : mod.Name;
            Button(r, label, () =>
            {
                if (_edit != null) Commit();
                _modGuid = mod.Guid;
                _lineTop = 0;
            }, on ? Styles.ModOn : Styles.ModOff, on ? Styles.ModOn : Styles.ModHover);
        }
        if (_modMaxTop > 0) ScrollBar(new Rect(list.xMax - ScrollW, list.y, ScrollW, visible * ModRowH), _modTop, _modMaxTop, visible, Shown.Count);
    }

    private static void DrawMod(ModEntry mod, Rect area)
    {
        float bx = area.xMax - 336f;
        GUI.Label(new Rect(area.x, area.y, bx - area.x - 8f, 24f), mod.Version.Length > 0 ? $"{mod.Name}   v{mod.Version}" : mod.Name, Styles.ModTitle);
        GUI.Label(new Rect(area.x, area.y + 24f, bx - area.x - 8f, 18f), mod.File.Length > 0 ? $"{mod.File}   ·   {mod.Guid}" : mod.Guid, Styles.Dim);
        if (mod.Config != null && mod.Settings.Count > 0)
        {
            Button(new Rect(bx, area.y + 4f, 108f, 26f), "Undo changes", () => UndoMod(mod));
            bool confirm = Time.unscaledTime < _confirmUntil && _confirmGuid == mod.Guid;
            Button(new Rect(bx + 114f, area.y + 4f, 108f, 26f), confirm ? "Click to confirm" : "All to default", () => ResetMod(mod),
                confirm ? Styles.Danger : null, confirm ? Styles.Danger : null);
            Button(new Rect(bx + 228f, area.y + 4f, 108f, 26f), "Reload file", () => ReloadMod(mod));
        }

        BuildLines(mod);
        var desc = new Rect(area.x, area.yMax - DescH, area.width, DescH);
        var list = new Rect(area.x, area.y + 52f, area.width, desc.y - 8f - (area.y + 52f));
        _lineList = list;
        int visible = Mathf.Max(1, (int)(list.height / LineH));
        _lineMaxTop = Mathf.Max(0, Lines.Count - visible);
        _lineTop = Mathf.Clamp(_lineTop, 0, _lineMaxTop);
        float rowW = list.width - (_lineMaxTop > 0 ? ScrollW + 6f : 0f);
        if (Lines.Count == 0)
            GUI.Label(new Rect(list.x, list.y, list.width, 24f),
                mod.Settings.Count == 0 ? "This mod has no settings." : "No settings of this mod match your search.", Styles.Dim);
        for (int k = 0; k < visible && _lineTop + k < Lines.Count; k++)
        {
            var line = Lines[_lineTop + k];
            var r = new Rect(list.x, list.y + k * LineH, rowW, LineH);
            if (line.S == null) GUI.Label(new Rect(r.x, r.y + 8f, r.width, r.height - 8f), line.Header.ToUpperInvariant(), Styles.Section);
            else DrawSetting(line.S, r, _lineTop + k);
        }
        _lineTrack = _lineMaxTop > 0
            ? ScrollBar(new Rect(list.xMax - ScrollW, list.y, ScrollW, visible * LineH), _lineTop, _lineMaxTop, visible, Lines.Count)
            : Rect.zero;
        DrawDescription(desc);
    }

    /// <summary>
    /// The selected mod's settings by section (in the order the mod made them, a "Debug" section always last),
    /// filtered by the search.
    /// </summary>
    private static void BuildLines(ModEntry mod)
    {
        Lines.Clear();
        Sections.Clear();
        foreach (var s in mod.Settings)
            if (!Sections.Contains(s.Section)) Sections.Add(s.Section);
        int debug = Sections.FindIndex(x => x.Trim().Equals("Debug", StringComparison.OrdinalIgnoreCase));
        if (debug >= 0)
        {
            var d = Sections[debug];
            Sections.RemoveAt(debug);
            Sections.Add(d);
        }
        bool all = _query.Length == 0 || Catalog.Contains(mod.Name, _query);
        foreach (var sec in Sections)
        {
            bool header = false;
            foreach (var s in mod.Settings)
            {
                if (s.Section != sec || (!all && !Catalog.SettingMatches(s, _query))) continue;
                if (!header)
                {
                    Lines.Add(new Line { Header = sec });
                    header = true;
                }
                Lines.Add(new Line { S = s });
            }
        }
    }

    private static void DrawSetting(Setting s, Rect r, int index)
    {
        bool hover = r.Contains(_mouse);
        if (hover) _hover = s;
        if (hover) GUI.Label(r, "", Styles.RowHover);
        else if (index % 2 == 1) GUI.Label(r, "", Styles.Row);
        bool isDefault = Catalog.IsDefault(s);
        GUI.Label(new Rect(r.x + 8f, r.y, NameW - 8f, r.height), s.Label, isDefault ? Styles.Name : Styles.NameChanged);
        var c = new Rect(r.x + NameW + 8f, r.y + 4f, r.width - NameW - 16f - DefaultW, r.height - 8f);
        switch (s.Kind)
        {
            case Kind.Bool: DrawBool(s, c); break;
            case Kind.Choice: DrawChoice(s, c); break;
            case Kind.Number: DrawNumber(s, c); break;
            case Kind.Key: DrawKey(s, c); break;
            default: ValueBox(s, c); break;
        }
        if (!isDefault)
            Button(new Rect(r.xMax - DefaultW, r.y + 5f, DefaultW - 4f, r.height - 10f), "Default", () => Catalog.ResetToDefault(s),
                Styles.Small, Styles.SmallHover);
    }

    private static void DrawBool(Setting s, Rect c)
    {
        bool v = s.Entry.BoxedValue is bool b && b;
        var hit = new Rect(c.x, c.y, Mathf.Min(c.width, 120f), c.height);
        bool hover = hit.Contains(_mouse);
        GUI.Label(new Rect(c.x, c.y + (c.height - 18f) / 2f, 18f, 18f), v ? "■" : "", v ? Styles.CheckOn : Styles.CheckOff);
        GUI.Label(new Rect(c.x + 26f, c.y, 90f, c.height), v ? "On" : "Off", v ? Styles.ValueOn : (hover ? Styles.ValueHover : Styles.Value));
        Clicks.Add(new Click { R = hit, Do = () => Catalog.Set(s, !v) });
    }

    private static void DrawChoice(Setting s, Rect c)
    {
        var v = s.Entry.BoxedValue;
        int i = Array.FindIndex(s.Choices, x => Equals(x, v));
        float w = Mathf.Min(c.width, 300f);
        Button(new Rect(c.x, c.y, 28f, c.height), "◄", () => StepChoice(s, i, -1));
        Button(new Rect(c.x + 32f, c.y, w - 64f, c.height), Catalog.Format(s, v), () => StepChoice(s, i, 1), Styles.ValueBox, Styles.ValueBoxHover);
        Button(new Rect(c.x + w - 28f, c.y, 28f, c.height), "►", () => StepChoice(s, i, 1));
    }

    private static void StepChoice(Setting s, int i, int d)
    {
        int n = s.Choices.Length;
        if (n == 0) return;
        int j = i < 0 ? 0 : ((i + d) % n + n) % n;
        Catalog.Set(s, s.Choices[j]);
    }

    private static void DrawNumber(Setting s, Rect c)
    {
        double v = Catalog.Number(s);
        if (s.HasRange)
        {
            const float boxW = 96f;
            var track = new Rect(c.x + 6f, c.y + c.height / 2f - 4f, c.width - boxW - 22f, 8f);
            float t = Mathf.Clamp01((float)((v - s.Min) / (s.Max - s.Min)));
            var hit = new Rect(track.x, c.y, track.width, c.height);
            bool active = _drag == s || hit.Contains(_mouse);
            GUI.Label(track, "", Styles.Track);
            GUI.Label(new Rect(track.x, track.y, track.width * t, track.height), "", Styles.Fill);
            GUI.Label(new Rect(track.x + track.width * t - 5f, c.y + 2f, 10f, c.height - 4f), "", active ? Styles.ThumbHover : Styles.Thumb);
            Sliders.Add(new SliderHit { Track = hit, S = s });
            ValueBox(s, new Rect(c.xMax - boxW, c.y, boxW, c.height));
        }
        else
        {
            double a = Math.Abs(v);
            double step = s.IsInt ? 1 : a >= 100 ? 10 : a >= 10 ? 1 : a >= 1 ? 0.1 : 0.01;
            // Rounded to the step's decimals and two more: a float setting read back as a double carries a little error
            // (3.6f is 3.5999999...), which repeated steps would pile up (4 saved as 3.9999995); finer typed-in values stay.
            int dec = s.IsInt ? 0 : step >= 1 ? 2 : step >= 0.1 ? 3 : 4;
            Button(new Rect(c.x, c.y, 28f, c.height), "-", () => Catalog.SetNumber(s, Math.Round(v - step, dec)));
            ValueBox(s, new Rect(c.x + 32f, c.y, 130f, c.height));
            Button(new Rect(c.x + 166f, c.y, 28f, c.height), "+", () => Catalog.SetNumber(s, Math.Round(v + step, dec)));
        }
    }

    private static void DrawKey(Setting s, Rect c)
    {
        var k = s.Entry.BoxedValue is KeyCode kc ? kc : KeyCode.None;
        bool capturing = _capture == s;
        bool clash = !capturing && k != KeyCode.None && Catalog.KeyUsers(s, k).Count > 0;
        var r = new Rect(c.x, c.y, Mathf.Min(c.width, 240f), c.height);
        string label = capturing ? "Press a key...   (Esc = none)" : Catalog.Format(s, k) + (clash ? "   (also used!)" : "");
        var style = capturing ? Styles.BoxFocus : clash ? Styles.Warn : Styles.ValueBox;
        Button(r, label, () =>
        {
            if (_edit != null) Commit();
            _capture = s;
        }, style, capturing || clash ? style : Styles.ValueBoxHover);
    }

    /// <summary>A box showing the value; click it to type a new one (Enter = done, Esc = drop).</summary>
    private static void ValueBox(Setting s, Rect r)
    {
        bool focus = _edit == s;
        string text = focus ? _editText + Caret(true) : Catalog.Format(s, s.Entry.BoxedValue);
        GUI.Label(r, text, focus ? Styles.BoxFocus : r.Contains(_mouse) ? Styles.BoxHover : Styles.Box);
        Boxes.Add(new BoxHit { R = r, S = s });
    }

    private static void DrawDescription(Rect r)
    {
        GUI.Label(r, "", Styles.Panel);
        var inner = new Rect(r.x + 10f, r.y + 6f, r.width - 20f, r.height - 12f);
        if (Time.unscaledTime < _flashUntil)
        {
            GUI.Label(new Rect(inner.x, inner.yMax - 18f, inner.width, 18f), _flash, Styles.Flash);
            inner.height -= 20f;
        }
        var s = _capture ?? _edit ?? _drag ?? _hover;
        if (s == null)
        {
            GUI.Label(inner, "Point at a setting to see what it does. Changes are saved to the mod's .cfg file right away; most mods use them " +
                             "immediately, a few only after the game restarts. \"Undo changes\" puts back what a mod had when you opened this menu.",
                Styles.Desc);
            return;
        }
        GUI.Label(new Rect(inner.x, inner.y, inner.width, 20f), $"{s.Label}      [{s.Section}]  {s.Key}", Styles.DescTitle);
        GUI.Label(new Rect(inner.x, inner.y + 22f, inner.width, inner.height - 44f),
            s.Description.Length > 0 ? s.Description : "(no description)", Styles.Desc);
        GUI.Label(new Rect(inner.x, inner.yMax - 20f, inner.width, 20f), Info(s), Styles.Info);
    }

    private static string Info(Setting s)
    {
        string text = "Default: " + Catalog.Format(s, s.Entry.DefaultValue);
        if (s.Kind == Kind.Number && s.HasRange) text += $"      Range: {Catalog.FormatNumber(s, s.Min)} to {Catalog.FormatNumber(s, s.Max)}";
        if (s.Kind == Kind.Choice && s.Choices.Length <= 12) text += "      Choices: " + string.Join(", ", s.Choices.Select(x => Catalog.Format(s, x)));
        if (s.Kind == Kind.Key && s.Entry.BoxedValue is KeyCode k)
        {
            var users = Catalog.KeyUsers(s, k);
            if (users.Count > 0) text += "      Also used by: " + string.Join(", ", users);
        }
        if (Catalog.Changed(s)) text += "      (changed since the menu opened)";
        return text;
    }

    // ------------------------------------------------------------------ mod actions

    private static void UndoMod(ModEntry mod)
    {
        int n = 0;
        foreach (var s in mod.Settings)
        {
            if (!Catalog.Changed(s)) continue;
            Catalog.Undo(s);
            n++;
        }
        Flash(n > 0 ? $"{mod.Name}: {n} change(s) undone." : $"{mod.Name}: nothing changed since the menu opened.");
    }

    private static void ResetMod(ModEntry mod)
    {
        if (!(Time.unscaledTime < _confirmUntil && _confirmGuid == mod.Guid))
        {
            _confirmGuid = mod.Guid;
            _confirmUntil = Time.unscaledTime + 3f;
            return;
        }
        _confirmUntil = 0f;
        int n = 0;
        foreach (var s in mod.Settings)
        {
            if (Catalog.IsDefault(s)) continue;
            Catalog.ResetToDefault(s);
            n++;
        }
        Flash($"{mod.Name}: {n} setting(s) back to default.");
    }

    private static void ReloadMod(ModEntry mod)
    {
        try
        {
            mod.Config?.Reload();
            Flash($"Reloaded {mod.File} from disk.");
        }
        catch (Exception e) { Flash($"Couldn't reload {mod.File}: {e.Message}"); }
    }

    // ------------------------------------------------------------------ small parts

    private static void Button(Rect r, string text, Action onClick, GUIStyle normal = null, GUIStyle hover = null)
    {
        normal ??= Styles.Button;
        hover ??= Styles.ButtonHover;
        GUI.Label(r, text, r.Contains(_mouse) ? hover : normal);
        Clicks.Add(new Click { R = r, Do = onClick });
    }

    private static Rect ScrollBar(Rect track, int top, int maxTop, int visible, int total)
    {
        GUI.Label(track, "", Styles.Track);
        float h = Mathf.Max(20f, track.height * visible / Mathf.Max(1, total));
        float y = track.y + (track.height - h) * top / Mathf.Max(1, maxTop);
        GUI.Label(new Rect(track.x + 2f, y, track.width - 4f, h), "", Styles.Thumb);
        return track;
    }

    private static string Caret(bool on) => on && (int)(Time.unscaledTime * 2f) % 2 == 0 ? "|" : "";
}

/// <summary>
/// Dark green styles, like the cheat menu: every part is a label with a colored background, since the game build's
/// IMGUI can't be relied on for more. Falls back to Unity's default look if anything fails.
/// </summary>
internal static class Styles
{
    public static GUIStyle WindowBg, Title, TitleHint, Panel, ModOn, ModOff, ModHover, ModTitle, Dim, Section, Row, RowHover,
        Name, NameChanged, Button, ButtonHover, Small, SmallHover, Danger, Value, ValueOn, ValueHover, ValueBox, ValueBoxHover,
        Box, BoxHover, BoxFocus, BoxEmpty, CheckOn, CheckOff, Track, Fill, Thumb, ThumbHover, Warn, Desc, DescTitle, Info, Flash;

    private static Texture2D _keepAlive;

    public static void Ensure()
    {
        if (WindowBg != null && Util.Alive(_keepAlive)) return;
        try
        {
            var green = new Color(0.45f, 1f, 0.55f);
            var text = new Color(0.86f, 0.92f, 0.87f);
            var dim = new Color(0.58f, 0.68f, 0.6f);
            var amber = new Color(1f, 0.83f, 0.4f);

            var bg = Tex(new Color(0.02f, 0.045f, 0.035f, 0.97f));
            _keepAlive = bg;
            var titleBg = Tex(new Color(0.04f, 0.09f, 0.06f, 1f));
            var panel = Tex(new Color(0.045f, 0.085f, 0.06f, 1f));
            var on = Tex(new Color(0.1f, 0.38f, 0.17f, 1f));
            var off = Tex(new Color(0.06f, 0.13f, 0.09f, 1f));
            var btn = Tex(new Color(0.08f, 0.2f, 0.12f, 1f));
            var btnHover = Tex(new Color(0.13f, 0.34f, 0.19f, 1f));
            var box = Tex(new Color(0.03f, 0.07f, 0.05f, 1f));
            var boxHover = Tex(new Color(0.06f, 0.14f, 0.09f, 1f));
            var boxFocus = Tex(new Color(0.09f, 0.26f, 0.14f, 1f));
            var check = Tex(new Color(0.1f, 0.18f, 0.13f, 1f));
            var checkOn = Tex(new Color(0.2f, 0.6f, 0.3f, 1f));
            var danger = Tex(new Color(0.45f, 0.12f, 0.08f, 1f));
            var warn = Tex(new Color(0.32f, 0.22f, 0.04f, 1f));

            WindowBg = Plain(bg);
            Title = Text(green, 15, TextAnchor.MiddleCenter, FontStyle.Bold, titleBg);
            TitleHint = Text(dim, 11, TextAnchor.MiddleRight, FontStyle.Normal, null);
            Panel = Plain(panel);

            ModOff = Text(text, 13, TextAnchor.MiddleLeft, FontStyle.Normal, off);
            ModOff.padding = Pad(10, 6, 0, 0);
            ModOff.clipping = TextClipping.Clip;
            ModHover = Text(Color.white, 13, TextAnchor.MiddleLeft, FontStyle.Normal, btnHover);
            ModHover.padding = Pad(10, 6, 0, 0);
            ModHover.clipping = TextClipping.Clip;
            ModOn = Text(Color.white, 13, TextAnchor.MiddleLeft, FontStyle.Bold, on);
            ModOn.padding = Pad(10, 6, 0, 0);
            ModOn.clipping = TextClipping.Clip;

            ModTitle = Text(green, 16, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Dim = Text(dim, 11, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Section = Text(green, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Row = Plain(Tex(new Color(1f, 1f, 1f, 0.03f)));
            RowHover = Plain(Tex(new Color(0.45f, 1f, 0.55f, 0.07f)));
            Name = Text(text, 13, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Name.clipping = TextClipping.Clip;
            NameChanged = Text(amber, 13, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            NameChanged.clipping = TextClipping.Clip;

            Button = Text(text, 12, TextAnchor.MiddleCenter, FontStyle.Normal, btn);
            ButtonHover = Text(Color.white, 12, TextAnchor.MiddleCenter, FontStyle.Normal, btnHover);
            Small = Text(dim, 11, TextAnchor.MiddleCenter, FontStyle.Normal, off);
            SmallHover = Text(Color.white, 11, TextAnchor.MiddleCenter, FontStyle.Normal, btnHover);
            Danger = Text(Color.white, 12, TextAnchor.MiddleCenter, FontStyle.Bold, danger);

            Value = Text(text, 13, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            ValueOn = Text(green, 13, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            ValueHover = Text(Color.white, 13, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            ValueBox = Text(text, 13, TextAnchor.MiddleCenter, FontStyle.Normal, box);
            ValueBox.clipping = TextClipping.Clip;
            ValueBoxHover = Text(Color.white, 13, TextAnchor.MiddleCenter, FontStyle.Normal, boxHover);
            ValueBoxHover.clipping = TextClipping.Clip;

            Box = Text(text, 13, TextAnchor.MiddleLeft, FontStyle.Normal, box);
            Box.padding = Pad(8, 6, 0, 0);
            Box.clipping = TextClipping.Clip;
            BoxHover = Text(Color.white, 13, TextAnchor.MiddleLeft, FontStyle.Normal, boxHover);
            BoxHover.padding = Pad(8, 6, 0, 0);
            BoxHover.clipping = TextClipping.Clip;
            BoxFocus = Text(Color.white, 13, TextAnchor.MiddleLeft, FontStyle.Normal, boxFocus);
            BoxFocus.padding = Pad(8, 6, 0, 0);
            BoxFocus.clipping = TextClipping.Clip;
            BoxEmpty = Text(dim, 12, TextAnchor.MiddleLeft, FontStyle.Italic, box);
            BoxEmpty.padding = Pad(8, 6, 0, 0);

            CheckOff = Text(text, 12, TextAnchor.MiddleCenter, FontStyle.Bold, check);
            CheckOn = Text(Color.white, 12, TextAnchor.MiddleCenter, FontStyle.Bold, checkOn);
            Track = Plain(Tex(new Color(0.04f, 0.09f, 0.06f, 1f)));
            Fill = Plain(Tex(new Color(0.16f, 0.45f, 0.24f, 1f)));
            Thumb = Plain(Tex(new Color(0.3f, 0.75f, 0.4f, 1f)));
            ThumbHover = Plain(Tex(new Color(0.55f, 1f, 0.65f, 1f)));
            Warn = Text(amber, 13, TextAnchor.MiddleCenter, FontStyle.Bold, warn);
            Warn.clipping = TextClipping.Clip;

            Desc = Text(text, 12, TextAnchor.UpperLeft, FontStyle.Normal, null);
            Desc.wordWrap = true;
            Desc.clipping = TextClipping.Clip;
            DescTitle = Text(green, 13, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            DescTitle.clipping = TextClipping.Clip;
            Info = Text(dim, 11, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Info.clipping = TextClipping.Clip;
            Flash = Text(amber, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Flash.clipping = TextClipping.Clip;
        }
        catch (Exception e)
        {
            Util.Warn("styles", e);
            WindowBg = Title = Panel = ModOn = ModOff = ModHover = Row = RowHover = Button = ButtonHover = Small = SmallHover = Danger =
                ValueBox = ValueBoxHover = Box = BoxHover = BoxFocus = BoxEmpty = CheckOn = CheckOff = Track = Fill = Thumb = ThumbHover =
                    Warn = GUI.skin.box;
            TitleHint = ModTitle = Dim = Section = Name = NameChanged = Value = ValueOn = ValueHover = Desc = DescTitle = Info = Flash =
                GUI.skin.label;
        }
    }

    private static GUIStyle Text(Color color, int size, TextAnchor align, FontStyle font, Texture2D background)
    {
        var s = new GUIStyle(GUI.skin.label);
        s.normal.textColor = color;
        s.fontSize = size;
        s.alignment = align;
        s.fontStyle = font;
        s.padding = Pad(4, 4, 0, 0);
        s.margin = Pad(0, 0, 0, 0);
        if (background != null) s.normal.background = background;
        return s;
    }

    /// <summary>A flat colored block (stands in for GUI.DrawTexture, which is broken in this build).</summary>
    private static GUIStyle Plain(Texture2D tex)
    {
        var s = new GUIStyle(GUI.skin.label);
        s.normal.background = tex;
        s.padding = Pad(0, 0, 0, 0);
        s.margin = Pad(0, 0, 0, 0);
        return s;
    }

    // RectOffset's (left, right, top, bottom) constructor was stripped from the game build.
    private static RectOffset Pad(int left, int right, int top, int bottom)
    {
        var r = new RectOffset();
        r.left = left;
        r.right = right;
        r.top = top;
        r.bottom = bottom;
        return r;
    }

    private static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }
}
