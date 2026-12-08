# Kitchen-UI

[English](README.md) | [简体中文](README.zh-CN.md)

A desktop agent workbench built as a **visual spatial interaction language**, not another chat box.



Instead of forcing you to describe open windows, directories, browser tabs, and code snippets in linear Markdown prompts, Kitchen-UI pairs an ambient **desktop pet** with a **full-screen frosted acrylic Kitchen curtain** where context nodes are staged, wired with explicit verb semantics, and dispatched to modular coding agents.

> ⭐ If you find Kitchen-UI interesting or helpful, please consider giving the repository a **Star** — it really helps!

---

![Kitchen-UI — cards, verb wires, snapshot tray, workspace drawer and agent pill](assets/promo/poster-en.png)

---

## Highlights

- **Desktop Pet & Global Hotkey (`Ctrl+Shift+K`)**: Transparent mascot (`Assets/pet.png`, replaceable via `KITCHEN_UI_PET_IMAGE`); drag to reposition, drop files/links/text or press `Ctrl+V` to capture snapshots, and control running tasks inline via **Stop / Steer / Allow** and an **alert buffer**. Keeps running in the system tray when closed.
- **Prep Countertop**:
  - Top strip capturing live desktop windows.
  - Bottom snapshot tray with 5 filters (`All / Time / Round / Kind / Near`).
  - Left verb rail (`Do / Write / Read / Edit / Delete / Reference / Fork / -> / Custom`) for semantic links; supports direct port wiring, bidirectional loopback curves, and double-click verb editing.
  - Zoomable (`Alt + Wheel`) & pannable (`Space + Drag` / Middle-drag) canvas, with optional notes beneath cards.
- **Collapsible & Resizable Right Workspace Drawer**:
  - **Files & Code Viewer**: Browse workspace directories and drag folders, files, or **selected code snippets** straight onto the countertop.
  - **Git**: Inspect branch status, uncommitted changes, and recent commit history.
  - **Browser**: Built-in multi-tab WebView2 + live external browser tab capture (Vivaldi, Edge, Chrome, Brave, Opera, etc.).
  - **Tools Hub**: Launch a terminal, refresh desktop state, preview Spotlight guides, and open diagnostic logs (`%LOCALAPPDATA%\Kitchen\logs\kitchen.log`).
- **Modular Execution Backends, Safety Modes, Models & Reasoning Effort**:
  - Switch between **Codex** (`codex app-server --stdio`), **OpenCode** (`opencode acp`), **tcode** (`tcode-headless`), and offline **Mock** (zero API spend for UI testing).
  - **3 Execution Modes**: **Ask Approval** (`on-request` + `workspace-write`), **Auto Review** (`auto_review` subagent), and **Full Access** (`never` + `danger-full-access`).
  - Dynamic **per-backend model list** and **per-model reasoning effort tiers** (`minimal / low / medium / high / xhigh`).
  - Create new sessions, attach existing sessions, or **fork** locked/busy sessions.
- **Execution Flow & Embedded Desktop MCP + Spotlight**:
  - Smart auto-following timeline, visual step weights, auto-collapsed prior rounds with manual toggle, and lazy step loading.
  - Embedded Streamable HTTP MCP server exposing bounded Windows UIA desktop inspection and click-through **Spotlight** overlays.

---

## Requirements

- **Windows 11** (x64, AVX2).
- **.NET SDK 11.0.100** (pinned in `src/Kitchen/global.json`). Install via `winget install Microsoft.DotNet.SDK.11` or <https://dot.net>.
- **Optional (for live agent backends)**: `codex` (`@openai/codex`), `opencode`, or `tcode-headless`; **Mock** mode works completely offline with zero external dependencies.
- **No Rust or C++ compiler required to run or test**: Fuju's native runtime ships prebuilt inside its NuGet package (`Fuju.Native.win-x64`). Native AOT publish requires the standard Windows C++ desktop build tools (MSVC linker).

---

## Quick Start (Clone, Build & Run)

### 1. Clone the repository

```powershell
git clone https://github.com/Tryanks/Kitchen-UI.git
cd Kitchen-UI
```

### 2. Run directly from source

```powershell
cd src/Kitchen
dotnet run --project Kitchen/Kitchen.csproj
```

If `.NET 11` is installed in a user-local directory such as `%USERPROFILE%\.dotnet`, run with that `dotnet.exe`:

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

1. **Launch Kitchen-UI**: The pixel-art desktop pet appears near the bottom-right corner with a system tray icon.
2. **Open the Kitchen Curtain**: Click the pet, click the tray icon, or press `Ctrl+Shift+K`.
3. **Stage Context**: Drag open desktop windows from the top strip, snapshots from the bottom tray, or workspace folders/files/code snippets/Git items/browser tabs from the right drawer onto the countertop, and add optional notes beneath cards.
4. **Wire Relationships & Intent**: Drag from a card's right-edge port to another card (or pick a verb on the left rail), then enter an optional short intent in the bottom bar.
5. **Choose Backend, Mode & Model**: Click the top-right **Agent pill** (`Codex / OpenCode / tcode / Mock`) to pick the execution mode (**Ask Approval / Auto Review / Full Access**), model, reasoning effort, project folder, and session.
6. **Fire & Review**: Press `Ctrl + Enter` or click **Fire**; switch between **Prep** (`Ctrl+1`) and **Flow** (`Ctrl+2` / `Ctrl+Wheel`) anytime to inspect live steps, expand historical rounds, send steps back to Prep, or fork from any step.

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

## Acknowledgments

Built with **[Fuju](https://github.com/eimsound/Fuju)** — a GPU-rendered, Native AOT-ready UI framework for C# with Fluent Design 2 styling.

- Fuju packages (`Fuju`, `Fuju.Sdk`, `Fuju.Windows`, `Fuju.Native.*`, `Fuju.Icons.Fluent`) are licensed under the **Apache License 2.0** and can be freely redistributed with compiled binaries.
- When distributing packaged release binaries (such as `Kitchen.exe` archives), include Fuju's `LICENSE`, `NOTICE`, and `THIRD-PARTY-NOTICES` alongside the release package to comply with Apache-2.0 Section 4.

## License

MIT. See [LICENSE](LICENSE).

---

If you like this approach to desktop AI interaction, please drop a ⭐ **Star** on the repo!
