# PukeyModLoader

An unofficial mod loader for **Drunken Goddess Reflux** on Steam. Add and manage mods from the title screen, or build your own with the included C# tools.

**[Download the Windows x64 installer](https://github.com/vaiserYT/PukeyModlLoader/releases/latest/download/PukeyModLoader-Setup.exe)** · [Release notes](https://github.com/vaiserYT/PukeyModlLoader/releases/latest) · [SHA-256 checksum](https://github.com/vaiserYT/PukeyModlLoader/releases/latest/download/PukeyModLoader-Setup.exe.sha256)

**Source version 0.0.2** · **API 1** · Tested with game build `1.0.1.3088`

[Installation](#installation) · [Add a mod](#try-a-mod) · [Updates](#update) · [Uninstall](#uninstall) · [Troubleshooting](#troubleshooting) · [Write mods](#write-mods)

## Installation

You only need **`PukeyModLoader-Setup.exe`**. It includes .NET 10, the C# compiler, UE4SS 4.0.0 and the in-game Mods menu. Once downloaded, setup works offline.

1. Close the game and the loader console. Run **PukeyModLoader-Setup.exe**.
2. Check the game folder detected by setup. If needed, click **Browse** and choose the folder Steam opens under **Manage → Browse local files**.
3. Click **Install**. When you see **Ready to play**, launch the game from Steam.
4. Select **Mods** between **Continue** and **Settings** on the title screen, or press **F10**.

Setup saves the original Steam launcher as `PUKEY_GODDESS_SHOT_TRICK.exe.bak`. **Keep the backup and the installed `Reflux` folder** until you uninstall. The game uses `Reflux/bin/Reflux.dll` every time it starts.

<details>
<summary>Verify your download</summary>

The installer is unsigned. Download the [checksum file](https://github.com/vaiserYT/PukeyModlLoader/releases/latest/download/PukeyModLoader-Setup.exe.sha256) from the same release. In the download folder, run this PowerShell command and compare the hash with the one in the checksum file.

```powershell
Get-FileHash .\PukeyModLoader-Setup.exe -Algorithm SHA256
```

</details>

## Try a mod

1. Open **Mods → Add mod**. If you downloaded a ZIP, extract it first.
2. Select the folder containing `mod.json`. To try the bundled **Session Monitor**, choose `Reflux/examples/Session` inside the game folder.
3. Click **Enable** next to the mod. Review the trust prompt before allowing code to run. For Session Monitor, look for `Session monitor started` in the loader console.

**Only enable code you trust.** Scripts and DLLs run with your Windows account's permissions. Trust is recorded by mod ID in `Reflux/loader.json`. Review updates before replacing trusted code. Keep your local configuration private.

| Menu action | What happens |
| --- | --- |
| **Add mod** | Copies the selected folder into `mods/<id>.disabled` beside the game executable. |
| **Enable / Disable** | Removes or adds the `.disabled` suffix. Scripts can reload immediately. Content packages and launch options require a restart. |
| **Actions** | Shows buttons provided by running mods. |
| **Remove** | Moves the mod to `Reflux/Removed` after confirmation. Its settings stay in `Reflux/Data`. |

## Update

When you launch the game, Pukey checks for a [newer stable release](https://github.com/vaiserYT/PukeyModlLoader/releases/latest). It verifies the installer, updates the loader and resumes your game automatically. The console may close briefly. You can still play offline.

To turn off automatic updates, set `"autoUpdate": false` in `Reflux/loader.json`. This is useful for custom builds. CLI commands such as `check`, `status` and `console` skip the release check.

<details>
<summary>How automatic updates work</summary>

The launcher waits up to four seconds for GitHub to report the latest version. If the check fails or the download is rejected, the game starts with the installed version. Pukey verifies the file size, SHA-256 and version before running setup. Setup waits for the loader to close, applies the update and resumes the game with the same arguments. If installation fails, setup attempts to restore the previous files. Check `Logs/setup-*.log` in the game folder for details.

</details>

### Manual update or repair

Close the game and console, run the new `PukeyModLoader-Setup.exe` and choose **Update / Repair**. The same option restores missing files. Setup preserves mods and settings. If it finds a conflicting file, review the path in the message and back up your changes before retrying.

## Uninstall

Close the game and console. Run [PukeyModLoader-Setup.exe](https://github.com/vaiserYT/PukeyModlLoader/releases/latest/download/PukeyModLoader-Setup.exe) again, choose **Uninstall** and confirm. Wait for **Original launcher restored**. Setup removes unchanged files it installed and keeps your mods, settings and logs.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Game not found | Use **Browse** to select the folder containing `PUKEY_GODDESS_SHOT_TRICK.exe`. |
| Missing Mods button | Look in the newest `Logs/*.log` beside the game executable for `UE4SS adapter connected.` and `[UMG] title`. UE4SS writes its own log under `PUKEY_GODDESS_SHOT_TRICK/Binaries/Win64/ue4ss/UE4SS.log`. |
| Existing UE4SS file differs | Pukey preserves unrecognized files. Review any previous adapter installation before retrying. |
| Package still present after a crash | Close the game and run `.\Reflux\bin\Reflux.exe clean`. Changed or unknown files are preserved. |
| Script fails to load | Run `.\Reflux\bin\Reflux.exe check <id>` and inspect the first error. Redact local paths before sharing logs. |

<details>
<summary>Where setup puts files</summary>

The Win64 shipping executable stays unchanged. Keep the installation receipts in `Reflux` so setup can verify and restore files.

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

</details>

## Write mods

The installer includes the C# API, compiler, examples and `Reflux/MODDING.md`. Open PowerShell in the game folder to generate a disabled mod and check it without running its code.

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
| Find, spawn and move actors, observe the world, attach and manage components | [Actor and Component API](Reflux/MODDING.md#actors-and-components) · [Scene test](Reflux/examples/SceneTest/Main.cs) |
| Windows, HUDs, buttons, sliders and notifications | [UI API](Reflux/src/Api/UI.cs) |
| Texture, material, mesh and sound swaps | [Asset API](Reflux/src/Api/Content.cs) |

Generate the optional typed Unreal SDK from your local game with [these steps](Reflux/MODDING.md#generate-the-sdk-on-first-use-or-after-a-game-update). Managed classes live in Pukey. Unreal observers cannot cancel the original function or rewrite its arguments. Custom resources must be cooked for the game.

<details>
<summary>Try the interactive UI demo</summary>

Create the interactive UI demo from the game folder.

```powershell
.\Reflux\bin\Reflux.exe new example.ui --ui
.\Reflux\bin\Reflux.exe check example.ui
```

Review `mods/example.ui.disabled/Main.cs`. In **Mods**, select **Refresh → Enable** for the demo, confirm trust and return to the title screen. Move the slider or choose **Change texture** to see a C# callback update a native UMG panel.

</details>

## Build and test

These instructions are for contributors building the loader itself. Use a separate checkout and the **[.NET 10 SDK for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0)**.

If the build cannot find the SDK, run `dotnet --list-sdks` and check for the x64 .NET 10 SDK.

<details>
<summary>Install, update or uninstall a source build</summary>

### Install from source

1. Close the game and the loader console. In Steam, open the game's **Manage → Browse local files** menu.
2. Download this repository with **Code → Download ZIP** and extract it, or clone it into a separate folder.
3. Copy the **`Reflux`** folder into the game folder, beside `PUKEY_GODDESS_SHOT_TRICK.exe`. Keep its name. It is the runtime path used by the launcher.
4. Open PowerShell in the **game folder** and run

   ```powershell
   .\Reflux\build.cmd auto-ins
   ```

5. Wait for **Pukey Modloader is installed**. Start the game from Steam or open the usual game executable. Select **Mods** between Continue and Settings or press **F10** on the title screen.

The source build tests the loader and fetches [UE4SS v4.0.0](https://github.com/UE4SS-RE/RE-UE4SS/releases/tag/v4.0.0) if the archive is missing. It verifies the archive's SHA-256 before use. To supply it manually, put [UE4SS_v4.0.0.zip](https://github.com/UE4SS-RE/RE-UE4SS/releases/download/v4.0.0/UE4SS_v4.0.0.zip) in `Reflux/adapters/` beforehand.

### Update a source build

Set `"autoUpdate": false` in the installed `Reflux/loader.json` before launching a development build. Copy the new source files over the existing `Reflux` folder and rerun `.\Reflux\build.cmd auto-ins`. Merge the files in place so the receipts, data and settings survive. If Steam replaced the launcher during a game update, check `.\Reflux\bin\Reflux.exe status` first. A backup mismatch stops installation. Preserve the old backup and verify the installed game version before continuing.

### Uninstall a source build

For source builds, run this from the game folder **before removing any loader files**.

```powershell
.\Reflux\build.cmd uninstall
```

This restores the verified original launcher and removes unchanged UE4SS files installed by Pukey. Modified adapter files, mods, settings and logs are preserved. Run `.\Reflux\build.cmd status` to check the result.

Wait for **Original launcher installed** before deleting the installed `Reflux` folder. Save any local files you want to keep first, especially `loader.json`, `Data/`, `Removed/` and `SDK/` inside that folder. The game's `mods/` and `Logs/` folders are separate.

</details>

### Build the installer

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

PukeyModLoader is an independent community project. The game, its assets, the generated SDK and UE4SS binaries are excluded from this repository. The verified UE4SS archive has SHA-256 `251ad0d1381a241750e036f5918cbf2b5d7ec58ebc608cb2dd09d459d0c81e45`.
