<p align="center">
  <img src="docs/images/dag-github-icon.png" alt="Dag Logo" width="128">
</p>

<h1 align="center">Dag v0.6</h1>

<p align="center">
  <strong>Open-source autonomous Windows AI screen co-pilot in a single zero-install <code>.exe</code></strong>
</p>

<p align="center">
  <a href="#roadmap--early-alpha-status"><img src="https://img.shields.io/badge/Status-Early%20Alpha%20v0.6-orange.svg" alt="Early Alpha v0.6"></a>
  <a href="https://github.com/Winston3207/Dag/actions/workflows/build.yml"><img src="https://github.com/Winston3207/Dag/actions/workflows/build.yml/badge.svg" alt="Build and Test"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="License: MIT"></a>
  <a href="#quick-start"><img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4.svg" alt="Platform: Windows"></a>
</p>

<p align="center">
  <a href="https://github.com/Winston3207/Dag/releases/latest"><img src="https://img.shields.io/badge/⬇_Download_Dag_v0.6_(.exe)-10B981?style=for-the-badge" alt="Download Dag v0.6"></a>
  <a href="https://github.com/Winston3207/Dag/issues/new?template=feature_request.yml"><img src="https://img.shields.io/badge/💡_Suggest_a_Feature-7C3AED?style=for-the-badge" alt="Suggest a Feature"></a>
  <a href="https://github.com/Winston3207/Dag/issues/new?template=bug_report.yml"><img src="https://img.shields.io/badge/🐛_Report_a_Bug-DC2626?style=for-the-badge" alt="Report a Bug"></a>
</p>

<p align="center">
  <strong>English</strong> | <a href="README.ru.md">Русский</a>
</p>

> [!WARNING]
> **Early Alpha / Raw Software (`v0.6`):** Dag is currently a **very early, experimental prototype** in active development. Some workflows, game controls, or UI interactions may be rough or break on certain setups. Every release brings major upgrades — if you hit a bug or have an idea for what Dag should learn next, please open an [Issue](https://github.com/Winston3207/Dag/issues/new/choose)!

A fast, lightweight, open-source Windows AI screen co-pilot built as a single zero-install `.NET Framework 4.8` executable (`Dag.exe`). Dag watches your screen on demand, listens locally via Whisper (Vulkan GPU or CPU) or cloud STT, annotates your desktop with a click-through HUD, and autonomously controls Windows apps, games, and files with any OpenAI-compatible vision model.

<p align="center">
  <img src="docs/images/dag-settings-glass.png" alt="Dag v0.6 Liquid Glass Settings" width="540">
</p>
<p align="center">
  <img src="docs/images/dag-pill-work.png" alt="Dag v0.6 Floating Pill in Work Mode" width="540">
</p>

## Key Features

- **Liquid Glass Floating Pill & Settings (`BottomBarWindow.cs`):** Live frosted-glass translucent bottom bar excluded from screen capture (`WDA_EXCLUDEFROMCAPTURE`), 3-tab glass settings drawer (`API & Models`, `Voice & STT`, `Control`), bilingual **EN + RU** UI, and a spring-animated concentric `Flash | Work` switcher.
- **Dual Mode — `Flash` vs `Work`:**
  - `Flash`: instant local reflexes (`0 ms` API cost for launching apps, timers, undo, scroll, web redirects) and fast single-turn answers.
  - `Work`: autonomous multi-step craft mode (up to 48 steps) with `<plan>` checklists, `wait_for_screen` settle/change barriers, high-res 1:1 `zoom_region` loupe, and Goal-Verify checks.
- **Desktop, Game & Pro-App Automation (`DesktopExecutor.cs`, `UiTreeInspector.cs`):**
  - Hardware scan-code keyboard holds (`key_hold`, e.g. `W+SHIFT`, `SPACE`) and smooth relative camera turns (`mouse_move_rel`) for DirectX/3D games and creative editors.
  - Universal Start Menu app launching (`launch_app` safely resolves installed apps like Blender, OBS, CapCut, Premiere, Steam, Minecraft) plus single-instance `focus_window`.
  - Instant `0 ms` local timers & reminders (`set_timer`, e.g. *"set a timer for 5 minutes"*) with HUD alert and system chime.
  - Windows UI Automation tree inspection (`ui_invoke`, `ui_set_value`), `[TEXT_READY]` focus detection, Smart Clipboard Paste (up to 8,000 chars), and Zero-Steal Ghost Cursor.
- **Built-in Safe Creator & Local Tools (`LocalTools.cs`):**
  - Sandboxed to `Desktop`, `Documents`, `Downloads`, and `Temp` (blocks path traversal, sensitive filenames like `.env`/`config.json`, and executable droppers like `.exe`/`.bat`/`.ps1`/`.lnk`).
  - `file_read`, `file_write` (supports `.html/.css/.js/.ts/.py/.svg/.md/.json/.txt`), `list_dir`, `mkdir`, `file_move`, `clipboard_read/write`, and allowlisted `open_path`.
  - Built-in web search and page fetch (`WebResearchTool.cs`) plus 3-tier GZip episodic memory (`MemoryStore.cs`) and local skill learning (`SkillLearner.cs`).
- **Voice Without TTS (`VoiceEngine.cs`):** Visual-only feedback (no audio output). Supports local `whisper.cpp` server (Vulkan GPU / CPU fallback), optional cloud transcription (`gpt-4o-transcribe`), Free Live mode, Wake Word (`"Dag"`), and Push-to-Talk (`Right Alt`).
- **Standard OpenAI-Compatible Presets:** One-click setup for **OpenAI**, **OpenRouter**, **Google Gemini**, **Groq**, and **Local (Ollama / LM Studio)** — or any custom HTTPS OpenAI-compatible vision endpoint.

## Quick Start

### Option 1: Download Ready-to-Run `Dag.exe` (Recommended — No Coding Required)
1. Go to [**Releases → Latest**](https://github.com/Winston3207/Dag/releases/latest) and download **`Dag-v0.6-win-x64.zip`**.
2. Extract the ZIP archive into any folder (keep `Dag.exe` and the `ui_assets` folder together).
3. Double-click **`Dag.exe`** *(if Windows SmartScreen shows a warning because the `.exe` is unsigned, click **More info → Run anyway** — or build it yourself from source below)*.
4. Click the gear icon (`⚙`) on the floating pill, choose a preset (`OpenAI`, `OpenRouter`, `Gemini`, `Groq`, or `Local`), paste your API key, click **Fetch** to pick a vision model, and click **Save**.

### Option 2: Build from Source
- Windows 10 / 11 (x64)
- Built-in .NET Framework 4.8 C# compiler (`csc.exe`, pre-installed on Windows — no Visual Studio or NuGet required)

```powershell
git clone https://github.com/Winston3207/Dag.git
cd Dag
.\Build.cmd
.\Dag.exe --test
.\Dag.exe
```

### Optional: Local Whisper STT
Text input and cloud STT work out of the box. For fast offline speech recognition on your own hardware:

```powershell
# Downloads whisper.cpp Windows x64 binary + quantized 'small' model (~190 MB)
.\scripts\download-whisper.ps1 -Model small

# Or higher-accuracy 'large-v3-turbo' (~574 MB)
.\scripts\download-whisper.ps1 -Model turbo
```

For AMD/NVIDIA/Intel GPU acceleration, drop a `whisper.cpp` Vulkan release into `whisper-vulkan\` next to `Dag.exe`.

## Roadmap & Early Alpha Status

Dag is actively developed in public. Here is where we are heading:

- **v0.6 (Current — Early Alpha):** Liquid Glass HUD, `Flash | Work` dual mode, sandboxed creator tools, hardware scan-code keyboard/game controls, 0 ms local timers, Start Menu app resolver.
- **v0.7 (Next):** Smarter multi-step self-correction, tighter real-time screen awareness in games and pro apps, community-requested local reflexes & integrations.
- **v1.0 (Goal):** Rock-solid autonomous Windows co-pilot ready for daily workflows.

## Feedback, Ideas & Bug Reports

Because Dag is an early-stage project, **your feedback directly decides what gets built next** (English and Russian are both welcome!):

- 💡 **Have an idea for what to add next?** → [Open a Feature Idea](https://github.com/Winston3207/Dag/issues/new?template=feature_request.yml) (or add 👍 to existing ideas)
- 🐛 **Found a bug, wrong click, or crash?** → [Open a Bug Report](https://github.com/Winston3207/Dag/issues/new?template=bug_report.yml)
- 🛠️ **Want to contribute code?** → Read [CONTRIBUTING.md](CONTRIBUTING.md)

## Safety & Privacy

- **Encrypted API Keys:** Keys are encrypted locally using Windows **DPAPI** (`CurrentUser` scope) in `%LocalAppData%\ScreenAssistant\config.json` and are never stored in plaintext or logged.
- **3 Safety Levels:**
  - `Request Review`: asks confirmation before every mouse/keyboard action.
  - `Auto` *(default)*: runs normal actions smoothly; prompts before sensitive windows/hotkeys (e.g., `Alt+F4`).
  - `Turbo`: full autopilot with instant abort (`Mic Off`, moving the mouse, saying `"stop"`, or double `Esc`).
- **Self-Capture Exclusion:** The pill and settings drawer set `WDA_EXCLUDEFROMCAPTURE` so Dag does not screenshot its own UI.
- **No Telemetry:** Nothing is sent anywhere except the API endpoint you configure and web searches you trigger.

## Project Structure

| File (`src/`) | Purpose |
|---|---|
| `Program.cs` | Entry point, Per-Monitor DPI, `--test` & `--gui-test` runners |
| `Config.cs` | DPAPI config encryption, migrations, provider-neutral defaults |
| `Localization.cs` | Full bilingual `EN + RU` string catalog |
| `BottomBarWindow.cs` | Frosted Liquid Glass floating pill & 3-tab settings drawer |
| `OverlayWindow.cs` | Click-through HUD annotations & Ghost Cursor |
| `AgentOrchestrator.cs` | Core autonomous loop, `<plan>`, `wait_for_screen`, tool history & loop guard |
| `ApiClient.cs` | OpenAI-compatible SSE streaming client & tag/JSON parser |
| `DesktopExecutor.cs` | Win32 `SendInput`, hardware scan codes, `key_hold`, `mouse_move_rel`, Start Menu launcher |
| `UiTreeInspector.cs` | Windows UI Automation inspection & `[TEXT_READY]` focus check |
| `LocalTools.cs` | Sandboxed creator tools (`mkdir`, `file_write`, `file_move`, `open_path`) |
| `ScreenCapture.cs` | Normalized `0..1000` capture, coordinate ruler, zoom crops, settle watcher |
| `VoiceEngine.cs` | Continuous VAD, RMS-AGC WAV encoder, local Whisper host, cloud STT |
| `FastReflexRouter.cs` | 0 ms local reflexes, natural-speech timers & speculative pre-launch |
| `MemoryStore.cs` | 3-tier GZip episodic memory (RAM default or 24h Disk) |
| `SkillLearner.cs` | Local phonetic repair & verified UI shortcut memory |
| `WebResearchTool.cs` | Lightweight on-demand web search & page reader |
| `Tests.cs` | Offline automated test suite (`812` checks via `Dag.exe --test`) |

## License

Released under the [MIT License](LICENSE).
