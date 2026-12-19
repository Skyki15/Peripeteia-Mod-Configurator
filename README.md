# Peripeteia Mod Configurator

BepInEx mod for Peripeteia: an in-game settings menu for all your BepInEx mods. Click **Mod Configurator** under Options on the main menu or in the Esc menu to see and change every mod's settings on the spot, without closing the game or editing config files.

**Download:** [PMC - Peripeteia Mod Configurator on ModDB](https://www.moddb.com/games/peripeteia/addons/pmc-peripeteia-mod-configurator)

- Finds every installed BepInEx mod by itself, not only mine: anything that keeps its settings in BepInEx's config system shows up.
- A list of mods on the left, their settings on the right, grouped by section, with a search box for mods and settings.
- The right control for each setting: on/off switches, sliders with a value box, -/+ boxes, arrows for choices, a key catcher for key bindings and text fields.
- Key bindings warn you when a key is already used by the game or another mod.
- Hover a setting to read its description and default. "Default" per setting; per mod "Undo changes", "All to default" and "Reload file".
- Changes are saved to the mod's config file right away; most mods use them immediately.
- Mods can keep settings out of the menu: settings tagged `"Hidden"`, or with `Browsable = false` (BepInEx Configuration Manager convention).
- While the menu is open the game is paused, the mouse is free and your clicks and keys don't reach the game. Esc closes it.

## Install

Requires BepInEx 6 bleeding edge build 793 (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` from https://builds.bepinex.dev/projects/bepinex_be). BepInEx 5 and the Mono versions don't work: the game is IL2CPP.

Put `PeripeteiaModConfigurator.dll` into `Peripeteia\BepInEx\plugins\PeripeteiaModConfigurator\`.

See [README.txt](README.txt) for the full guide and changelog.

## Building

```
dotnet build -c Release -p:GameDir="C:\path\to\Peripeteia"
```

The game folder must have BepInEx installed and started once (for the `BepInEx\interop` assemblies). The build copies the DLL into `BepInEx\plugins\PeripeteiaModConfigurator`.

## License

MIT
