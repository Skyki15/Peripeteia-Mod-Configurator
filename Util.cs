using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;

namespace PeripeteiaModConfigurator;

internal static class Util
{
    private static readonly Dictionary<string, float> LastWarn = new();

    /// <summary>True if the wrapper is usable and (for Unity objects) not destroyed.</summary>
    public static bool Alive(Il2CppObjectBase o)
    {
        if (o is null) return false;
        try
        {
            if (o.WasCollected) return false;
            if (o is UnityEngine.Object u) return u != null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Logs a warning at most once every 10 seconds per key (this runs every frame).</summary>
    public static void Warn(string key, Exception e)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (LastWarn.TryGetValue(key, out var last) && now - last < 10f) return;
        LastWarn[key] = now;
        Plugin.L.LogWarning($"[{key}] {e.GetType().Name}: {e.Message}");
    }
}
