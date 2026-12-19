using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PeripeteiaModConfigurator;

/// <summary>
/// A "Mod Configurator" button right under Options, on the game's start screen and in its pause menu (Esc in a
/// level). It is a copy of the game's own Options button (same sign, font and hover), with its click replaced by
/// opening this menu. The buttons under it (Quit) move down one slot; where a layout group stacks the buttons (the
/// pause menu), the stack is made one slot taller instead.
/// </summary>
internal static class MenuButton
{
    private const string CloneName = "PMC_ModConfiguratorButton";
    private const string Label = "Mod Configurator";

    /// <summary>One menu the button is added to.</summary>
    private sealed class Spot
    {
        public string Name;
        public GameObject Clone;
        public Text Text;
        public string Label;
        public bool Warned;
    }

    private static readonly Spot Start = new() { Name = "Main menu" };
    private static readonly Spot Pause = new() { Name = "Pause menu" };

    private static MainMenu _menu;
    private static float _next;
    private static UnityAction _click; // kept alive: Unity holds only the IL2CPP side of the delegate

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + 0.5f;

        Keep(Start);
        Keep(Pause);

        if (!Util.Alive(_menu)) _menu = UnityEngine.Object.FindObjectOfType<MainMenu>();
        if (!Util.Alive(_menu)) return;

        if (_menu.isOnStartScreen)
        {
            if (Start.Clone != null) return;
            var canvas = _menu.startScreenCanvas;
            Il2CppArrayBase<Button> all = Util.Alive(canvas) && canvas.activeInHierarchy
                ? canvas.GetComponentsInChildren<Button>(false)
                : UnityEngine.Object.FindObjectsOfType<Button>();
            TryAdd(Start, all);
        }
        else
        {
            // The pause menu's buttons (Continue ... Options, Quit) only exist while it's open.
            if (Pause.Clone != null) return;
            var primary = _menu.primaryMenu;
            if (!Util.Alive(primary) || !primary.activeInHierarchy) return;
            TryAdd(Pause, primary.GetComponentsInChildren<Button>(false));
        }
    }

    /// <summary>Forgets a destroyed copy (new scene) and keeps our label, in case a game script rewrites it.</summary>
    private static void Keep(Spot spot)
    {
        if (!Util.Alive(spot.Clone))
        {
            spot.Clone = null;
            spot.Text = null;
            return;
        }
        if (Util.Alive(spot.Text) && spot.Text.text != spot.Label) spot.Text.text = spot.Label;
    }

    private static void TryAdd(Spot spot, Il2CppArrayBase<Button> all)
    {
        var buttons = new List<Button>();
        foreach (var b in all)
            if (Util.Alive(b) && b.gameObject.activeInHierarchy && b.gameObject.name != CloneName && LabelOf(b).Length > 0)
                buttons.Add(b);
        var options = buttons.FirstOrDefault(b => LabelOf(b).Equals("Options", StringComparison.OrdinalIgnoreCase));
        if (options == null)
        {
            if (!spot.Warned) Plugin.L.LogWarning($"{spot.Name}: no Options button found, so no Mod Configurator button.");
            spot.Warned = true;
            return;
        }
        Create(spot, options, buttons);
    }

    private static string LabelOf(Button b)
    {
        var t = b.GetComponentInChildren<Text>(true);
        if (Util.Alive(t)) return (t.text ?? "").Trim();
        var tmp = b.GetComponentInChildren<TMPro.TMP_Text>(true);
        if (Util.Alive(tmp)) return (tmp.text ?? "").Trim();
        return "";
    }

    private static void Create(Spot spot, Button options, List<Button> buttons)
    {
        // The menu's buttons share a parent; each "item" is the button's own branch under it (the button itself, or
        // a sign it sits on).
        var parent = CommonParent(buttons.Select(b => b.transform).ToList());
        var item = ItemOf(options.transform, parent);

        // Same case as the menu's own labels (the pause menu writes OPTIONS).
        string own = LabelOf(options);
        spot.Label = own.Length > 0 && own == own.ToUpperInvariant() ? Label.ToUpperInvariant() : Label;

        // Already there (the menu survived a trip into the game)?
        var existing = parent.Find(CloneName);
        if (existing != null)
        {
            Adopt(spot, existing.gameObject);
            return;
        }

        Describe(spot, options);
        float step = Step(options, buttons, out var below);

        var go = UnityEngine.Object.Instantiate(item.gameObject, parent);
        go.name = CloneName;
        go.transform.SetSiblingIndex(item.GetSiblingIndex() + 1);

        var btn = go.GetComponentInChildren<Button>(true);
        btn.onClick = new Button.ButtonClickedEvent();
        _click ??= DelegateSupport.ConvertDelegate<UnityAction>(new Action(OnClick));
        btn.onClick.AddListener(_click);

        // Event triggers copied from Options may open the options page on click: keep only hover and the like.
        foreach (var et in go.GetComponentsInChildren<EventTrigger>(true))
        {
            var list = et.triggers;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var id = list[i].eventID;
                if (id == EventTriggerType.PointerClick || id == EventTriggerType.Submit) list.RemoveAt(i);
            }
        }

        SetLabel(go, options, buttons, spot.Label);

        string how;
        if (parent.GetComponent<LayoutGroup>() != null) how = Grow(parent, step);
        else how = MakeRoom(item, go.transform, below, parent, step);

        Adopt(spot, go);
        Plugin.L.LogInfo($"{spot.Name}: added the Mod Configurator button under Options ({how}).");
    }

    private static void Adopt(Spot spot, GameObject go)
    {
        spot.Clone = go;
        var t = go.GetComponentInChildren<Text>(true);
        spot.Text = Util.Alive(t) ? t : null;
    }

    private static void OnClick()
    {
        try { Blocker.SetOpen(true); }
        catch (Exception e) { Util.Warn("menu button", e); }
    }

    /// <summary>Puts the label on the copy, smaller if it is wider than the longest label the menu already fits.</summary>
    private static void SetLabel(GameObject go, Button options, List<Button> buttons, string label)
    {
        var t = go.GetComponentInChildren<Text>(true);
        if (Util.Alive(t))
        {
            // The size the menu's labels are drawn at: with best fit on (the pause menu), Unity picks it to fit the
            // label's height, not its width, so a long label would run past the sign. Our copy gets a fixed size.
            var own = options.GetComponentInChildren<Text>(true);
            int size = Util.Alive(own) ? Shown(own) : t.fontSize;
            bool bestFit = t.resizeTextForBestFit;
            t.resizeTextForBestFit = false;
            t.fontSize = size;

            // Measured with our copy at that size: the widest label the menu already has, then ours.
            float widest = 0f;
            int longest = 1;
            foreach (var b in buttons)
            {
                string text = LabelOf(b);
                longest = Math.Max(longest, text.Length);
                t.text = text;
                try { widest = Math.Max(widest, t.preferredWidth); } catch { }
            }
            t.text = label;
            float w = 0f;
            try { w = t.preferredWidth; } catch { }

            float scale = 1f;
            if (widest > 0f && w > 0f) { if (w > widest) scale = widest / w; }
            else if (label.Length > longest) scale = (float)longest / label.Length;
            if (scale < 1f) t.fontSize = Math.Max(1, (int)(size * scale));
            Plugin.L.LogInfo($"Menu label: size {size}{(bestFit ? " (best fit)" : "")} -> {t.fontSize}, width {w:0} vs widest {widest:0}");
            return;
        }
        var tmp = go.GetComponentInChildren<TMPro.TMP_Text>(true);
        if (Util.Alive(tmp))
        {
            float max = tmp.fontSize;
            tmp.enableWordWrapping = false;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = max;
            tmp.fontSizeMin = max * 0.5f;
            tmp.text = label;
        }
    }

    /// <summary>The font size a label is drawn at (best fit's choice, if it's on).</summary>
    private static int Shown(Text t)
    {
        int size = t.fontSize;
        if (!t.resizeTextForBestFit) return size;
        try
        {
            int used = t.cachedTextGenerator.fontSizeUsedForBestFit;
            if (used > 0) return used;
        }
        catch { }
        return Math.Min(size, t.resizeTextMaxSize);
    }

    /// <summary>
    /// The distance from one button to the next (world units), and the buttons in Options' column below it.
    /// </summary>
    private static float Step(Button options, List<Button> buttons, out List<Button> below)
    {
        var rt = options.GetComponent<RectTransform>();
        float halfW = rt != null ? Mathf.Abs(rt.rect.width * rt.lossyScale.x) * 0.5f : 50f;
        float x = options.transform.position.x, y = options.transform.position.y;

        // The menu's column: buttons roughly in line with Options.
        var column = buttons.Where(b => b != options && Mathf.Abs(b.transform.position.x - x) < Mathf.Max(halfW, 1f)).ToList();
        below = column.Where(b => b.transform.position.y < y - 0.01f).OrderByDescending(b => b.transform.position.y).ToList();
        var above = column.Where(b => b.transform.position.y > y + 0.01f).OrderBy(b => b.transform.position.y).ToList();

        if (below.Count > 0) return y - below[0].transform.position.y;
        if (above.Count > 0) return above[0].transform.position.y - y;
        return rt != null ? Mathf.Abs(rt.rect.height * rt.lossyScale.y) : 50f;
    }

    /// <summary>Puts the copy one slot under Options and moves the buttons below it down by that slot.</summary>
    private static string MakeRoom(Transform item, Transform clone, List<Button> below, Transform parent, float step)
    {
        var down = new Vector3(0f, -step, 0f);
        clone.position = item.position + down;
        var moved = new HashSet<IntPtr>();
        foreach (var b in below)
        {
            var it = ItemOf(b.transform, parent);
            if (!moved.Add(it.Pointer)) continue;
            it.position += down;
        }
        return $"moved {moved.Count} button(s) down";
    }

    /// <summary>A layout group places the copy; the group is made one slot taller so the buttons keep their size.</summary>
    private static string Grow(Transform parent, float step)
    {
        var rt = parent.GetComponent<RectTransform>();
        float scale = rt != null ? Mathf.Abs(rt.lossyScale.y) : 0f;
        if (rt == null || scale < 1e-6f) return "placed by the menu's layout";
        float add = step / scale;
        rt.sizeDelta = rt.sizeDelta + new Vector2(0f, add);
        return $"placed by the menu's layout, made {add:0} taller";
    }

    private static Transform CommonParent(List<Transform> ts)
    {
        var first = ts[0].parent;
        for (var p = first; p != null; p = p.parent)
            if (ts.All(t => t.IsChildOf(p) && t != p)) return p;
        return first;
    }

    private static Transform ItemOf(Transform t, Transform parent)
    {
        while (t.parent != null && t.parent != parent) t = t.parent;
        return t;
    }

    /// <summary>Logs how the game's Options button is built, to help if the copy misbehaves.</summary>
    private static void Describe(Spot spot, Button options)
    {
        try
        {
            var comps = options.GetComponents<Component>().Select(c => c.GetIl2CppType().Name);
            var path = options.name;
            for (var p = options.transform.parent; p != null; p = p.parent) path = p.name + "/" + path;
            Plugin.L.LogInfo($"{spot.Name}: Options button at {path} [{string.Join(", ", comps)}]");
        }
        catch (Exception e) { Util.Warn("describe", e); }
    }
}
