using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace PeripeteiaModConfigurator;

internal enum Kind { Bool, Number, Choice, Key, Text }

/// <summary>One loaded plugin and its settings.</summary>
internal sealed class ModEntry
{
    public string Name = "", Guid = "", Version = "", File = "";
    public ConfigFile Config;
    public bool IsSelf;
    public readonly List<Setting> Settings = new();
}

/// <summary>One setting, with how to show and change it.</summary>
internal sealed class Setting
{
    public ModEntry Mod;
    public ConfigEntryBase Entry;
    public string Section = "", Key = "", Label = "", Description = "";
    public Kind Kind;
    public bool IsInt, HasRange;
    public double Min, Max, Step;
    public int Decimals = 3;
    public object[] Choices = Array.Empty<object>();
    public string Snapshot = ""; // its value when the menu opened (Undo)
}

/// <summary>
/// Every BepInEx plugin's settings, found the way BepInEx keeps them: IL2CPPChainloader.Instance.Plugins -> each
/// plugin's Config (ConfigFile) -> its entries, each with its section, key, type, default, description and allowed
/// values (AcceptableValueRange / AcceptableValueList). Values are changed through ConfigEntryBase.BoxedValue, so
/// the plugin's own checks apply and BepInEx saves its .cfg file right away (ConfigFile.SaveOnConfigSet).
/// </summary>
internal static class Catalog
{
    public static readonly List<ModEntry> Mods = new();
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Dictionary<Setting, (KeyCode key, List<string> users)> KeyUsersCache = new();

    public static void Refresh()
    {
        Mods.Clear();
        KeyUsersCache.Clear();
        try
        {
            foreach (var kv in IL2CPPChainloader.Instance.Plugins)
            {
                var info = kv.Value;
                if (info?.Instance is not BasePlugin plugin) continue;
                ConfigFile cfg = null;
                try { cfg = plugin.Config; } catch { }
                var mod = new ModEntry
                {
                    Name = info.Metadata?.Name ?? kv.Key,
                    Guid = info.Metadata?.GUID ?? kv.Key,
                    Version = info.Metadata?.Version?.ToString() ?? "",
                    Config = cfg,
                    File = cfg != null ? Path.GetFileName(cfg.ConfigFilePath) : "",
                };
                mod.IsSelf = mod.Guid == Plugin.Guid;
                if (cfg != null)
                    foreach (var e in cfg.GetConfigEntries())
                    {
                        if (e is null || Hidden(e)) continue;
                        try { mod.Settings.Add(Describe(mod, e)); }
                        catch (Exception ex) { Util.Warn("setting " + e.Definition, ex); }
                    }
                Mods.Add(mod);
            }
        }
        catch (Exception e) { Util.Warn("catalog", e); }
        // This menu first (its own settings), then the rest by name.
        Mods.Sort((a, b) => a.IsSelf != b.IsSelf ? (a.IsSelf ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A mod keeps a setting out of this menu (it stays in its settings file) with the tag "Hidden", or with a tag that
    /// has Browsable = false (the ConfigurationManagerAttributes convention of BepInEx's Configuration Manager).
    /// </summary>
    private static bool Hidden(ConfigEntryBase e)
    {
        var tags = e.Description?.Tags;
        if (tags == null) return false;
        foreach (var t in tags)
        {
            if (t is null) continue;
            if (t is string s)
            {
                if (s.Equals("Hidden", StringComparison.OrdinalIgnoreCase)) return true;
                continue;
            }
            try
            {
                var type = t.GetType();
                object v = type.GetField("Browsable")?.GetValue(t) ?? type.GetProperty("Browsable")?.GetValue(t);
                if (v is bool b && !b) return true;
            }
            catch { }
        }
        return false;
    }

    private static Setting Describe(ModEntry mod, ConfigEntryBase e)
    {
        var s = new Setting
        {
            Mod = mod,
            Entry = e,
            Section = e.Definition.Section ?? "",
            Key = e.Definition.Key ?? "",
            Description = e.Description?.Description ?? "",
        };
        s.Label = Pretty(s.Key);
        s.Snapshot = Serialized(e);
        var t = e.SettingType;
        var av = e.Description?.AcceptableValues;
        var avType = av?.GetType();
        bool isList = avType is { IsGenericType: true } && avType.GetGenericTypeDefinition() == typeof(AcceptableValueList<>);
        bool isRange = avType is { IsGenericType: true } && avType.GetGenericTypeDefinition() == typeof(AcceptableValueRange<>);

        if (t == typeof(bool)) s.Kind = Kind.Bool;
        else if (t == typeof(KeyCode)) s.Kind = Kind.Key;
        else if (t.IsEnum)
        {
            s.Kind = Kind.Choice;
            s.Choices = ToObjects(Enum.GetValues(t));
        }
        else if (isList)
        {
            s.Kind = Kind.Choice;
            s.Choices = ToObjects((Array)avType.GetProperty("AcceptableValues")!.GetValue(av));
        }
        else if (IsNumber(t, out bool isInt))
        {
            s.Kind = Kind.Number;
            s.IsInt = isInt;
            if (isRange)
            {
                s.Min = Convert.ToDouble(avType.GetProperty("MinValue")!.GetValue(av), Inv);
                s.Max = Convert.ToDouble(avType.GetProperty("MaxValue")!.GetValue(av), Inv);
                s.HasRange = s.Max > s.Min;
                double step = NiceStep((s.Max - s.Min) / 100.0);
                s.Step = isInt ? Math.Max(1, Math.Round(step)) : step;
                s.Decimals = isInt ? 0 : DecimalsOf(s.Step);
            }
            else s.Decimals = isInt ? 0 : 3;
        }
        else s.Kind = Kind.Text;
        return s;
    }

    // ------------------------------------------------------------------ reading and changing values

    public static string Serialized(ConfigEntryBase e)
    {
        try { return e.GetSerializedValue() ?? ""; }
        catch { return ""; }
    }

    private static string DefaultSerialized(Setting s)
    {
        try { return TomlTypeConverter.ConvertToString(s.Entry.DefaultValue, s.Entry.SettingType) ?? ""; }
        catch { return Convert.ToString(s.Entry.DefaultValue, Inv) ?? ""; }
    }

    public static bool IsDefault(Setting s) => Serialized(s.Entry) == DefaultSerialized(s);

    /// <summary>Changed since the menu opened.</summary>
    public static bool Changed(Setting s) => Serialized(s.Entry) != s.Snapshot;

    /// <summary>Changes a setting (saved to its file, unless <paramref name="save"/> is false: a slider being dragged).</summary>
    public static void Set(Setting s, object value, bool save = true)
    {
        try
        {
            s.Entry.BoxedValue = value;
            if (s.Kind == Kind.Key) KeyUsersCache.Clear();
            if (save) SaveIfNeeded(s);
        }
        catch (Exception e) { Window.Flash($"Couldn't change {s.Label}: {e.Message}"); }
    }

    /// <summary>Most mods' files save themselves on every change (SaveOnConfigSet); this saves the others.</summary>
    private static void SaveIfNeeded(Setting s)
    {
        var cfg = s.Mod.Config;
        if (cfg is { SaveOnConfigSet: false }) cfg.Save();
    }

    public static void ResetToDefault(Setting s) => Set(s, s.Entry.DefaultValue);

    public static void Undo(Setting s)
    {
        if (!Changed(s)) return;
        try
        {
            s.Entry.SetSerializedValue(s.Snapshot);
            if (s.Kind == Kind.Key) KeyUsersCache.Clear();
            SaveIfNeeded(s);
        }
        catch (Exception e) { Window.Flash($"Couldn't undo {s.Label}: {e.Message}"); }
    }

    public static double Number(Setting s)
    {
        try { return Convert.ToDouble(s.Entry.BoxedValue, Inv); }
        catch { return 0; }
    }

    public static void SetNumber(Setting s, double d, bool save = true)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return;
        if (s.HasRange) d = Math.Clamp(d, s.Min, s.Max);
        if (s.IsInt) d = Math.Round(d);
        else if (s.HasRange) d = Math.Round(d, Math.Clamp(s.Decimals, 0, 6));
        Set(s, ToType(d, s.Entry.SettingType), save);
    }

    /// <summary>A typed-in value: false if it can't be used.</summary>
    public static bool SetText(Setting s, string text)
    {
        text = (text ?? "").Trim();
        try
        {
            if (s.Kind == Kind.Number)
            {
                if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, Inv, out double d)) return false;
                SetNumber(s, d);
                return true;
            }
            if (s.Entry.SettingType == typeof(string))
            {
                Set(s, text);
                return true;
            }
            // Anything else (vectors, colors, shortcuts...) in its .cfg text form; BepInEx ignores text it can't read.
            string before = Serialized(s.Entry);
            s.Entry.SetSerializedValue(text);
            string after = Serialized(s.Entry);
            if (s.Kind == Kind.Key) KeyUsersCache.Clear();
            SaveIfNeeded(s);
            return after != before || after == text;
        }
        catch { return false; }
    }

    public static string Format(Setting s, object v)
    {
        if (v is null) return "";
        if (v is KeyCode k) return k == KeyCode.None ? "(none)" : k.ToString();
        if (v is bool b) return b ? "On" : "Off";
        if (s.Kind == Kind.Number)
        {
            try { return FormatNumber(s, Convert.ToDouble(v, Inv)); }
            catch { }
        }
        if (s.Kind == Kind.Text && s.Entry.SettingType != typeof(string))
        {
            try { return TomlTypeConverter.ConvertToString(v, s.Entry.SettingType); }
            catch { }
        }
        return Convert.ToString(v, Inv) ?? "";
    }

    public static string FormatNumber(Setting s, double d)
    {
        if (s.IsInt) return Math.Round(d).ToString("0", Inv);
        int dec = Math.Clamp(s.Decimals, 0, 6);
        return d.ToString(dec == 0 ? "0" : "0." + new string('#', dec), Inv);
    }

    // ------------------------------------------------------------------ keys

    /// <summary>What else uses this key: the game's own controls and other mods' key settings.</summary>
    public static List<string> KeyUsers(Setting self, KeyCode key)
    {
        if (KeyUsersCache.TryGetValue(self, out var cached) && cached.key == key) return cached.users;
        var list = new List<string>();
        if (key != KeyCode.None)
        {
            try
            {
                var binds = KeybindManager.binds;
                if (binds != null)
                    foreach (var kv in binds)
                        if (kv.Value != null && kv.Value.keyIsConflicting(key)) list.Add($"the game's '{kv.Key}'");
                var axes = KeybindManager.axisBinds;
                if (axes != null)
                    foreach (var kv in axes)
                        if (kv.Value != null && kv.Value.keyIsConflicting(key)) list.Add($"the game's '{kv.Key}'");
            }
            catch { }
            foreach (var m in Mods)
                foreach (var s in m.Settings)
                    if (s != self && s.Kind == Kind.Key && s.Entry.BoxedValue is KeyCode k && k == key)
                        list.Add($"{m.Name}: {s.Label}");
        }
        KeyUsersCache[self] = (key, list);
        return list;
    }

    // ------------------------------------------------------------------ search

    public static bool Contains(string text, string q) => text != null && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

    public static bool SettingMatches(Setting s, string q) =>
        Contains(s.Label, q) || Contains(s.Key, q) || Contains(s.Section, q) || Contains(s.Description, q);

    public static bool Matches(ModEntry m, string q)
    {
        if (Contains(m.Name, q)) return true;
        foreach (var s in m.Settings)
            if (SettingMatches(s, q)) return true;
        return false;
    }

    // ------------------------------------------------------------------ helpers

    private static readonly Regex WordBreak = new(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|_+|\s+", RegexOptions.Compiled);

    /// <summary>"StepDistance" -> "Step distance", "UIScale" -> "UI scale".</summary>
    public static string Pretty(string key)
    {
        var sb = new StringBuilder();
        foreach (var part in WordBreak.Split(key.Trim()))
        {
            if (part.Length == 0) continue;
            string w = part;
            if (sb.Length > 0)
            {
                bool acronym = w.Length > 1 && w.ToUpperInvariant() == w;
                if (!acronym) w = w.ToLowerInvariant();
                sb.Append(' ');
            }
            sb.Append(w);
        }
        return sb.Length > 0 ? sb.ToString() : key;
    }

    private static bool IsNumber(Type t, out bool isInt)
    {
        isInt = t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte) ||
                t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);
        return isInt || t == typeof(float) || t == typeof(double) || t == typeof(decimal);
    }

    private static object ToType(double d, Type t)
    {
        if (t == typeof(float)) return (float)d;
        if (t == typeof(double)) return d;
        if (t == typeof(decimal)) return (decimal)d;
        if (t == typeof(int)) return (int)Math.Round(d);
        if (t == typeof(long)) return (long)Math.Round(d);
        if (t == typeof(short)) return (short)Math.Clamp(Math.Round(d), short.MinValue, short.MaxValue);
        if (t == typeof(byte)) return (byte)Math.Clamp(Math.Round(d), 0, 255);
        if (t == typeof(sbyte)) return (sbyte)Math.Clamp(Math.Round(d), -128, 127);
        if (t == typeof(uint)) return (uint)Math.Max(0, Math.Round(d));
        if (t == typeof(ulong)) return (ulong)Math.Max(0, Math.Round(d));
        if (t == typeof(ushort)) return (ushort)Math.Clamp(Math.Round(d), 0, 65535);
        return Convert.ChangeType(d, t, Inv);
    }

    /// <summary>1, 2 or 5 times a power of ten, at least <paramref name="raw"/>.</summary>
    private static double NiceStep(double raw)
    {
        if (raw <= 0 || double.IsNaN(raw)) return 0.01;
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double f = raw / p;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * p;
    }

    private static int DecimalsOf(double step)
    {
        int d = 0;
        while (d < 6 && Math.Abs(step * Math.Pow(10, d) - Math.Round(step * Math.Pow(10, d))) > 1e-9) d++;
        return d;
    }

    private static object[] ToObjects(Array a)
    {
        var o = new object[a?.Length ?? 0];
        for (int i = 0; i < o.Length; i++) o[i] = a!.GetValue(i);
        return o;
    }
}
