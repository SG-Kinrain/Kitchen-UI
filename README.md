# Kitchen-UI

A desktop agent shell built as a **new interaction language**, not another chat window.

Instead of a permanent text box and a Markdown scrollback, Kitchen-UI pairs a **desktop pet** with a **full-screen frosted kitchen curtain**:

- **Desktop Pet (ambient & running)**: Frameless, always-on-top, transparent with dynamic pointer click-through outside the pet & bubble. Drag to reposition; drop files/links/text or press `Ctrl+V` to capture snapshots; watch live status bubbles with inline **Stop / Steer / Allow** and a **3-second yellow traffic-light buffer** when a run drifts out of scope. Keeps running in the system tray even when the curtain is closed.
- **Kitchen Curtain (Screen 1 — Prep Countertop)**: Full-screen Acrylic-blurred overlay over the desktop. Top bar shows **live desktop windows with real thumbnails**; bottom drawer holds collected snapshots with 5 filters (`All / Time / Round / Kind / Near`) where fed items stay visible and sink to the end as *In context*; left rail provides verbs (`Do / Write / Read / Edit / Delete / Reference / Fork`) that act as both **semantic links and read/write permission boundaries**; firing launches cards in a staggered spring arc toward the pet before the curtain lifts.
- **Kitchen Curtain (Screen 2 — Execution Flow)**: Switch anytime with `Ctrl + Mouse Wheel` (or `Ctrl+1` / `Ctrl+2`, or the top-right screen dots). Every execution step is also a snapshot node that can be sent back to the countertop or forked into a new branch.

---

## Requirements

- **Windows 11** (x64 with AVX2).
- **.NET SDK 11.0.100** (pinned in `src/Kitchen/global.json`). Install via `winget install Microsoft.DotNet.SDK.11` or <https://dot.net>.
- **No Rust or C++ toolchain required**: Fuju's native library ships prebuilt inside its NuGet package (`Fuju.Native.win-x64`).

## Build and Run

```powershell
cd src/Kitchen
dotnet run --project Kitchen/Kitchen.csproj
```

If `.NET 11` is installed in a user-local directory such as `%USERPROFILE%\.dotnet`, set `DOTNET_ROOT` (or run through that `dotnet.exe`):

```powershell
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project src/Kitchen/Kitchen/Kitchen.csproj
```

### Demo Modes, Themes & Custom Pet

- `KITCHEN_UI_DEMO=1` — Open the full-screen Prep Countertop immediately with two linked cards.
- `KITCHEN_UI_DEMO=2` — Open the Execution Flow screen with a seeded round (including a yellow-light step).
- `KITCHEN_UI_DEMO=3` — Start a mock round immediately to preview the pet's live bubble and 3-second yellow buffer.
- `KITCHEN_UI_THEME=win11-light|win11-dark|liquid-glass` — Start with Windows 11 Light (default, Task View style), Windows 11 Dark, or the macOS Liquid Glass placeholder (can also be switched live via the top-bar theme icon or tray menu).
- `KITCHEN_UI_LANG=en` or `zh-Hans` — Start in English or Simplified Chinese (also switchable live).
- `KITCHEN_UI_PET_IMAGE=<path-to-png>` — Override the default bundled pixel-art mascot (`Assets/pet.png`) with your own transparent sprite.

### Run Tests

```powershell
cd src/Kitchen
dotnet test
```

## Shortcuts & Interactions

| Action | Gesture / Key |
| --- | --- |
| Open / close Kitchen curtain (draft preserved) | Click pet / Click tray icon / `Esc` |
| Switch Prep ↔ Flow screen | `Ctrl + Mouse Wheel` / `Ctrl+1` / `Ctrl+2` / Top-right dots |
| Capture clipboard (image, files, URL, text) as snapshot | `Ctrl+V` (on pet or kitchen) / Paste button |
| Capture files / text / links by drag | Drag & drop onto pet or kitchen curtain |
| Drag a window or snapshot onto the countertop | Press & drag any top window preview or bottom snapshot tile straight onto the countertop (or click to add) |
| Move cards on the countertop | Drag any card freely; cards stay locked to the pointer across repeated drags |
| Link two cards directly | Drag from the blue port on a card's right edge onto another card, then pick a verb in the midpoint popover |
| Link via the left verb rail | Pick a verb icon on the left rail, click source card, then target card (`Esc` cancels) |
| Remove a link or card | Click the midpoint verb pill to delete a link; click the card's corner `×` or focus + `Delete` |
| Fire from the short intent field | `Ctrl + Enter` or click **Fire** |

## Architecture

```
src/Kitchen/
  global.json                  pinned .NET 11.0.100 + Fuju.Sdk 0.1.0-preview.11
  Kitchen.slnx
  Kitchen/
    MainApp.cs                 application entry, tray icon, initial work-area pet placement
    Core/
      Domain.cs                SnapshotItem, WindowItem, CountertopCard, VerbEdge, StepNode, Verbs
      AppState.cs              reactive shared state across pet & kitchen windows
      MockEngine.cs            scripted controller stand-in (ready to swap for tcode-headless)
      MotionKit.cs             eased cubic-bezier & spring vocabulary (no linear animations)
      Tokens.cs                4-tier dark glass surface tokens & semantic accents
      I18n.cs                  Signal-backed runtime i18n loader (zero hardcoded UI strings)
    I18n/
      zh-Hans.json             Simplified Chinese strings (embedded resource)
      en.json                  English strings (embedded resource)
    Platform/
      IDesktopAdapter.cs       OS boundary (WindowsDesktop: Acrylic blur, click-through, frameless
                               overlay, PrintWindow live thumbnails, multi-format clipboard)
    Views/
      PetView.cs               frameless pet, breathing + spring hop, traffic ring, Steer bubble
      KitchenView.cs           full-screen frosted curtain, live window bar, verb rail, snapshot tray
      PrepScreen.cs            dot-grid countertop, glowing bezier links, card fly-away animation
      FlowScreen.cs            execution timeline, send-back & fork actions
      Thumbnails.cs            schematic previews used as fallback when no live raster is present
      Widgets.cs               reusable hover/pressed/focus-visible pills & Fluent icon buttons
  Kitchen.Tests/               20 headless UI & state tests powered by Fuju.Testing
```

## Design Guarantees

- **Zero linear motion**: Every transition and animation uses eased cubic-bezier curves or damped springs (`MotionKit`).
- **Icon-first, tooltip-explained**: Controls use `Fuju.Icons.Fluent` (MIT), never raw text glyphs or emoji.
- **Full i18n**: All visible copy comes from embedded `I18n/*.json` resources and updates live when toggled.
- **Portable OS boundary**: All Win32 interop stays inside `Platform/IDesktopAdapter.cs`; views and state remain cross-platform C#.

## Next Phase (Not Wired Yet)

- Replace `MockEngine` with a real `tcode-headless` adapter for live CLI/ACP agents (Claude Code, Codex, DeepSeek Harness, etc.), real per-turn diffs, approvals, and file-level rewind/fork.
- Add global OS hotkey registration and custom user-supplied pixel-art pet sprites.

## License

MIT. See [LICENSE](LICENSE).
