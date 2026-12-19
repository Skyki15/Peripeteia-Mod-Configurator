[P.M.C] Peripeteia Mod Configurator 1.1.0
=========================================

An in-game settings menu for all your BepInEx mods. Click "Mod
Configurator" on the main menu or in the Esc menu to see and change
every mod's options on the spot, without closing the game or editing
config files.

It finds every installed BepInEx mod by itself, not only mine: anything
that keeps its settings in BepInEx's config system shows up.


FEATURES
--------
- Opened with a "Mod Configurator" button under Options, on the
  game's main menu and in the Esc menu in game.
- A list of all your mods on the left, their settings on the right,
  grouped by section (a Debug section always comes last), with a search
  box for mods and settings.
- The right control for each setting: on/off switches, sliders with a
  value box for settings that have a range, -/+ boxes for numbers,
  arrows for choices, a key catcher for key bindings and text fields.
- Key bindings warn you when a key is already used by the game or by
  another mod's setting. Esc while catching a key clears it.
- Hover a setting to read its full description and its default value.
- "Default" on each setting, and per mod: "Undo changes" (back to what
  it had when you opened the menu), "All to default" (click twice) and
  "Reload file" (re-read the mod's config file).
- Changes are saved to the mod's config file right away. Most mods use
  them immediately, a few only after the game restarts.
- A mod can keep some of its settings out of the menu (they stay in
  its config file): settings tagged "Hidden", or with Browsable =
  false as for BepInEx's Configuration Manager.
- While the menu is open the game is paused, the mouse is free and your
  clicks and keys don't reach the game. Esc closes it.


REQUIREMENTS
------------
- Peripeteia (Steam, PC).
- BepInEx 6 bleeding edge, build 793, Unity IL2CPP x64 (the version the
  mod was tested with). The file is
      BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip
  from https://builds.bepinex.dev/projects/bepinex_be
  BepInEx 5 and the "Unity.Mono" versions do NOT work: the game is IL2CPP.


INSTALLATION
------------
1. Open the game folder: in Steam, right-click Peripeteia > Manage >
   Browse local files (the folder with Peripeteia.exe in it).
2. Extract the BepInEx zip into that folder. Next to Peripeteia.exe there
   is now a BepInEx folder, a dotnet folder, winhttp.dll and
   doorstop_config.ini.
3. Start the game once, wait for the main menu, then quit. The first start
   takes a few minutes and needs an internet connection: BepInEx downloads
   Unity's engine libraries once and builds the files mods need from them.
   After that it works offline. A black console window with BepInEx's log
   opens together with the game; that is normal.
4. Extract this mod's zip into the game folder too, so the mod ends up at
       Peripeteia\BepInEx\plugins\PeripeteiaModConfigurator\PeripeteiaModConfigurator.dll
5. Start the game and click "Mod Configurator" on the main menu.

Steam Deck / Linux (Proton): BepInEx only loads with this in the game's
launch options (Steam > right-click Peripeteia > Properties > General >
Launch options):
    WINEDLLOVERRIDES="winhttp=n,b" %command%

To hide the console window: in BepInEx\config\BepInEx.cfg, under
[Logging.Console], set Enabled = false.


SETTINGS
--------
Its own settings are in the menu too, and in the file
BepInEx\config\community.peripeteia.modconfigurator.cfg:
- UIScale     Size of the menu, 0.6 to 2. 1 = scaled to your screen
              resolution. Default 1.
- PauseGame   Pause the game while the menu is open. Default on.


UNINSTALL
---------
Delete the folder BepInEx\plugins\PeripeteiaModConfigurator (and, if you
like, the file BepInEx\config\community.peripeteia.modconfigurator.cfg).
Your other mods' settings stay as you set them.


CHANGELOG
---------
1.1.0  A "Mod Configurator" button under Options, on the main menu
       and in the Esc menu. It replaces the F9 key, which is gone.
       Clicks in the menu no longer reach the game's buttons behind it.
1.0.4  Works with the Metanoia game update of December 2026: the window
       opens again.
1.0.3  Settings a mod tags "Hidden" (or Browsable = false) are left out
       of the menu.
1.0.2  Sections are listed in the order the mod gives them.
1.0.1  The -/+ buttons save clean values (4, not 3.9999995).
1.0.0  First public release.
