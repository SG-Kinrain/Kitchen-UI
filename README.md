# Kitchen-UI

A desktop agent shell that is not a chat window.

The usual coding agent gives you a text box and hides its work. This is the opposite: a **pet** that sits on the
desktop, and a **kitchen** you pull down when you have something to say. You collect what the machine already has —
screenshots, files, windows that are open — onto a countertop, wire them together with **verbs** (`do`, `write`,
`read`, `edit`, `delete`, `reference`, `fork`), and fire. While it runs, the pet says what it is doing, a traffic
light slows it down when it starts drifting, and a flow screen shows every step it took — each one a thing you can
send back to the countertop and ask about, or fork from.

The verb on a line is also the permission: `read` and `reference` are read-only, and only what a writing verb points
at may be modified.

## Status

First version, running on Windows. The shell, the interaction language and a mock controller are real; the agent
controller (`tcode-headless`), desktop perception (real windows, screen capture, image clipboard, global hotkeys) and
the desktop pet's click-through are **not wired in yet**. See [What is not done](#what-is-not-done).

## Requirements

- **Windows 11** (x64, a processor with AVX2 — anything from about 2015 on).
- **.NET SDK 11.0.100** — the version is pinned in `src/Kitchen/global.json`. `winget install Microsoft.DotNet.SDK.11`
  or the installer from <https://dot.net>.
- No Rust, no C++ toolchain: Fuju's native code ships prebuilt in its NuGet package.

## Build and run

```powershell
cd src/Kitchen
dotnet run --project Kitchen/Kitchen.csproj
```

The pet appears near the bottom right of the screen. Click it to pull the kitchen down; click it again (or the
close button in the kitchen) to put it away. `Ctrl` + mouse wheel flips between the prep screen and the flow
screen.

Set `KITCHEN_UI_DEMO=1` before starting to open the kitchen immediately, which is what the screenshots in the
issue tracker use.

```powershell
$env:KITCHEN_UI_DEMO = "1"
dotnet run --project Kitchen/Kitchen.csproj
```

Tests:

```powershell
cd src/Kitchen
dotnet test
```

## How it is built

```
src/Kitchen/
  Kitchen/
    MainApp.cs          the application: one pet window, and the kitchen window it opens
    Core/
      Domain.cs         snapshots, cards, verbs, edges, steps, rounds
      AppState.cs       everything the two windows share
      MockEngine.cs     the stand-in controller: a scripted round with a yellow light
      MotionKit.cs      the motion vocabulary — nothing linear, springs where it follows the pointer
      Tokens.cs         palette and measures
      I18n.cs           every string, loaded from I18n/*.json
    I18n/
      zh-Hans.json      the strings, one file per culture; adding a language is adding a file
      en.json
    Platform/
      IDesktopAdapter.cs  the boundary to the operating system — the only place that may call Win32
    Views/
      PetView.cs        the pet: breathing body, traffic ring, bubble, drag, click
      KitchenView.cs    the curtain: window strip, verb rail, tray
      PrepScreen.cs     the countertop: cards, bezier lines, fire
      FlowScreen.cs     the flow: every step, send back, fork
      Widgets.cs        pills, icon buttons, dots
  Kitchen.Tests/        tests that mount views without a window (Fuju.Testing)
```

### The boundary that keeps it portable

No view, no state and no controller may call Win32, UI Automation, the clipboard or a hotkey API directly. Everything
of that kind goes through `IDesktopAdapter`, implemented today by `WindowsDesktop` (which returns `false` for what it
does not do yet). That is what keeps a Linux or macOS port a matter of writing one adapter instead of rewriting the
interface — and it is why the shell is not full of `#if WINDOWS`.

### Motion

All motion eases: `MotionKit` holds the curves (ease-out for arrivals, ease-in for departures, a symmetric curve for
things travelling between two places) and the springs. Nothing is linear. Durations stay between 140 and 380 ms.

### Text

No string is written in a view. `I18n.T("key")` reads `I18n/<culture>.json` from the assembly, falls back to
`zh-Hans`, and then to the key. The interface follows the system language, and adding a language is adding a file.

### Icons

Icons come from `Fuju.Icons.Fluent` (Fluent UI System Icons, MIT). No icon is ever drawn as text or an emoji; the
meaning is a tooltip.

## What is not done

These are known and deliberate for the first version:

- **The controller is mocked.** `MockEngine` plays a fixed round. Wiring `tcode-headless` in means implementing
  `Start`, `Steer`, `Abort` and `Fork` over its protocol.
- **Desktop perception is stubbed.** `WindowsDesktop` returns nothing: no real window list, no screen capture, no
  image clipboard, no global hotkey. `Ctrl`+`V` works only when the kitchen window has focus.
- **The kitchen covers the screen (maximised), not a floating window.** The fire button sits at the left of the
  countertop bar for now; making that bar stretch across is a layout fix left for the next pass.
- **The pet does not click through.** The transparent area of its window still takes the pointer; there is no
  `WS_EX_TRANSPARENT` yet.
- **Ctrl + wheel** is wired on the kitchen root; a child that scrolls may swallow it.
- **Previews are schematic.** A snapshot's picture and a window's picture are drawn by the interface from their
  kind and colour, not captured from the screen; real thumbnails arrive with the desktop adapter.

## Licence

MIT. See [LICENSE](LICENSE).
