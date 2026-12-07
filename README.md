# Kitchen-UI

[English](README.md) | [简体中文](README.zh-CN.md)

A desktop agent workbench built as a **visual spatial interaction language**, not another chat box.

Instead of forcing you to describe open windows, directories, browser tabs, and code snippets in linear Markdown prompts, Kitchen-UI pairs an ambient **desktop pet** with a **full-screen frosted acrylic Kitchen curtain** where context nodes are staged, wired with explicit read/write permissions, and dispatched to modular coding agents.

> ⭐ If you find Kitchen-UI interesting or helpful, please consider giving the repository a **Star** — it really helps!

---

## Highlights

- **Ambient Desktop Pet & System Tray**: Frameless, always-on-top transparent mascot (`Assets/pet.png`, replaceable via `KITCHEN_UI_PET_IMAGE`) with dynamic pointer click-through. Drag to reposition, drop files/URLs/text or press `Ctrl+V` to capture snapshots, and control running tasks inline via **Stop / Steer / Allow** and a **3-second yellow-light buffer**.
- **Prep Countertop (Win11 Task View Style)**:
  - Top strip of **live desktop windows** with real `PrintWindow` / DWM compositor thumbnails and true aspect ratios.
  - Bottom **snapshot tray** with 5 filters (`All / Time / Round / Kind / Near`), lazy loading, and *In context* sinking.
  - Left **verb rail** (`Do / Write / Read / Edit / Delete / Reference / Fork / -> / Custom`) acting as both semantic links and **read/write permission boundaries**, with directional arrowheads, bidirectional loopback curves, inline midpoint popover, and double-click verb editing.
  - Zoomable (`Alt + Wheel`) & pannable (`Space + Drag` / Middle-drag) canvas; cards support optional notes and staggered spring fly-away animation on **Fire** (`Ctrl + Enter`).
- **Collapsible & Resizable Right Workspace Drawer**:
  - **Files & Code Viewer**: Browse workspace directories, drag folders/files or **highlighted code snippets** straight onto the countertop.
  - **Git**: Inspect branch status, uncommitted changes, and recent commit history (all draggable onto the countertop).
  - **Browser**: Multi-tab embedded WebView2 (editable URL bar, resizable viewport, expand/collapse) + zero-config **Windows UIA** live external browser tab capture (Vivaldi, Edge, Chrome, Brave, Opera).
  - **Tools Hub**: Quick launcher for terminal, refresh, Spotlight preview, and diagnostic logs (`%LOCALAPPDATA%\Kitchen\logs\kitchen.log`).
- **Modular Execution Backends, Safety Modes, Models & Reasoning Effort**:
  - Switch seamlessly between **Codex** (`codex app-server --stdio`), **OpenCode** (`opencode acp`), **tcode** (`tcode-headless`), and offline **Mock** (zero API spend for UI testing).
  - **3 Execution Modes**: **Ask Approval** (`on-request` + `workspace-write`), **Auto Review** (`auto_review` risk subagent), and **Full Access** (`never` + `danger-full-access`).
  - Dynamic **per-backend model discovery** and **per-model reasoning effort tiers** (`minimal / low / medium / high / xhigh`).
  - Create new sessions, attach existing sessions (auto-hydrating historical turns), or **fork** locked/running sessions.
- **Execution Flow & Embedded Desktop MCP + Spotlight**:
  - Smart auto-following timeline (pauses when you scroll/drag up, resumes at bottom), 3-tier step hierarchy (active running > sensitive-action highlight even in Full Access > recessed completed), auto-collapsed prior rounds, and lazy step loading.
  - Embedded Streamable HTTP MCP server exposing bounded Windows UIA inspection (`desktop_list_windows`, `desktop_inspect_window`) and click-through **Spotlight** overlays (`spotlight_show`, `spotlight_clear`).

---

## Requirements

- **Windows 11** (x64, AVX2) — core UI and state layer are cross-platform C#, with Win32/UIA/DWM/WebView2 bindings in `Platform/`.
- **.NET SDK 11.0.100** (pinned in `src/Kitchen/global.json`). Install via `winget install Microsoft.DotNet.SDK.11` or <https://dot.net>.
- **Optional (for live agent backends)**: `codex` CLI (`@openai/codex`), `opencode` CLI, or `tcode-headless`; **Mock** mode works completely offline with zero external dependencies.
- **No Rust or C++ toolchain needed** for building: Fuju's native runtime ships prebuilt inside its NuGet package (`Fuju.Native.win-x64`). Native AOT publish requires the standard Windows C++ build tools (MSVC linker).

---

## Quick Start (Clone, Build & Run)

### 1. Clone the repository

```powershell
git clone https://github.com/Tryanks/Kitchen-UI.git
cd Kitchen-UI
```

*(Update the clone URL if you forked the repository.)*

### 2. Run directly from source

```powershell
cd src/Kitchen
dotnet run --project Kitchen/Kitchen.csproj
```

If `.NET 11` is installed in a user-local directory such as `%USERPROFILE%\.dotnet`, run with that `dotnet.exe` (or prepend it to `PATH`):

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project src/Kitchen/Kitchen/Kitchen.csproj
```

### 3. Run the test suite

This project uses `Microsoft.Testing.Platform` (configured in `src/Kitchen/global.json`):

```powershell
dotnet run --project src/Kitchen/Kitchen.Tests/Kitchen.Tests.csproj
```

### 4. Publish a standalone Native AOT executable

```powershell
dotnet publish src/Kitchen/Kitchen/Kitchen.csproj -c Release
```

Output executable:

```text
src/Kitchen/Kitchen/bin/Release/net11.0/win-x64/publish/Kitchen.exe
```

---

## How to Use

1. **Launch Kitchen-UI**: The pixel-art desktop pet appears near the bottom-right corner of your work area (with a system tray icon).
2. **Open the Kitchen Curtain**: Click the pet, click the tray icon, or press `Ctrl+Shift+K`.
3. **Stage Context**:
   - Drag open desktop windows from the **top strip**, snapshots/clipboard items from the **bottom tray**, or workspace files/folders/git commits/code snippets/browser tabs from the **right drawer** onto the countertop.
   - Add optional short notes beneath any card.
4. **Wire Permissions & Intent**:
   - Drag from the blue port on a card's right edge to another card (or pick a verb on the left rail) to set `Read / Reference / Write / Edit / Delete / Fork / -> / Custom`.
   - Enter an optional short intent in the bottom bar.
5. **Choose Backend, Mode & Model**:
   - Click the top-right **Agent pill** (`Codex / OpenCode / tcode / Mock`) to pick the execution mode (**Ask Approval / Auto Review / Full Access**), model, reasoning effort, project folder, and session (New / Attach / Fork).
6. **Fire & Monitor**:
   - Press `Ctrl + Enter` or click **Fire** — cards spring toward the pet, the curtain lifts, and the pet tracks live progress.
   - Switch between **Prep** (`Ctrl+1`) and **Flow** (`Ctrl+2` / `Ctrl+Wheel`) anytime to inspect live steps, expand/collapse historical rounds, send a step back to Prep, or fork from any step.

### Shortcuts & Environment Variables

| Shortcut / Env Var | Description |
| --- | --- |
| `Ctrl + Shift + K` | Global hotkey to toggle Kitchen curtain |
| `Ctrl + 1` / `Ctrl + 2` / `Ctrl + Wheel` | Switch between Prep Countertop and Execution Flow |
| `Alt + Wheel` | Zoom countertop canvas (`0.35x`–`2.4x`) |
| `Space + Drag` / `Middle Drag` | Pan countertop canvas |
| `Ctrl + V` | Capture clipboard image/files/URL/text as snapshot |
| `Ctrl + P` / `Ctrl + G` / `Ctrl + T` / `` Ctrl + ` `` | Open Files / Git / Browser / Terminal |
| `Esc` | Dismiss active popover, panel, Spotlight, or close Kitchen |
| `KITCHEN_UI_DEMO=1\|2\|3` | Launch pre-seeded demo states (Prep / Flow / Live Pet) |
| `KITCHEN_ENGINE=mock\|codex\|opencode\|tcode` | Select initial execution backend |
| `KITCHEN_UI_THEME=win11-light\|win11-dark\|liquid-glass` | Select initial theme |
| `KITCHEN_UI_LANG=en\|zh-Hans` | Select initial language |
| `KITCHEN_UI_PET_IMAGE=<path>` | Custom transparent PNG sprite for the desktop pet |

---

## Repository Structure

```text
src/Kitchen/
  global.json                  .NET 11.0.100 & Fuju.Sdk 0.1.0-preview.11 pin
  Kitchen.slnx                 Solution file
  Kitchen/
    MainApp.cs                 Entry point, tray icon, global hotkey & crash log hooks
    Core/
      Domain.cs                SnapshotItem, WindowItem, CountertopCard, VerbEdge, StepNode, RoundInfo
      AppState*.cs             Reactive shared state (engines, workspace, proximity, spotlight)
      CodexAppServerEngine.cs  Codex app-server --stdio adapter & turn history hydration
      CodexProtocol.cs         AOT-safe JSON-RPC builders, policies, model list & sensitivity classifier
      AcpAgentEngine.cs        OpenCode ACP JSON-RPC adapter
      TcodeHeadlessEngine.cs   tcode-headless HTTP controller adapter
      MockEngine.cs            Offline scripted runner for zero-cost UI testing
      KitchenMcpServer.cs      Embedded Streamable HTTP MCP server (UIA + Spotlight tools)
      KitchenLog.cs            Rolling diagnostic & unhandled-exception file logger
      MotionKit.cs / Theme.cs / Tokens.cs / I18n.cs
    Platform/
      IDesktopAdapter.cs       Cross-platform OS boundary
      WindowsDesktop.cs        Win32 frameless overlay, acrylic blur, PrintWindow, hotkeys
      WindowsCapture.cs        DWM compositor thumbnails & IShellItemImageFactory
      WindowsUiaInspector.cs   Bounded Windows UIA element & live browser TabItem enumeration
      WindowsClipboard.cs      Multi-format clipboard capture
      ChromiumSessionReader.cs Read-only SNSS fallback parser
      WebView2Host.cs          Zero-NuGet COM host for Edge WebView2 Runtime
    Views/
      PetView.cs / KitchenView*.cs / PrepScreen.cs / CardView.cs
      FlowScreen.cs / AgentPanel.cs / WorkspacePanel.cs / SpotlightView.cs
      Thumbnails.cs / Widgets.cs
    I18n/                      Embedded zh-Hans.json & en.json resources
  Kitchen.Tests/               72 automated headless UI & protocol tests (Fuju.Testing)
```

---

## License

MIT. See [LICENSE](LICENSE).

---

If you like this approach to desktop AI interaction, please drop a ⭐ **Star** on the repo!
