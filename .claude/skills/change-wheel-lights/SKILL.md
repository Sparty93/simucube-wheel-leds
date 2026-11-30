---
name: change-wheel-lights
description: Change what the Simucube wheel LEDs show (button colours, rev-light colours or behaviour, flag/spotter/pit effects, idle glow, brightness) or add support for another wheel, then build, demo and install the SimHub plugin. Use when the user asks to change, recolour, add or fix anything the wheel lights do.
---

# Changing the wheel lights

Read `CLAUDE.md` first: C# 5 only (Windows' built-in compiler), 32-bit, no NuGet, never call SC-API on
SimHub's thread, keep the class name `SavuLedsPlugin`.

## 1. Pin down the request

Restate it in one line with the exact lights and colours, and ask only if it's genuinely ambiguous:
- **Which wheel**: Savu Pro, Valo GT-23, or both (they have different layouts).
- **Which lights**: rev lights, a named button (Savu Pro: headlight, wing, third, radio, mic, pit,
  minus, reset, two, swap, one, plus), encoder rings / side LEDs (flags + spotter groups), idle glow.
  Users usually describe a button by position ("top right") or by what it does in their own mapping:
  use `docs/savu_pro_buttons.svg` (positions -> name, LED number) and confirm with the user if unsure.
  LED numbers are not button numbers; remapping buttons in Tuner doesn't change them.
- **When**: always, in game only, idle only, on a flag / spotter / pit event.
- **Colour**: as hex `#RRGGBB`; translate names ("purple" -> `#A000FF`) and say which you picked.

## 2. Find where it lives

| Change | Where |
|---|---|
| Button colour | `src/SavuRenderer.cs`, `WheelLayout.SavuPro`: `ButtonColours` (same order as `Buttons`) |
| Brightness when idle | `WheelRenderer.IdleButtonBrightness`, `GroupDimBrightness` |
| Flag / spotter / pit / shift colours | colour constants at the top of `WheelRenderer` |
| What happens on an event | `WheelRenderer.Render` and its helpers (`PaintButtons`, `PaintGroupsAura`, ...) |
| Rev-light pattern / thresholds | `src/RevPattern.cs` (default pattern), `WheelRenderer` (fill, blink), `src/CarData.cs` (shift points) |
| Idle glow | `src/AsusAura.cs` (`DefaultChannels` for the built-in wave) |
| A new game signal (e.g. a new flag) | read it in `DataUpdate` / `ReadFlag` in `src/SavuLedsPlugin.cs` into `GameState`, then use it in `WheelRenderer` |
| Another wheel | "Add a new wheel" in `CLAUDE.md` |

Read the surrounding code before editing; keep the existing structure and comment style (why, not what).

## 3. Make the change

- Smallest change that does what was asked. Don't reformat unrelated code.
- If a value is used by both wheels, check the change makes sense on both layouts.
- Update `README.md` if the behaviour a user would notice changed.

## 4. Build

```powershell
powershell -ExecutionPolicy Bypass -File .\build_install.ps1 -BuildOnly
```

Fix any compiler error (most often a C# 6+ feature: rewrite it in C# 5) until it builds.

## 5. Show it on the wheel

Needs the wheel attached and awake, and **SimHub closed** (it holds the LEDs and locks the plugin file).
Ask the user before closing SimHub, and never while they're driving.

```powershell
powershell -ExecutionPolicy Bypass -File .\build_install.ps1 -Demo
```

The demo plays idle, engine start, a rev sweep, top gear, pit lane / limiter, spotter left and right,
then the flags, and prints each phase. Tell the user which phase shows their change.

## 6. Install

With SimHub still closed:

```powershell
powershell -ExecutionPolicy Bypass -File .\build_install.ps1
```

Then start SimHub. After about 20 s the plugin takes the wheel. Check the SimHub properties
`SavuLedsPlugin.Status` (`connected: ...`) and `SavuLedsPlugin.LastError` (empty). If SimHub runs its web
server, they're readable at `http://127.0.0.1:8888/api/GetProperty/SavuLedsPlugin.Status`.

## 7. Report

Say what changed (file, light, old -> new value), whether it was built, demoed on the wheel and
installed, and anything not verified. If git is in use, commit with a short message describing the
visible change.
