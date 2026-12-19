# Rogue Core Mod Manager

A small Windows app to manage mods for Deep Rock Galactic: Rogue Core. You can turn mods on and off, add new ones, save profiles, and start the game with or without mods.

![Window of the mod manager](window.png)

## Install UE4SS

Most mods need UE4SS, a free mod loader. If you only use `.pak` mods, skip this part.

1. Close the game.
2. Go to the [UE4SS download page](https://github.com/UE4SS-RE/RE-UE4SS/releases/tag/experimental-latest) and download the zip that starts with `UE4SS_v`.
3. In Steam, right-click Rogue Core and choose Manage, then Browse local files.
4. Open the folders `RogueCore`, `Binaries`, `Win64`.
5. Unpack the zip there. You should now see `dwmapi.dll` and a `ue4ss` folder next to `RogueCore-Win64-Shipping.exe`.

## Install the mod manager

1. Download `RogueCoreModManager.exe` from the [releases page](https://github.com/Echo-0-Code/drg-rc-mod-manager/releases).
2. Save it anywhere you like and open it.

The app finds your game through Steam. If it picks the wrong folder, click Change and choose the right one.

Windows may warn you about the app because it is not signed. To open it anyway, click More info, then Run anyway.

## Use it

- To turn a mod on or off, click its checkbox.
- To add a mod, click Add mod and choose its zip file. You can also drop the zip on the window.
- To remove a mod, right-click it and choose Remove.
- To save a set of mods as a profile, click New. Switch profiles with the list at the top.
- To play, click Start modded or Start vanilla.

Close the game before you change mods.

Mods can run any code on your PC. Only add mods from people you trust.

After Start vanilla, mods stay off until you click Start modded, even if you start the game from Steam.

## Backups

The app copies your saves before it starts the game, switches profiles or adds a mod. It keeps the last 10 copies. When you replace or remove a mod, it keeps the old version too. You can find both in `_ModManager\backups` in the game folder.

## Uninstall

1. Click Start modded once, then close the game. This puts renamed files back.
2. Copy any backups you want to keep.
3. Delete the app and the `_ModManager` folder in the game folder.

## Build it yourself

Run this in the folder with the source code. You only need Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The app is saved in the `bin` folder.

This is a fan project. Ghost Ship Games did not make it and does not support it.

## Licence

You can use, change and share this app under the [MIT licence](LICENSE).
