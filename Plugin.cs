using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace PeripeteiaModConfigurator;

/// <summary>
/// Peripeteia Mod Configurator: an in-game window, opened with the "Mod Configurator" button on the main menu and the Esc menu, listing every BepInEx plugin's settings, to change them live.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "community.peripeteia.modconfigurator";
    public const string Name = "Peripeteia Mod Configurator";
    public const string Version = "1.1.0";

    internal static ManualLogSource L;
    internal static ConfigEntry<float> UiScale;
    internal static ConfigEntry<bool> PauseGame;

    internal static GameObject Root;
    internal static McmWindow Window;

    public override void Load()
    {
        L = Log;
        UiScale = Config.Bind("General", "UIScale", 1f, new ConfigDescription(
            "Size of the menu. 1 = scaled to your screen resolution.", new AcceptableValueRange<float>(0.6f, 2f)));
        PauseGame = Config.Bind("General", "PauseGame", true, "Pause the game while the menu is open.");

        Blocker.Patch();

        ClassInjector.RegisterTypeInIl2Cpp<McmController>();
        ClassInjector.RegisterTypeInIl2Cpp<McmWindow>();
        Root = new GameObject("PeripeteiaModConfigurator");
        Object.DontDestroyOnLoad(Root);
        Root.hideFlags = HideFlags.HideAndDontSave;
        Root.AddComponent<McmController>();
        Window = Root.AddComponent<McmWindow>();
        Window.enabled = false; // OnGUI only runs while the menu is open

        Log.LogInfo($"{Name} {Version} loaded - open it with the Mod Configurator button on the main menu or the Esc menu.");
    }
}
