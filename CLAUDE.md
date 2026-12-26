# Working on this repo (for AI assistants and developers)

A SimHub plugin (`SavuLeds.Plugin.dll`, display name "Simucube Wheel LEDs") that drives the LEDs of
Simucube **Savu Pro** and **Valo GT-23** wheels through Simucube's SC-API. Read `README.md` for what it
does from a user's point of view; this file is about changing it.

## Hard constraints (don't break these)

- **Compiler: Windows' built-in `csc.exe` from .NET Framework 4** (`%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe`).
  That is **C# 5**: no string interpolation (`$"..."`), no `?.`, no `nameof`, no expression-bodied
  members, no tuples, no `out var`, no auto-property initialisers. Use `string.Format`, explicit null
  checks and full property bodies. Users build on their own PC with nothing installed, so no NuGet, no
  Visual Studio project, no SDK-style tooling.
- **32-bit.** SimHub is a 32-bit process and its `scap_wrapper.dll` is 32-bit; the demo and tools must
  be built with `/platform:x86`.
- **References only SimHub's own DLLs** (`SimHub.Plugins.dll`, `GameReaderCommon.dll`) plus the .NET
  Framework. Don't add third-party libraries. JSON is parsed with small regexes on purpose (no
  JSON library available without NuGet).
- **Keep the plugin class name `SavuLedsPlugin`** and the DLL name: SimHub remembers enabled plugins
  by class name, and users' property bindings use `SavuLedsPlugin.*`.
- **Never call SC-API on SimHub's thread.** SC-API calls take ~15 ms. `DataUpdate` only copies a small
  `GameState` snapshot; a background thread (`WorkerLoop`) renders and sends.
- **Only send when a colour changed**, and at most ~30 updates/s in game (~15/s idle): the wheel link
  is wireless.
- **Keep Tuner running throughout a simulator session.** `TunerGuard` requires a fresh idle report and a clear process check at each action. Run `tests\TestGuard.ps1` before installing.

## Layout

| File | Role |
|---|---|
| `src/SavuLedsPlugin.cs` | SimHub entry point (`IPlugin`, `IDataPlugin`). `Init` publishes properties and starts the worker; `DataUpdate` reads SimHub properties into a `GameState`; `WorkerLoop` connects, waits for the wheel to settle, renders and sends; wheel-swap detection and Tuner restart. |
| `src/TunerGuard.cs` | Gates Tuner restarts using the last SimHub idle sample and a fresh process check. Offline tests live in `tests/TestTunerGuard.cs`. |
| `src/SavuRenderer.cs` | `GameState` (what the renderer needs), `WheelLayout` (which LED index does what, per wheel), `WheelRenderer` (game state -> one colour per LED: rev lights, flags, spotter, pit, start-up, idle). **Most visual changes happen here.** |
| `src/ScapDevice.cs` | P/Invoke to `scap_wrapper.dll`: enumerate devices, open the first supported product id, update/release LEDs, connection checks. |
| `src/CarData.cs` | Per-car shift points: iRacing session info, then an optional data-provider folder (`C:\ProgramData\SimucubeWheelLeds\cardata`, see `DATA-PROVIDERS.md`). `IracingLive()` reads iRacing's live per-gear shift lights. |
| `src/RevPattern.cs` | The car's rev-light pattern (colours, order, blink) stretched over the wheel's rev LEDs; a default green/yellow/red fill without provider data. |
| `src/AsusAura.cs` | Idle glow: built-in animated lime/cyan wave, or a mirror of ASUS Armoury Crate's Aura effect if installed. Namespace `AuraFxEngine`. |
| `src/SavuDemo.cs` | `-Demo`: runs every effect on the attached wheel with fake data (SimHub must be closed). |
| `ledmaps/*.json` | Verified LED index maps for both wheels (documentation; the code's source of truth is `WheelLayout`). |
| `docs/savu_pro_buttons.svg` | Diagram of the Savu Pro's buttons and dials by position, with each one's LED number and default colour. Use it to turn "the top-right button" into an LED number. Buttons are deliberately unnamed (users map them differently). Update it when LEDs or colours change. |
| `tools/ScapLedTest.cs` | Command-line LED mapper: light LEDs by index, ranges, palettes. Usage at the top of the file. |
| `build_install.ps1` | Builds plugin + demo; installs into SimHub (`-BuildOnly`, `-Demo`, `-SimHub <folder>`). |

Data flow: SimHub `DataUpdate` (~60 Hz) -> `GameState` snapshot (volatile field) -> worker thread every
33 ms -> `WheelRenderer.Render(layout, state)` -> compare with last frame -> `ScapDevice.Update`.

## Build and test

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\TestGuard.ps1        # offline restart safety checks
powershell -ExecutionPolicy Bypass -File .\build_install.ps1 -BuildOnly   # compile only: always run after a change
powershell -ExecutionPolicy Bypass -File .\build_install.ps1 -Demo        # see it on the wheel (SimHub closed)
powershell -ExecutionPolicy Bypass -File .\build_install.ps1              # install (SimHub closed)
```

- There's no unit-test project. `-BuildOnly` must pass; then check on the wheel with `-Demo`, or install
  and look at the SimHub properties `SavuLedsPlugin.Status`, `.Connected`, `.Layout`, `.LastError`.
- **Installing needs SimHub closed** (it locks the DLL). Ask the user before closing SimHub, and never
  while they're driving.
- Without the wheel attached you can only build. Say so rather than claiming a change works.

## Recipes

For any change to what the lights show, follow the skill `.claude/skills/change-wheel-lights/SKILL.md`
(pin down the request, find the code, edit, build, demo, install, report). The recipes below are the
common cases.

### Change a button colour or brightness
`src/SavuRenderer.cs`, `WheelLayout.SavuPro`: `Buttons` (LED indices) and `ButtonColours` (same order,
`Rgb.Hex(0xRRGGBB)`). Idle dimming: `WheelRenderer.IdleButtonBrightness`, `GroupDimBrightness`.

### Change flag / spotter / pit colours or behaviour
`WheelRenderer` in `src/SavuRenderer.cs`: colour constants at the top of the class, the per-state logic
in `Render`. Flags come from `ReadFlag` in `SavuLedsPlugin.cs` (SimHub's `DataCorePlugin.GameData.Flag_*`).

### Add a new wheel
1. Find its SC-API product id: run `tools/ScapLedTest.cs` (build with `/platform:x86`, run from SimHub's
   folder) or check `SavuLedsPlugin.Status` with the wheel attached.
2. Map its LEDs by index with `ScapLedTest.exe <productId> single <i>` / `gradient` / `palette`, and record
   it in a new `ledmaps/<wheel>_led_map.json`.
3. Add a `WheelLayout` in `src/SavuRenderer.cs` (`Rev` in display order, groups, buttons) and add it to
   `WheelLayout.All`.
4. Add the product id to the `ScapDevice` constructor call in `SavuLedsPlugin.cs`.
5. Build, then `-Demo` with the wheel attached.

### Add a game folder for car data
One line in `GameFolders` in `src/CarData.cs` (SimHub's `DataCorePlugin.CurrentGame` name -> folder),
and the table in `DATA-PROVIDERS.md`.

### Add a SimHub property
`this.AttachDelegate("Name", () => value);` in `Init` (shows as `SavuLedsPlugin.Name`). Keep the getter
cheap and thread-safe (it's called on SimHub's thread).

### Add a setting / settings page
Not built yet. SimHub plugins can add a WPF page (`IWPFSettingsV2`) and persist settings with
`this.ReadCommonSettings<T>()` / `this.SaveCommonSettings()`. Build the UI in code, or load XAML with
`System.Windows.Markup.XamlReader.Parse` (csc can't compile `.xaml` files); add `/reference:` for
`PresentationFramework.dll`, `PresentationCore.dll`, `WindowsBase.dll` and `System.Xaml.dll` in
`build_install.ps1`. Check the page at 200% Windows scaling.

## Things learned the hard way

- These wheels report a blank manufacturer id, which is why SimHub's own Simucube LED device can't
  drive them and this plugin exists.
- Opening a wheel right after it attaches (Tuner still setting it up) can jam Tuner's LED link: the
  plugin waits 20 s (`SettleMs`) before taking the LEDs.
- After a wheel swap the old SC-API handle keeps accepting updates for the old wheel; the plugin checks
  the attached uid every 10 s and reopens on two mismatches, then requests a guarded restart. Tuner is restarted
  once per new wheel (`restartedFor`), never again until a wheel connects: the restart itself detaches
  the wheel, and counting that as another swap looped every minute (2026-12-18). A wheel plugged in after
  the plugin started with none attached jams the same way, so it also gets one restart, unless Tuner
  started less than 90 s ago (it sets the wheel up fresh then, e.g. at sign-in).
- If the LEDs freeze on one frame and even `ScapLedTest` can't change them, Simucube Tuner's link is
  stuck: restarting Tuner fixes it.
- iRacing's live shift-light RPMs (`PlayerCarSLFirstRPM`, `SLLastRPM`, `SLBlinkRPM`, `SLShiftRPM` in the
  telemetry) match the in-car dash exactly and change per gear; prefer them over any table.

## Style

- Comments explain *why* (and what was observed), not what the next line does.
- Keep user-facing text (README, statuses) plain and short.
- Update `README.md` / `DATA-PROVIDERS.md` when behaviour or setup changes.
