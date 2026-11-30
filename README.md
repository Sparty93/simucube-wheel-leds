# Simucube Wheel LEDs for SimHub

A SimHub plugin that drives the LEDs on Simucube **Savu Pro** and **Valo GT-23** wheels:

- **Rev lights** at the car's own shift points. In iRacing, the car's live shift-light RPMs for the
  current gear, the same values the in-car dash uses.
- **Flags** (yellow, blue, white, checkered, black, red, ...) on the wheel's side LEDs.
- **Spotter**: car left / car right on that side.
- **Pit lane**: limiter on/off and speeding warning.
- **Engine start** animation and an **idle glow** when no game is running.

SimHub's built-in Simucube LED support doesn't recognise these wheels (they report no manufacturer
id), so this plugin talks to them directly through Simucube's SC-API, using the `scap_wrapper.dll`
SimHub already ships.

It's a hobby project made for one rig. It works well there, but comes with no support or guarantees.
Made and tested with **iRacing**; other games get SimHub's generic RPM and redline.

## What you need

- Windows 10 or 11
- [SimHub](https://www.simhubdash.com/)
- Simucube Tuner, with a **Savu Pro** or **Valo GT-23** wheel. Other wheels aren't supported: each
  wheel needs its own LED map (see `ledmaps/` and `src/SavuRenderer.cs`).
- Nothing else. The plugin is compiled on your PC by Windows' own C# compiler (part of .NET
  Framework 4, which every Windows 10/11 PC has). No Visual Studio needed.

## Install

1. **Download**: on GitHub, **Code > Download ZIP**, and unzip it anywhere. Or `git clone` it.
2. **Close SimHub completely**: right-click its tray icon > **Exit**. SimHub locks its plugin files
   while it runs.
3. **Open PowerShell in the unzipped folder**: in File Explorer, open the folder, click the address
   bar, type `powershell` and press Enter.
4. **Unblock the downloaded files** (Windows marks files from the internet as blocked):
   ```powershell
   Get-ChildItem -Recurse | Unblock-File
   ```
5. **Build and install**:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build_install.ps1
   ```
   It copies `SavuLeds.Plugin.dll` into SimHub's folder. If it says access is denied, run PowerShell
   as administrator (SimHub lives under Program Files). If SimHub isn't in
   `C:\Program Files (x86)\SimHub`, add `-SimHub "D:\path\to\SimHub"`.
6. **Start SimHub** and enable **Simucube Wheel LEDs** when it asks. If it doesn't ask:
   **Settings > Plugins**, tick it, restart SimHub.

## Check it works

- About 20 seconds after SimHub starts (the plugin waits for Simucube Tuner to finish setting up the
  wheel), the wheel lights up.
- In SimHub, **Available properties**, search `SavuLedsPlugin`: `SavuLedsPlugin.Status` reads
  `connected: savu_pro (...)` or `connected: valo_gt-23 (...)`. `SavuLedsPlugin.LastError` shows
  any problem.
- With SimHub closed you can run a 50-second demo on the wheel with fake game data:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\build_install.ps1 -Demo
  ```

## Shift points

| Game | Where the rev-light RPMs come from |
|---|---|
| **iRacing** | The car's own shift lights: live per gear (first light, all lit, flashing), from iRacing's telemetry. Nothing to set up. |
| Other games | SimHub's redline for the car, unless you add a data provider. |

The LED colours follow a default pattern (filling from both ends to the centre, green > yellow >
red, flashing at the shift point). To get each car's real dash pattern and shift points for other
games, you can add an open data source: see [DATA-PROVIDERS.md](DATA-PROVIDERS.md).

## Change the lighting effects

Colours and effects (button colours, rev-light colours, flag and spotter effects, brightness, the idle
glow) are set in the code, so changing them means a small code edit and a rebuild. The easiest way is
to let an AI coding assistant do it. The repo includes instructions written for one:

- `CLAUDE.md`: how the plugin works, the rules (old C# version, 32-bit, ...), how to build and test.
- `.claude/skills/change-wheel-lights/SKILL.md`: a step-by-step procedure for exactly this kind of
  change (find the right place, edit, build, demo on the wheel, install).
- `AGENTS.md`: points other AI tools at the same instructions.

**Which button is which** on the Savu Pro: buttons are identified by position and LED number, since
everyone maps them to their own functions. LED numbers are the lights' addresses, not button numbers,
and remapping buttons in Simucube Tuner doesn't change them. (The Valo GT-23 has only rev lights and
side LEDs.)

![Savu Pro buttons, dials and their LED numbers](docs/savu_pro_buttons.svg)

**With Claude Code** ([claude.com/claude-code](https://claude.com/claude-code)):

1. Get the repository with `git clone` (so your changes are tracked), or use the downloaded folder.
2. Open a terminal in the folder and run `claude`. It reads `CLAUDE.md` and finds the skill by itself.
3. Ask for what you want in plain words, mentioning your wheel. For example:
   - *"On my Savu Pro, make the inner button on the upper-right wing purple and the bottom-left button white."*
   - *"Make the idle glow dimmer, about half as bright."*
   - *"Flash the encoder rings blue when I get a blue flag, instead of solid."*
   - *"Make the rev lights fill from left to right instead of from both ends."*
   - *"Turn the idle glow off; just show the button colours."*
   - *"I have a Valo GT-23: make its side LEDs show the spotter in red instead of amber."*
4. It edits the code and builds. To see the change on the wheel or install it, it'll ask you to close
   SimHub first, then run the demo and install for you.

**With another AI assistant** (Codex, Cursor, Copilot, ...): open the folder in it and start with
*"Read AGENTS.md and CLAUDE.md, then ..."* followed by your request. Without one, the same files tell you
where each colour lives (`src/SavuRenderer.cs` for most of them); edit, then run `build_install.ps1`.

If you make something others might like (a nice effect, another wheel), a pull request is welcome.

## Good to know

- **Swapping wheels**: the plugin notices and reconnects by itself. After a swap it restarts
  Simucube Tuner once (only when you're not on track), because Tuner's LED link to the new wheel
  otherwise tends to freeze.
- **LEDs frozen on one frame**: quit Simucube Tuner (tray > Exit) and start it again.
- **Don't also add the wheel as a SimHub LED device** (Settings > Devices): two programs driving
  the same LEDs fight each other.
- **Idle glow**: an animated lime/cyan wave. If ASUS Armoury Crate is installed, the wheel mirrors
  your Aura lighting effect instead.
- **Updating**: download again and repeat steps 2–5.
- **Uninstalling**: close SimHub and delete `SavuLeds.Plugin.dll` from SimHub's folder.

## What's in here

| Path | What |
|---|---|
| `src/SavuLedsPlugin.cs` | The SimHub plugin: reads game data, runs the LEDs on a background thread |
| `src/SavuRenderer.cs` | What each LED shows; the wheel layouts (which LED index is where) |
| `src/ScapDevice.cs` | Finds and opens the wheel through SC-API |
| `src/CarData.cs`, `src/RevPattern.cs` | Shift points (iRacing, optional data provider) and the rev-light pattern |
| `src/AsusAura.cs` | Idle glow / ASUS Aura mirror |
| `src/SavuDemo.cs` | The `-Demo` program |
| `ledmaps/` | The verified LED maps of both wheels |
| `tools/ScapLedTest.cs` | LED mapping tool (light LEDs by index); usage at the top of the file |

## Licence

MIT, see [LICENSE](LICENSE). SimHub and Simucube Tuner are their makers' products; this project only
uses SimHub's plugin interface and the SC-API library SimHub ships.
