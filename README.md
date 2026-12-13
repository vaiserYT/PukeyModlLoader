# PukeyModLoader

An unofficial C# mod loader for **Drunken Goddess Reflux** on Steam. Manage mods from the game's main menu, write C# scripts, build native Unreal widgets and load cooked content packs.

**Version 0.0.1** · **API 1** · **Windows x64** · Tested with game build `1.0.1.3088`

[Installation](#installation) · [First mod](#try-a-mod) · [C# guide](Reflux/MODDING.md) · [Uninstall](#uninstall) · [Troubleshooting](#troubleshooting)

## Installation

1. Close the game and the loader console. Download **`PukeyModLoader-Setup.exe`** from the [latest GitHub release](https://github.com/vaiserYT/PukeyModlLoader/releases/latest).
2. Run the installer. Check the detected game folder. If it is missing, use **Browse** to select the folder that Steam opens under **Manage → Browse local files**.
3. Click **Install** and wait for **Ready to play**. Start the game from Steam, then select **Mods** on the title screen or press **F10**.

Setup includes a local .NET 10 runtime, the C# compiler, UE4SS 4.0.0 and the PukeyBridge menu. Installation works offline on Windows x64. You need write access to the game folder. The loader checks GitHub for [automatic updates](#update) when you launch the game.

The release is unsigned. To check a download, run `Get-FileHash .\PukeyModLoader-Setup.exe -Algorithm SHA256` in PowerShell and compare it with the release's `.sha256` file.

### Install from source

For development, use a separate checkout and the **[.NET 10 SDK for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0)**. Skip these steps if you used the installer.

1. Close the game and the loader console. In Steam, open the game's **Manage → Browse local files** menu.
2. Download this repository with **Code → Download ZIP** and extract it, or clone it into a separate folder.
3. Copy the **`Reflux`** folder into the game folder, beside `PUKEY_GODDESS_SHOT_TRICK.exe`. Keep its name. It is the runtime path used by the launcher.
4. Open PowerShell in the **game folder** and run

   ```powershell
   .\Reflux\build.cmd auto-ins
   ```

5. Wait for **Pukey Modloader is installed**. Start the game from Steam or open the usual game executable. Select **Mods** between Continue and Settings or press **F10** on the title screen.

The source build tests the loader and fetches [UE4SS v4.0.0](https://github.com/UE4SS-RE/RE-UE4SS/releases/tag/v4.0.0) if the archive is missing. It verifies the archive's SHA-256 before use. To supply it manually, put [UE4SS_v4.0.0.zip](https://github.com/UE4SS-RE/RE-UE4SS/releases/download/v4.0.0/UE4SS_v4.0.0.zip) in `Reflux/adapters/` beforehand.

### Installed files

Both methods back up the original Steam launcher as `PUKEY_GODDESS_SHOT_TRICK.exe.bak` and put Pukey at the original path. The Win64 shipping executable stays unchanged. **Keep the backup and installation receipts** until you uninstall.

```text
<game folder>/
  PUKEY_GODDESS_SHOT_TRICK.exe
  PUKEY_GODDESS_SHOT_TRICK.exe.bak
  Logs/                     Loader sessions and CLI logs
  mods/                     Installed mods
  Reflux/
    build.cmd               Source builds only
    bin/                    Compiled loader and C# API
    loader.json             Local settings and trusted IDs
    installation.json       Launcher receipt
    ue4ss-installation.json Adapter receipt
    setup-files.json        Installer receipt for updates and removal
    Notices/                Bundled dependency licenses
```

## Try a mod

Create the interactive UI demo from the game folder.

```powershell
.\Reflux\bin\Reflux.exe new example.ui --ui
.\Reflux\bin\Reflux.exe check example.ui
```

Review `mods/example.ui.disabled/Main.cs`. In **Mods**, select **Refresh → Enable** for the demo, confirm trust and return to the title screen. Move the slider or choose **Change texture** to see a C# callback update a native UMG panel.

- **Add mod** copies a folder containing `mod.json` into `mods/<id>.disabled`. Try [Session Monitor](Reflux/examples/Session) or [Asset Test](Reflux/examples/AssetTest).
- **Enable / Disable** removes or adds the `.disabled` suffix. Scripts can be reloaded during a session. Content packages and launch options need a restart.
- **Actions** appears when a running mod exposes buttons. Create a counter with `.\Reflux\bin\Reflux.exe new example.coins --class`.
- **Remove** moves the mod to `Reflux/Removed` after confirmation. Its settings stay in `Reflux/Data`.

**Only enable code you trust.** Scripts and DLLs run with your Windows account's permissions. Trust is recorded by mod ID in `Reflux/loader.json`. Review updates before replacing trusted code. Do not share your local configuration.

## Write mods

From the game folder, generate a disabled C# project and validate it without running its code.

```powershell
.\Reflux\bin\Reflux.exe new my.firstmod
.\Reflux\bin\Reflux.exe check my.firstmod
```

Edit `mods/my.firstmod.disabled/Main.cs`, rerun the check and enable the mod in **Mods**. Type `my.firstmod.hello` in the loader console to run its command.

For a two-file mod you can write by hand, follow the [Greeter example and manifest reference](Reflux/MODDING.md#write-a-two-file-mod). It logs when the mod menu opens and registers a console command. The [hook guide](Reflux/MODDING.md#events-hooks-and-timers) covers cancellation, custom events and Unreal observers. For working examples, see [Session Monitor](Reflux/examples/Session/Session.cs) and [the loose file package tutorial](Reflux/MODDING.md#package-a-loose-file).

| Feature | Entry point |
| --- | --- |
| Script lifecycle, configuration and localization | [IMod and IModContext](Reflux/src/Api/Mod.cs) |
| Managed classes, properties and menu actions | [Attributes](Reflux/src/Api/Managed.cs) |
| Loader events and asynchronous Unreal function observers | [Hooks](Reflux/src/Api/Hooks.cs) |
| Live objects, reads and watches | [Game API](Reflux/src/Api/Game.cs) |
| Windows, HUDs, buttons, sliders and notifications | [UI API](Reflux/src/Api/UI.cs) |
| Texture, material, mesh and sound swaps | [Asset API](Reflux/src/Api/Content.cs) |

Generate the optional typed Unreal SDK from your local game with [these steps](Reflux/MODDING.md#generate-the-sdk-on-first-use-or-after-a-game-update). Managed classes live in Pukey. Unreal observers cannot cancel the original function or rewrite its arguments. Custom resources must be cooked for the game.

## Update

The installed launcher checks the [latest stable GitHub release](https://github.com/vaiserYT/PukeyModlLoader/releases/latest) before loading mods. If a newer version is available, it downloads setup, checks the file size, SHA-256 and version, then hands off to setup. Setup waits for the loader to close, applies the update and resumes the game with the same arguments. The console may close briefly. No manual restart is needed.

The check waits up to four seconds for release metadata. Offline launches, missing releases, rate limits and rejected downloads continue with the installed version. Setup rolls back file changes on installation errors. Check `Logs/setup-*.log` beside the game launcher if setup fails.

To disable update checks, set `"autoUpdate": false` in `Reflux/loader.json`. Existing settings files default to enabled. Disable updates when developing a custom build to keep your local binaries. CLI commands such as `check`, `status` and `console` do not check for releases.

### Manual update or repair

Close the game and console, run the new `PukeyModLoader-Setup.exe` and choose **Update / Repair**. The same option restores missing files. Setup preserves mods and settings. If it finds a conflicting file, review the path in the message and back up your changes before retrying.

**Keep the installed `<game folder>/Reflux` directory.** The launcher loads `Reflux/bin/Reflux.dll` from that exact location. A separate checkout at `PukeyModLoader/Reflux` contains the source and cannot take its place. To remove the installed folder, [uninstall first](#uninstall).

For source builds, copy the new source files over the existing `Reflux` folder and rerun `.\Reflux\build.cmd auto-ins`. Merge the files in place so the receipts, data and settings survive. If Steam replaced the launcher during a game update, check `.\Reflux\bin\Reflux.exe status` first. A backup mismatch stops installation. Preserve the old backup and verify the installed game version before continuing.

## Uninstall

Close the game and console. Run `PukeyModLoader-Setup.exe` again and choose **Uninstall**. Confirm and wait for **Original launcher restored**. Setup removes unchanged files it installed and keeps your mods, settings and logs.

For source builds, run this from the game folder **before removing any loader files**.

```powershell
.\Reflux\build.cmd uninstall
```

This restores the verified original launcher and removes unchanged UE4SS files installed by Pukey. Modified adapter files, mods, settings and logs are preserved. Run `.\Reflux\build.cmd status` to check the result.

Wait for **Original launcher installed** before deleting the installed `Reflux` folder. Save any local files you want to keep first, especially `loader.json`, `Data/`, `Removed/` and `SDK/` inside that folder. The game's `mods/` and `Logs/` folders are separate.

## Build and test

To build the Windows installer, run `.\build-installer.cmd` from the repository root with the .NET 10 SDK. The first build needs NuGet and the official UE4SS archive. The script runs the loader and setup tests, bundles a private runtime, verifies the single-file installer and writes `dist/PukeyModLoader-Setup.exe` and its `.sha256` file. Attach both files to the release.

For full lifecycle tests, pass the path to an original Steam launcher as the first argument to `build-installer.cmd`. These tests copy it into a temporary Steam library and use a stand-in shipping process. They cover install, repair, uninstall, automatic upgrade, rollback and restart with game arguments. The launcher is excluded from the release.

### Publishing an update

1. Set the loader version in [Reflux/Version.props](Reflux/Version.props) before building. The loader, setup and in-game label use this version.
2. Create a GitHub release with a matching three-part tag such as `v0.0.1`. Future updates require a higher version.
3. Attach **both** `PukeyModLoader-Setup.exe` and `PukeyModLoader-Setup.exe.sha256` from the same build. Keep their filenames. Publish as the latest stable release. Drafts and prereleases are ignored.

Automatic updates trust the public GitHub repository with ID `1494597727`. Setup must match GitHub's asset digest and the published checksum. Both come from the same release. Protect write access to the repository and release assets.

### Loader tests

From the repository root, run `.\Reflux\build.cmd` to build, publish and run the standalone tests. This works without the game, a captured SDK or a downloaded UE4SS archive. Tests that need those inputs run when the files are available.

For the launcher integration test, use an installed copy with the game closed. From the game folder, run

```powershell
.\Reflux\build.cmd
dotnet run --project Reflux\tests -c Release --no-build -- --integration
```

The integration test uses a temporary copy of the original launcher and a stand-in shipping process. It checks argument forwarding, backup integrity, log placement and restoration.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Build cannot find the SDK | Run `dotnet --list-sdks` and check for the x64 .NET 10 SDK. |
| Game not found | Use **Browse** to select the folder containing `PUKEY_GODDESS_SHOT_TRICK.exe`. For source builds, check that `Reflux/build.cmd` is one directory below it. |
| Missing Mods button | Look in the newest `Logs/*.log` beside the game executable for `UE4SS adapter connected.` and `[UMG] title`. UE4SS writes its own log under `PUKEY_GODDESS_SHOT_TRICK/Binaries/Win64/ue4ss/UE4SS.log`. |
| Existing UE4SS file differs | Pukey preserves unrecognized files. Review any previous adapter installation before retrying. |
| Package still present after a crash | Close the game and run `.\Reflux\bin\Reflux.exe clean`. Changed or unknown files are preserved. |
| Script fails to load | Run `.\Reflux\bin\Reflux.exe check <id>` and inspect the first error. Redact local paths before sharing logs. |

PukeyModLoader is an independent community project. The game, its assets, the generated SDK and UE4SS binaries are excluded from this repository. The verified UE4SS archive has SHA-256 `251ad0d1381a241750e036f5918cbf2b5d7ec58ebc608cb2dd09d459d0c81e45`.
