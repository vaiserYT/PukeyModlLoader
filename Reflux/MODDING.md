# Pukey C# modding guide

## Your first mod in three steps

1. From the game directory, run `.\Reflux\bin\Reflux.exe new my.firstmod`. Open `mods/my.firstmod.disabled/Mod.csproj` in your editor. The project references the installed SDK, so completion works with a .NET 10 SDK.
2. Edit `Main.cs` and run `.\Reflux\bin\Reflux.exe check my.firstmod`. This compiles the script alongside the enabled mods without running it or changing trust. Fix the first compiler error in the log if necessary.
3. Open **Mods** in the game, choose **Refresh** if necessary, then **Enable**. Review the code before approving. Enter `my.firstmod.hello` in the loader console. To load edits, disable and re-enable the mod. The folder loses its `.disabled` suffix while enabled, so reopen the project at its new path if your editor loses track of it.

The loader compiles the single entry file from `mod.json`. The project is for editing and local builds. For a multi-file mod, build a DLL referencing `Reflux/bin/Reflux.Api.dll` and set `entry` to its filename. Export one public class implementing `IMod`, one or more public managed classes, or both. The host supplies the shared API assembly.

## Write a two-file mod

Create `mods/example.greeter.disabled/` in the game folder. Give the mod a unique lowercase ID. Save both files directly in that directory.

**mod.json**

```json
{
  "id": "example.greeter",
  "name": "Greeter",
  "version": "1.0.0",
  "api": 1,
  "entry": "Greeter.cs"
}
```

**Greeter.cs**

```csharp
using Reflux.Api;

public sealed class Greeter : IMod
{
    public void OnLoad(IModContext ctx)
    {
        ctx.Log("Greeter loaded.");
        ctx.Hooks.Subscribe(Events.OpenMods, Phase.After,
            _ => ctx.Log("Mods opened."));
        ctx.Command("hello", "Print a greeting", _ => ctx.Log("Hello!"));
    }
}
```

Run `.\Reflux\bin\Reflux.exe check example.greeter` from the game folder. Enable **Greeter** in **Mods**, then close and reopen the panel. Look for `Mods opened.` in the console. Type `example.greeter.hello` to print `Hello!`. The loader prefixes commands with the mod ID.

### Manifest options and settings

| Field | Example | Behavior |
| --- | --- | --- |
| `entry` | `"Greeter.cs"` or `"Greeter.dll"` | Use a filename in the mod directory. Omit this field for content-only mods. |
| `requires` | `{ "example.core": "1.2.0" }` | Load the dependency first. A missing or older version fails validation. |
| `conflicts` | `["example.other"]` | Fail validation if both mods are enabled. |
| `priority` | `10` | Among mods whose dependencies are ready, lower numbers load first. The default is 0. |

Put English strings in `Locales/en.json` and read them with `ctx.Text("key")`. Language-specific strings override the English defaults. Use `ctx.ReadConfig<T>()` to load or create `Reflux/Data/<id>/config.json` and `ctx.WriteConfig(options)` to save changes. See [Session Monitor](examples/Session/Session.cs) and its [English strings](examples/Session/Locales/en.json).

For a content-only mod, put a standalone `.pak` or a matching `.pak`, `.utoc` and `.ucas` set directly in the mod's `Paks/` folder. Pukey stages copies for launch and removes unchanged copies on exit. See [the loose file example](#package-a-loose-file) or [the cooked content guide](#ship-new-content-or-override-a-package).

## Managed classes and menu actions

Run `.\Reflux\bin\Reflux.exe new example.coins --class` to generate the sample if it is missing. Enable **example.coins** and go to **Mods → Actions → Add 10 coins**. The startup handler changes the initial balance from 100 to 150. Each press adds 10. The count exists only in the mod and resets on reload.

Pukey owns the C# registry. These attributes do not register engine types, add members to existing Unreal classes or create Blueprint nodes. Button clicks travel from a UMG widget to the registered C# method. The loader sends the result and labeled properties back to the widget. Use **Refresh** for changes made outside the panel.

```csharp
using Reflux.Api;

[UClass]
public sealed class MyGameManager : UObject
{
    [UProperty(Label = "Coins")]
    public int Coins = 100;

    [UFunction]
    public void AddCoins(int amount) => Coins = checked(Coins + amount);

    [OnEvent(GameEvent.Start)]
    public void OnStart() => AddCoins(50);

    [UFunction(Button = "Add 10 coins")]
    public string Claim()
    {
        AddCoins(10);
        return $"Demo balance = {Coins} coins";
    }
}
```

Each public `[UClass]` needs a unique simple name and a public parameterless constructor. Pukey creates one instance per active mod. Derive from `Reflux.Api.UObject` to access `Context` after construction. Use `Context.Objects.Get<MyGameManager>()` to reach another class in your own mod. Combine it with the generated SDK through `Context.Game`.

- `[UProperty]` exposes a public scalar field or readable property. Read-only members stay read-only. Use `Label` for a short value next to the class's menu buttons.
- `[UFunction]` exposes a public synchronous instance method. Use scalar or string arguments and a scalar, string or void result. Avoid overloads. Only a parameterless method with a nonempty `Button` label appears in the menu.
- `[OnEvent(GameEvent.Start)]` runs on session start or hot enable and accepts an optional `GameSession`. Other transitions include `UnrealReady`, `TitleOpened`, `TitleClosed`, `ModsOpened`, `ModsClosed`, `ModEnabled` and `ModDisabled`. The last two can receive a string mod ID. Ready and title-open events replay for late subscribers. Use `Exit` for an optional integer exit code and `Unload` for cleanup. Event handlers return void or Task. Shutdown handlers must be synchronous.
- `[OnUnreal("/Script/Engine.PlayerController:ClientRestart")]` subscribes to an existing Unreal function. A handler may take one `UnrealCall`. Pass `Phase.Before` as the second attribute argument for a native Before observation. Delivery is asynchronous. Hooks and actions are removed on unload.

Try these commands in the loader console with the sample enabled. Method arguments use a JSON array. Property writes use a single JSON value.

```text
objects
get example.coins MyGameManager.Coins
set example.coins MyGameManager.Coins 200
call example.coins MyGameManager.AddCoins [25]
call example.coins MyGameManager.Claim
```

## Generated Unreal SDK

Generate the SDK locally using the steps below. Open `Reflux/SDK/Pukey.Game.g.cs` to explore the available types in the `Pukey.Game` namespace. The compiler and new starter projects reference `Reflux/SDK/Pukey.Game.dll` when present. The [GeneratedSdk example](examples/GeneratedSdk/Main.cs) uses the reflected `WB_Title_C` widget, changes the version label for 22 seconds, then restores its text and opacity. Import the folder through **Add mod** to try it. Keep it enabled until restoration finishes.

Use `ctx.OnTitleOpenedAsync` and await the SDK calls inside the handler. `ctx.Game.FindFirst<T>()` returns a typed wrapper or null for a loaded class without a live instance. `FindAll<T>()` returns all matching instances within the reply size limit. Wrappers identify an instance by class and full object name. Find the object again after a level change. Calls can fail if the class has unloaded or the object has disappeared.

Read fields with `await title.Version.Text.Get()` and call methods with `await title.Version.SetText("Hello")`. Prefer a setter when available. Direct `.Set(value)` on supported Boolean, int32, float and double fields bypasses the game's setter logic. A value can be transient or overwritten on the next frame. Save the original value and use a finally block to restore temporary changes.

### Generate the SDK on first use or after a game update

1. Run `.\Reflux\bin\Reflux.exe sdk capture` from the game folder, then open the main menu. The capture runs only on request.
2. Wait for the line `SDK capture complete` in the UE4SS log. Exit the game through its menu.
3. Run `.\Reflux\bin\Reflux.exe sdk generate`, then `.\Reflux\bin\Reflux.exe check`. Rebuild DLL mods that used changed types.

The snapshot covers classes and structures loaded at capture time. Types only loaded in other scenes may be absent. The generator keeps unsupported members in `SDK/capture.tsv`. Typed calls require public native BlueprintCallable instance methods with supported scalar parameters. Network calls, out parameters, delegates, static functions and Blueprint bytecode are excluded. Reflection names and signatures can change across builds.

## Read data from the running game

This is a complete replacement for `Main.cs`. It reads the title, logs VSync changes and adds a console command. It works when enabled after the title has already opened.

```csharp
using Reflux.Api;

public sealed class MyMod : IMod
{
    public void OnLoad(IModContext ctx)
    {
        ctx.OnTitleOpened(() =>
            ctx.Game.Version.Read(v => ctx.Log("Game " + v)));

        ctx.OnUnrealReady(() =>
            ctx.Game.VSync.Watch(on => ctx.Log($"VSync = {on}"), 1000));

        ctx.Command("width", "Read the configured screen width", () =>
            ctx.Game.ScreenWidth.Read(w => ctx.Log($"Width = {w}")));
    }
}
```

The C# host queues requests. PukeyBridge resolves the first live instance of the class and accesses its reflected properties on the Unreal game thread. The loader delivers results on its own callback thread. Keep handlers short and never wait for a reply inside a handler. Each request resolves its object again, so a reference can point to a new instance after a level change. With multiple instances, the first one may be different from the one you intended.

| Shortcut | Unreal class | Property | C# type |
| --- | --- | --- | --- |
| `ctx.Game.Version` | `WB_Title_C` | `Version.Text` | `string` |
| `ctx.Game.ScreenWidth` | `BCS_GameUserSettings` | `ResolutionSizeX` | `int` |
| `ctx.Game.ScreenHeight` | `BCS_GameUserSettings` | `ResolutionSizeY` | `int` |
| `ctx.Game.VSync` | `BCS_GameUserSettings` | `bUseVSync` | `bool` |

### Discover paths

Enter these commands in the loader console while the game is on its title screen. The standalone test console has no Unreal connection.

```text
inspect WB_Title_C
inspect WB_Title_C Version
read WB_Title_C Version.Text
inspect BCS_GameUserSettings
read BCS_GameUserSettings ResolutionSizeX
```

The same queries work in a mod. Put these snippets inside a title handler where `ctx` is your context.

```csharp
var title = ctx.Game.Find("WB_Title_C");
title.Inspect(info => ctx.Log(string.Join(", ", info.Properties)));
title.Read<string>("Version.Text", v => ctx.Log(v), error => ctx.Log(error));
var opacity = new GameProperty<float>(title, "Version.RenderOpacity");
var subscription = opacity.Watch(a => ctx.Log($"Alpha = {a}"), 200);
ctx.Timers.After(10000, subscription.Dispose);
```

Use exact Unreal names. A path can include up to 12 named fields. Supported results include numbers, Boolean values, enum values, strings, text, names and full object names. Select a scalar member inside a struct. Array indexing and bulk object serialization are unavailable. Inspect lists reflected property and function names including inherited members. A listed function is not necessarily callable from a mod.

`Read` delivers one result. `Watch` samples the initial value and subsequent changes, skipping repeated values. A missing object can reappear, so a watch retries after errors. Repeated identical errors are suppressed. Use the optional error handler to handle missing objects and timeouts. Use the correct type, as a failed conversion stops that subscription.

### Change a widget

```csharp
ctx.Game.Title.SetText("Version", "Custom title");
ctx.Game.Title.SetOpacity("Version", 0.85f);
```

These helpers call UMG setters on a TextBlock or Widget. Use the widget path, omitting the property name. Game animations can overwrite edits. Changes are not automatically reverted. Use the generated SDK for additional typed fields and methods.

### Events, hooks and timers

| Helper | Behavior |
| --- | --- |
| `ctx.OnUnrealReady(action)` | The UE4SS adapter connected. Also fires immediately if already connected. |
| `ctx.OnTitleOpened(action)` | The title became interactive. Also fires immediately if already open. |
| `ctx.OnTitleClosed(action)` | The title started closing, including the exit fade. |
| `ctx.OnModsOpened(action)`, `ctx.OnModsClosed(action)` | The loader handled a panel transition. |
| `ctx.OnModEnabled(id => ...)`, `ctx.OnModDisabled(id => ...)` | A mod changed its enabled state. Packages can require a restart. |
| `ctx.Timers.After(250, action)`, `ctx.Timers.Every(1000, action)` | Schedule callbacks in milliseconds on the loader loop. |
| `ctx.Hooks.Before(name, handler)`, `ctx.Hooks.After(name, handler)` | Subscribe to loader or custom events. Higher priorities run first. |
| `ctx.OnUnreal(path, callback)` | Observe an Unreal function asynchronously. The default phase is After. |

```csharp
ctx.Hooks.Before(Events.Enable, call => ctx.Log($"Enabling {call.Data}"));
ctx.Hooks.After(Events.Import, call => ctx.Log($"Imported {call.Data}"));
ctx.OnUnreal("/Script/Engine.PlayerController:ClientRestart",
    call => ctx.Log($"{call.Phase} {call.Function} on {call.ObjectName}"));
```

**Loader events.** A `Phase.Before` handler can call `call.Cancel()` for `Events.Launch`, `Events.OpenMods`, `Events.Import`, `Events.Remove`, `Events.Enable` and `Events.Disable`. The `UnrealReady`, `Title` and `CloseMods` notifications report completed transitions. Hook handlers with higher priority run first.

**Custom events.** Prefix the event name with your mod ID and a dot. Register the command in `OnLoad`. When a player runs `<id>.greet`, the loader calls the Before handlers, runs the action and calls the After handlers. Cancellation skips the action and the After handlers.

```csharp
string greeting = ctx.Id + ".greeting";
ctx.Hooks.After(greeting, call => ctx.Log($"Greeted {call.Data}"));
ctx.Command("greet", "Greet a player", name =>
{
    ctx.Hooks.Invoke(greeting, name, () => ctx.Log($"Hello, {name}!"));
});
```

**Unreal observers.** Use `ctx.OnUnreal` or `ctx.Hooks.ObserveUnreal(path, phase, handler)`. Native functions support Before and After. Blueprint functions support After only. The adapter retries registration until the function loads. Delivery is asynchronous even for Before. Observers receive the function path, phase and object name. They cannot cancel engine calls or change arguments or return values. Subscribe selectively because the bridge queue holds 128 notifications.

Dispose the returned handle to unsubscribe. The loader cancels pending callbacks, subscriptions and timers when a mod unloads. A write already dispatched to the game may still take effect. Create long-lived watches once in `OnLoad` or `OnUnrealReady` to avoid duplicate subscriptions on repeated menu visits.

The loader loop runs about every 100 ms. The minimum repeating interval is 100 ms. The bridge sends up to 16 requests per batch and waits up to 5 seconds for a dispatched batch. Each mod can have up to 128 active timers and requests combined. Short-lived changes can fall between samples. Use an event when every transition matters.

## Actors and components

PukeyModLoader 0.0.2 adds `ctx.Game.Actors`. Queries run on the Unreal game thread in the local player's current world. Use a full path to a **loaded** native class or Blueprint class. The generated SDK is optional.

```csharp
ctx.OnTitleOpenedAsync(async () =>
{
    var player = await ctx.Game.Actors.FindFirstAsync("/Script/Engine.PlayerController");
    if (player == null) return;
    ctx.Log(player.FullName);
    foreach (var component in await player.ComponentsAsync())
        ctx.Log(component.FullName);
});
```

Use `FindAsync(classPath)` for all matches, `ComponentAsync(classPath)` for one component and `ComponentsAsync(classPath)` for all components of that actor with the requested type. Pass a specific class when the result exceeds the 30,000-byte reply limit. With a generated SDK, use the generic overloads such as `FindFirstAsync<T>()` and `ComponentAsync<T>()`. Call `await actor.AsAsync<T>()` to bind a typed SDK view to that same instance.

### Create a temporary object

Use a concrete, spawnable class. This example adds a root scene component to an empty actor, moves it and reads the resulting world transform. Locations use centimeters and rotations use degrees in pitch, yaw, roll order. Scale is a multiplier.

```csharp
ctx.OnTitleOpenedAsync(async () =>
{
    var actor = await ctx.Game.Actors.SpawnAsync("/Script/Engine.Actor", default);
    try
    {
        var root = await actor.AddComponentAsync("/Script/Engine.SceneComponent");
        await actor.SetTransformAsync(new WorldTransform(
            new(10, 20, 30), new(15, 45, -5), new(2, 2, 2)));
        ctx.Log((await root.GetTransformAsync()).ToString());
    }
    finally { await actor.DestroyAsync(); }
});
```

- Actors and scene components expose `SetLocationAsync`, `SetRotationAsync`, `SetScaleAsync` and `SetHiddenAsync`. Static objects may reject movement. Movement uses teleport without sweeping for collisions.
- Components expose `Owner`, `IsActiveAsync` and `SetActiveAsync`. Scene components also expose `IsVisibleAsync` and `SetVisibleAsync`. Use `SetAssetAsync` on compatible mesh or audio components.
- `DestroyAsync()` requests native destruction. Use it on objects you created. The bridge also attempts to remove your additions on mod unload. Changes to existing objects are **not** automatically reversed.

### Watch a class

```csharp
ctx.Game.Actors.Watch("/Script/Engine.Pawn",
    appeared: actor => ctx.Log("Appeared " + actor.FullName),
    disappeared: actor => ctx.Log("Left " + actor.FullName),
    intervalMs: 500, includeExisting: true, error: message => ctx.Log(message));
```

The watcher compares snapshots. It can miss objects that exist for less than one interval. The minimum interval is 100 ms. Dispose the returned subscription to stop early. A disappearance can mean level travel or destruction. Use only the saved name in that callback. Live operations revalidate the object and can fail if it has left the world.

To test from the title screen, import `Reflux/examples/SceneTest` through **Mods → Add mod**. Enable the mod and look for `Scene test passed` in the console. The [example](examples/SceneTest/Main.cs) creates and removes a temporary actor and component without starting gameplay.

## Native windows, HUDs and notifications

From the game folder, run `.\Reflux\bin\Reflux.exe new example.ui --ui` if the demo is missing. Enable **example.ui**, then close Mods. Its panel uses the game's own UMG tree. Try **Change texture**, the slider and the notification toggle.

```csharp
var panel = ctx.UI.Window("Score tracker");
var score = panel.Text("Score 0");
var bar = panel.Progress("Goal", 0);
int points = 0;
bool alerts = true;
panel.Toggle("Notifications", alerts, value => alerts = value);
panel.Button("Add point", () =>
{
    points++;
    score.Value = $"Score {points}";
    bar.Value = System.Math.Min(1f, points / 10f);
    if (alerts && points == 10) ctx.UI.Notify("Goal reached");
});
```

Create the window once in `OnLoad`. Set a control's `Value` to update it, set `panel.Visible` to hide or show it, or call `panel.Dispose()` to remove it. The loader removes the mod's windows and handlers on unload. The slider callback fires after movement settles. Assignments from C# do not trigger input handlers.

`Window` and `Hud` take an anchor, offsets, width and a host widget class. Corner offsets point inward. Center offsets point right and down. A HUD omits the title area. Controls stack vertically with no scrolling. Keep the window within the viewport and use distinct positions for multiple panels. A mod can have 16 windows with 32 controls each. Text accepts a single line of up to 512 characters and is clipped for display.

The default host is `WB_Title_C`. The panel hides while Mods is open and during the title exit sequence. For a game HUD, supply the class of a live UserWidget with a CanvasPanel root as `host`. The adapter uses the first instance. Input remains under the game's control. Other host classes need testing in their own screens.

## Replace models, images and sounds

### Find usable asset paths

Run `.\Reflux\bin\Reflux.exe assets --objects SM_Dice_1`. The command derives object paths from the base game's indexed packages under `/Game` and `/Engine`. Use the exact case and spelling returned. Package filenames are hints, since a package can export several objects. `GameAssets.ObjectPath` expands a path like `/Game/Props/Chair` to `/Game/Props/Chair.Chair`.

### Change one live target

Use mounted assets from the game or a cooked mod package. The bridge resolves the target on the game thread, checks types, applies the setter and reads back the result. [UE4SS LoadAsset](https://docs.ue4ss.com/lua-api/global-functions/loadasset.html) may pause the game while loading an asset. Avoid loading assets every tick.

```csharp
ctx.Command("dice", "Change the left icon on a loaded board", () => ctx.Run(async () =>
{
    var board = ctx.Game.Find("BP_Board_C");
    string previous = await board.SetAssetAsync("RuleIcon_Left", AssetKind.StaticMesh,
        "/Game/Bacchus/Art/Enviroment/Fab_Asset/Dices/Meshes/SM_Dice_1");
    ctx.Log($"Previous mesh = {previous}");
}));
```

The example requires a live board that allows mesh changes. `Find` selects the first instance. Prefer a specific generated SDK view when multiple objects exist. On a view of the target itself, call `await view.SetAssetAsync(kind, asset)`. For a direct `IGameObject` target use an empty member path.

| AssetKind | Target | Resource |
| --- | --- | --- |
| Texture | UMG Image | Texture2D |
| TextureParameter | MaterialInstanceDynamic | Texture for an existing nonempty `parameter` |
| Material | MeshComponent | MaterialInterface for `slot`, default 0 |
| StaticMesh | StaticMeshComponent | StaticMesh |
| SkeletalMesh | SkeletalMeshComponent | SkeletalMesh using the same skeleton as the previous mesh |
| Sound | AudioComponent | SoundBase, including SoundWave or SoundCue |

A successful request returns the previous path when available. It can be empty, for example if an image previously had no texture. Store the result and explicitly restore a mounted asset on the same live instance before unloading if needed. Changes to existing game components can outlive a mod. They end when another write replaces them or the component is destroyed. A sound assignment does not start playback. A compatible skeleton alone does not guarantee animation or physics compatibility.

Import `Reflux/examples/AssetTest` through **Mods → Add mod** and enable **example.assettest** on the title screen to test texture, static mesh and sound swaps on detached components. The [sample](examples/AssetTest/Main.cs) checks both assignments without entering gameplay or starting audio. The [UI template](src/Host/Starter.cs) also demonstrates live texture switching on a visible Image.

### Ship new content or override a package

1. Run `.\Reflux\bin\Reflux.exe new my.art --content`. This creates a disabled data-only mod with a `Paks` directory.
2. Import your original assets into a compatible Unreal project. This game reports UE 5.8. For a global replacement, match the original package path, export name and asset type. Give additional content a unique path. [Cook and package for Windows](https://dev.epicgames.com/documentation/en-us/unreal-engine/packaging-your-project) using compatible project settings and IoStore. Include dependencies.
3. Put the matching cooked files directly under `mods/my.art.disabled/Paks`, for example `MyArt_P.pak`, `MyArt_P.utoc` and `MyArt_P.ucas`. Use an actual patch build for overrides. A suffix alone cannot fix an incorrectly cooked package. The loader's `pack` command only handles loose files. It cannot convert PNG, FBX or WAV source files into cooked objects.
4. Run `.\Reflux\bin\Reflux.exe check my.art`. Review the new and matching paths, enable the mod, then restart. Disable and restart to remove its effect. Temporary copies are cleaned up on normal exit.

The audit detects duplicate indexed project and engine asset paths across readable unsigned v8 IoStore containers, including differently named mods. It logs a warning for unsupported indexes. Standalone PAKs are outside this path audit. Path matches do not validate payloads, dependencies, engine compatibility or actual mount priority.

## Package a loose file

To build the sample from this repository, run these commands in the game folder. Use a fresh output filename on subsequent builds.

```powershell
New-Item -ItemType Directory -Force .\Reflux\examples\PackTest\Paks
.\Reflux\bin\Reflux.exe pack .\Reflux\examples\Loose .\Reflux\examples\PackTest\Paks\RefluxTest_P.pak
```

Import `Reflux/examples/PackTest` through **Add mod**. The archive contains a small text file for testing staging and cleanup. It has no visible gameplay effect.

## Examples and reference

- [Live API test](examples/LiveTest/Main.cs) reads real menu and settings data and sends the current text and opacity back to the widgets. Import its folder through **Add mod** for a smoke test.
- [C# data API](src/Api/Game.cs), [mod lifecycle](src/Api/Mod.cs), [hook types](src/Api/Hooks.cs)
- [UE4SS object properties](https://docs.ue4ss.com/lua-api/classes/uobject.html) and [reflection](https://docs.ue4ss.com/lua-api/classes/ustruct.html) describe the underlying adapter.
