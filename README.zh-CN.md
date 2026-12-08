# Kitchen-UI

[English](README.md) | [简体中文](README.zh-CN.md)

一个以**空间交互语言**为核心的桌面 Agent 工作台，而不是又一个传统聊天窗口。

Kitchen-UI 将悬浮**桌面宠物**与全屏**亚克力毛玻璃厨房幕布**结合起来：你可以把正在打开的桌面窗口、目录与文件、代码片段、Git 记录、浏览器标签页直接拖上工作台，用带**读写权限语义的动词连线**组织上下文与执行意图，再交由模块化 Agent 后端执行。

> ⭐ 如果这个项目对你有启发或帮助，欢迎点一个 **Star** 支持一下！

---

![Kitchen-UI — 节点卡片、动词连线、快照托盘、工作区抽屉与 Agent 胶囊](assets/promo/poster-zh.png)

---

## 核心特性

- **桌宠与全局热键（`Ctrl+Shift+K`）**：透明形象（支持 `KITCHEN_UI_PET_IMAGE` 自定义贴图）；拖拽移动、拖入文件/链接/文本或 `Ctrl+V` 收集快照，执行时展示实时状态气泡、**停 / 插一句 / 放行**以及 **预警缓冲**，收起幕布后常驻系统托盘。
- **备菜台**：
  - 顶部窗口条实时抓取桌面窗口。
  - 底部快照托盘支持 5 种过滤（`全部 / 时间 / 轮次 / 类型 / 邻近`）。
  - 左侧动词栏（`做 / 写 / 查 / 改 / 删 / 参考 / 分叉 / -> / 自定义`）同时定义语义关联；支持直接拖拽端口连线、双向回环曲线、双击修改连线动词。
  - 支持 `Alt + 滚轮` 缩放画布、`空格 + 拖拽` / 中键平移视图、卡片下方可选备注输入。
- **可折叠、可动态调宽的右侧工作区抽屉**：
  - **文件与代码阅读器**：浏览工作区目录，支持把目录、文件或**选中的代码片段**直接拖上工作台。
  - **Git 历史**：查看当前分支、未提交变更与近期提交并直接拖拽引用。
  - **浏览器**：内置多标签 WebView2 + 实时采集外部浏览器标签页（兼容 Vivaldi / Edge / Chrome / Brave / Opera 等）。
  - **工具中心**：打开终端、刷新桌面、触发屏幕空间标注预览及打开诊断日志目录（`%LOCALAPPDATA%\Kitchen\logs\kitchen.log`）。
- **模块化执行后端、权限模式、模型与思考强度**：
  - 悬浮控制面板可切换 **Codex**（`codex app-server --stdio`）、**OpenCode**（`opencode acp`）、**tcode**（`tcode-headless`）或离线 **Mock** 模拟引擎。
  - 支持 **请求批准**（`on-request` + `workspace-write`）、**Auto Review**（`auto_review` 风控子代理自动审查）与 **完全访问**（`never` + `danger-full-access`）三种模式。
  - 动态拉取各 Agent 支持的**模型列表**与逐模型**思考强度**（如 `minimal / low / medium / high / xhigh`）。
  - 支持新建会话、接入历史会话以及对桌面占用/有写锁的会话一键**分叉**。
- **执行过程流程图 & 内置桌面 MCP 屏幕标注**：
  - 智能自动黏底、卡片权重、多轮自动折叠与按需展开、轮内步骤懒加载。
  - 内置 Streamable HTTP MCP 服务，向 Agent 暴露受限分页的 Windows UIA 桌面探索工具与透明穿透的 **Spotlight 屏幕空间标注**。

---

## 环境要求

- **Windows 11**（x64，支持 AVX2）。
- **.NET SDK 11.0.100**（由 `src/Kitchen/global.json` 固定）。可通过 `winget install Microsoft.DotNet.SDK.11` 或 <https://dot.net> 安装。
- **可选（使用真实 Agent 时）**：安装 `codex`（`@openai/codex`）、`opencode` 或 `tcode-headless`；仅使用 **Mock** 模式或开发调试 UI 时无需任何外部模型或 API 费用。
- **无需安装 Rust 或 C++ 编译器即可运行/测试**：Fuju 原生运行库已随 NuGet 包（`Fuju.Native.win-x64`）预置；若需发布 Native AOT 单文件可执行程序，需具备 Windows C++ 桌面开发链接器（MSVC）。

---

## 快速开始（Clone、构建与运行）

### 1. 克隆仓库

```powershell
git clone https://github.com/Tryanks/Kitchen-UI.git
cd Kitchen-UI
```

### 2. 直接从源码运行

```powershell
cd src/Kitchen
dotnet run --project Kitchen/Kitchen.csproj
```

如果你的 `.NET 11` 安装在用户目录（例如 `%USERPROFILE%\.dotnet`），可使用该路径的 `dotnet.exe` 运行：

```powershell
& "$env:USERPROFILE\.dotnet\dotnet.exe" run --project src/Kitchen/Kitchen/Kitchen.csproj
```

### 3. 运行自动化测试

本项目使用 `Microsoft.Testing.Platform`（已在 `src/Kitchen/global.json` 配置）：

```powershell
dotnet run --project src/Kitchen/Kitchen.Tests/Kitchen.Tests.csproj
```

### 4. 发布 Native AOT 独立可执行文件

```powershell
dotnet publish src/Kitchen/Kitchen/Kitchen.csproj -c Release
```

产物路径：

```text
src/Kitchen/Kitchen/bin/Release/net11.0/win-x64/publish/Kitchen.exe
```

---

## 使用说明

1. **启动程序**：右下角会出现桌面宠物与系统托盘图标。
2. **呼出厨房界面**：单击桌面宠物、点击托盘图标或按全局热键 `Ctrl+Shift+K`。
3. **摆放上下文卡片**：从顶部窗口栏、底部快照托盘或右侧抽屉（目录、文件、代码片段、Git 记录、网页标签）拖入工作台，可在卡片下方补充简短备注。
4. **连线表达关系与权限**：从卡片右侧圆点拖出连线到目标卡片（或先选左侧动词再依次点选两张卡片），设置只读参考、读写修改或自定义关系。
5. **配置执行引擎**：点击右上角 **Agent 状态胶囊**，选择后端（`Codex / OpenCode / tcode / Mock`）、权限模式（`请求批准 / Auto Review / 完全访问`）、模型与思考强度、工作项目目录及会话。
6. **开火执行与复盘**：按 `Ctrl + Enter` 或点击 **开火**；随时通过 `Ctrl+1` / `Ctrl+2` 或右上角切换 **备菜台 ↔ 流程图**，查看实时步骤、展开历史轮次、将某一步送回备菜台或分叉重试。

### 常用快捷键与环境变量

| 快捷键 / 环境变量 | 说明 |
| --- | --- |
| `Ctrl + Shift + K` | 全局呼出 / 收起厨房幕布 |
| `Ctrl + 1` / `Ctrl + 2` / `Ctrl + 滚轮` | 切换「备菜台」与「流程图」 |
| `Alt + 滚轮` | 缩放工作台画布（`0.35x`–`2.4x`） |
| `空格 + 拖拽` / `中键拖拽` | 平移工作台画布 |
| `Ctrl + V` | 将剪贴板图片/文件/网址/文本收进快照 |
| `Ctrl + P` / `Ctrl + G` / `Ctrl + T` / `` Ctrl + ` `` | 打开右侧 文件 / Git / 网页 / 新建终端 |
| `Esc` | 取消连线/弹窗，或收起厨房幕布 |
| `KITCHEN_UI_DEMO=1\|2\|3` | 演示模式启动（备菜台 / 流程图 / 实时桌宠状态） |
| `KITCHEN_ENGINE=mock\|codex\|opencode\|tcode` | 指定启动时的默认执行后端 |
| `KITCHEN_UI_THEME=win11-light\|win11-dark\|liquid-glass` | 指定启动主题 |
| `KITCHEN_UI_LANG=en\|zh-Hans` | 指定启动语言 |
| `KITCHEN_UI_PET_IMAGE=<路径>` | 自定义桌面宠物的透明 PNG 图片 |

---

## 致谢

本项目 UI 基于 **[Fuju](https://github.com/eimsound/Fuju)**（面向 C# 的 GPU 自绘 Fluent Design 2 / Native AOT 桌面 UI 框架）构建。

- `Fuju` 相关包（`Fuju`、`Fuju.Sdk`、`Fuju.Windows`、`Fuju.Native.*`、`Fuju.Icons.Fluent`）采用 **Apache License 2.0** 协议，允许随打包后的可执行程序一并分发（Native AOT 编译后会直接静态链接进 `Kitchen.exe`）。
- 在对外分发 Release 二进制压缩包时，请一并附带 Fuju NuGet 包中的 `LICENSE`、`NOTICE` 与 `THIRD-PARTY-NOTICES` 文件以满足 Apache-2.0 协议第 4 条署名要求。

## 开源协议

MIT，详见 [LICENSE](LICENSE)。

---

如果觉得这个方向有意思，欢迎点一个 ⭐ **Star**！
