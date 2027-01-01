# Rogue Core Mod Manager

A small Windows app to manage mods for Deep Rock Galactic: Rogue Core. You can turn mods on and off, add new ones, save profiles, keep UE4SS and your mods up to date, and start the game with or without mods.

![Window of the mod manager](window.png)

## Install the mod manager

1. Download `RogueCoreModManager.exe` from the [releases page](https://github.com/Echo-0-Code/drg-rc-mod-manager/releases).
2. Save it anywhere you like and open it.

The app finds your game through Steam. If it picks the wrong folder, click Change and choose the right one.

Windows may warn you about the app because it is not signed. To open it anyway, click More info, then Run anyway.

When the app opens, it asks GitHub if it has a newer version itself. If so, a button at the top opens the download page. Close the app, download the new file and replace the old one.

## Install UE4SS

Most mods need UE4SS, a free mod loader. If you only use `.pak` mods, skip this part.

1. Close the game.
2. In the app, click Updates.
3. Choose a line in the list and click Use:
   - Always the newest build: the app installs each new build when it opens. New builds come out often and can break mods.
   - Always the newest stable version: the same, but only for finished versions.
   - Only one build: the app stays on this build. If you play with friends, all pick the same one.

The app downloads UE4SS from its [GitHub page](https://github.com/UE4SS-RE/RE-UE4SS/releases) and checks the file. If you already have UE4SS, the app changes nothing until you choose a line and click Use. An update keeps your mods, the list of mods, your UE4SS settings and hotkeys you changed.

If a build causes problems, click Updates, then Go back. The app then stays on the earlier build.

## Use it

- To turn a mod on or off, click its checkbox.
- To add a mod, click Add mod and choose its zip file. You can also drop the zip on the window.
- To update a mod, add the zip of the new version the same way. The app finds the old version, even if its file has another name, and replaces it. The mod stays on or off as it was and keeps its settings.
- To remove a mod, right-click it and choose Remove.
- To save a set of mods as a profile, click New. Switch profiles with the list at the top.
- To play, click Start modded or Start vanilla.

The list shows the version of a mod if the app knows it. A mod that comes with a `.pak` file is one row, and both parts are turned on, updated and removed together.

## Update mods automatically

Click Updates, type where the mod comes from, and click Add source. A source can be:

- a GitHub project, such as `https://github.com/name/project`. The app uses the zips of its newest release.
- a folder with mod zips, such as a shared Drive or OneDrive folder.
- the https link of a web folder with mod zips, such as a shared folder on a copyparty server. See [below](#share-mods-from-your-own-server).
- a link to a mod list, a file that ends with `.json`. See [below](#make-a-mod-list).

If a web folder or mod list has a password, the app asks you for it. It saves the login encrypted for your Windows user, outside the game folder, and sends it only to that folder.

The app shows the mods of the source and installs the ones you choose. It then looks for new versions each time it opens, and installs them while the game is closed. To decide for each update yourself, untick Install new mod versions automatically. New versions then show in the list. Right-click a mod to update it.

If a new version causes problems, right-click the mod and choose Go back. The app skips that version and waits for the next one.

An update never replaces a mod from somewhere else without asking you. The app checks that a download is complete, but it can't tell if a mod is safe. Someone who takes over a source can send you any code, so only add sources from people you trust.

Mods from Nexus can't be updated automatically.

Close the game before you change mods.

Mods can run any code on your PC. Only add mods from people you trust.

After Start vanilla, mods stay off until you click Start modded, even if you start the game from Steam.

## Backups

The app copies your saves before it starts the game, switches profiles or adds a mod. It keeps the last 10 copies. When you replace or remove a mod, it keeps the old version too. It also keeps the last two UE4SS builds it replaced. You can find both in `_ModManager\backups` in the game folder.

## Uninstall

1. Click Start modded once, then close the game. This puts renamed files back.
2. Copy any backups you want to keep.
3. Delete the app and the `_ModManager` folder in the game folder.

## Make a zip that works here

The app looks for these files anywhere in the zip:

- `<mod name>/Scripts/main.lua` or `<mod name>/dlls/main.dll` for a UE4SS mod
- `.pak` files, with their `.utoc` and `.ucas` files. A pak in a folder called `LogicMods` goes to `LogicMods`, any other pak goes to `~mods`.

It is best to start the paths at the game folder, such as `RogueCore/Binaries/Win64/ue4ss/Mods/<mod name>/Scripts/main.lua`. Players without a mod manager can then unzip it into the game folder.

To set the version, put a `VERSION.txt` with only the number, such as `1.2.0`, in the mod folder. Without it, the app uses the number in the file name. If a Lua mod needs a pak, put `Needs Example.pak` in a comment at the top of `main.lua`.

## Share mods from your own server

You need a file server with https and WebDAV, such as [copyparty](https://github.com/9001/copyparty), Nextcloud or ownCloud.

1. Make a folder for the mods on the server.
2. Share it with a password. Without one, anyone who finds the link can download everything.
3. Upload the mod zips. Give each zip a name with a version, such as `Example-1.2.0.zip`.
4. Send your friends the link and the password. They add the link in the Updates window.

For a new version, upload its zip. The app always takes the newest zip of each mod, so the old ones can stay. More than one person can upload to the same folder.

On copyparty, the normal link of the share works. Nextcloud and ownCloud have a separate WebDAV link for a share, so use that one.

## Make a mod list

If your website has no WebDAV, use a mod list. It works on any website with https.

1. Put your mod zips in one folder. Give each zip a name with a version, such as `Example-1.2.0.zip`.
2. Run this in PowerShell, with your own two paths:

   ```powershell
   & "C:\path\to\RogueCoreModManager.exe" --make-list "C:\path\to\zips" | Out-Host
   ```

3. Upload the zips first, and then the file `mods.json` that is now in the folder.
4. Give players the link to `mods.json`.

For a new version, add its zip and repeat these steps. The list always has the newest zip of each mod. If the command fails, it says why and leaves the old list as it was.

If more than one person shares mods on the same website, give each person their own folder with their own `mods.json`. Players add both links.

If the mods are only for friends, protect the whole folder with a user name and password (HTTP Basic login).

You can also write the list yourself:

```json
{ "mods": [
  { "name": "Example", "version": "1.2.0", "url": "Example-1.2.0.zip", "sha256": "the SHA-256 of the zip" }
] }
```

The link in `url` can be a full https link, or start at the folder of the list.

## Build it yourself

Run this in the folder with the source code. You only need Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The app is saved in the `bin` folder.

This is a fan project. Ghost Ship Games did not make it and does not support it.

## Licence

You can use, change and share this app under the [MIT licence](LICENSE).
