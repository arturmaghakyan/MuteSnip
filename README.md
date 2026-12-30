<p align="center">
  <img src="docs/assets/mutesnip-icon.png" alt="MuteSnip icon" width="96" height="96" />
</p>

<h1 align="center">MuteSnip</h1>

<p align="center">
  Lightweight, <strong>local-first</strong> screenshot, annotation, and automatic PII redaction tool for Windows 10/11.
</p>

<p align="center">
  <a href="https://github.com/arturmaghakyan/MuteSnip/releases/latest">
    <img src="https://img.shields.io/badge/Download-MuteSnip.exe-0284c7?style=for-the-badge&logo=windows&logoColor=white" alt="Download MuteSnip.exe" />
  </a>
  <a href="https://github.com/arturmaghakyan/MuteSnip/releases/latest">
    <img src="https://img.shields.io/github/v/release/arturmaghakyan/MuteSnip?style=for-the-badge&color=0f172a" alt="Latest Release" />
  </a>
</p>

Built for QA engineers, developers, and product teams who need fast annotated screenshots with environment context and one-click sensitive-data redaction — keeping your data **offline by default**.

## Download

1. Open the [**Latest Release**](https://github.com/arturmaghakyan/MuteSnip/releases/latest) page and scroll to **Assets**.
2. Download **`MuteSnip.exe`** (portable single-file executable, no installer required — optionally verify against `SHA256SUMS.txt`).
3. Run `MuteSnip.exe` (requires [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)) and press **`PrintScreen`** or **`Ctrl+Shift+S`** to capture.

## In Action

**One-click Auto-Blur (`P`), inline annotations, and QA environment footer (`F`) with URL secret sanitization:**

![MuteSnip Auto-Blur mosaic, inline annotations, and QA environment footer](docs/assets/demo-autoblur-annotations.png)

**Dark-theme DevTools & config secrets Auto-Blur (contrast-inverted OCR pass, preserving non-PII versions like `Chrome 131.0.6778.86`; press `X` to switch Mosaic ↔ Solid):**

![MuteSnip Auto-Blur on dark DevTools secrets](docs/assets/demo-devtools-autoblur.png)

## Features

- **Multi-monitor & Per-Monitor DPI capture** — captures selected regions, the full screen, or delayed captures (`3s / 5s` for menus & tooltips) including the mouse cursor accurately across mixed-DPI displays.
- **Fast inline annotations & live resize** — rectangles, ellipses, straight lines, arrows, numbered step badges (`1-2-3`), manual blur/redaction regions, translucent highlighter, multiline text labels, smooth `50%–200%` size slider, 8-color palette, 8-point selection resize handles (preserving annotation positions), hover-to-move, hover + `Delete`/`Backspace` removal, undo (`Ctrl+Z`), and a compact draggable Snipping Tool-style floating toolbar.
- **On-device PII & secret Auto-Blur** — uses local `Windows.Media.Ocr` (multi-language, with upscaling and contrast inversion for dark DevTools/terminal blocks) plus deterministic pattern and 2D form/table detection to redact sensitive data in one click:
  - **Personal & financial data:** emails, phone numbers (E.164 & local), Luhn-validated payment cards, EU/CIS IBANs (Mod-97), US SSN, UK NINO, Russian INN/SNILS/passport/bank accounts, cadastral numbers, VINs, IPv4/MAC addresses, and labeled form fields / card tables (`Expire Date`, `CVV/CSC2`, `First/Last Name`, `DOB`, etc.).
  - **Developer secrets:** JWTs, `Bearer`/`Basic` auth headers, prefixed API keys (`sk-`, `ghp_`, `AKIA`, `AIza`, `glpat-`, `npm_`, `pypi-`, `hf_`, `SG.`, etc.), Telegram bot tokens, database connection strings with credentials, and `key=value` / env-var secrets.
  - **Mosaic & irreversible Solid Redaction (`X`)** — switch between pixelated mosaic and opaque solid fill; all redaction layers remain non-destructive until export and can be toggled globally or per region.
- **QA environment context** — automatically reads OS version/build, active app name & version, window title, screen resolution/DPI, and active browser URL (via Windows UI Automation), with automatic redaction of sensitive URL query parameters, OAuth fragments, JWTs, and credentials:
  - **Live footer bar (`F`)** appended cleanly below the screenshot.
  - **Markdown snippet (`M`)** copied straight to the clipboard for Jira, GitHub, Linear, or TestRail.
- **Evidence / Story Mode & multi-file image queue** — capture multi-step bug-report series (up to 20 steps with captions via `Save ▾` / `Ctrl+Enter` / `Ctrl+Shift+Enter`) exporting a timestamped folder with `step-XX.png` images + `EVIDENCE.md`, or select multiple existing images via tray `Open image…` to redact/annotate them sequentially with an `N/M` queue badge.
- **Configurable local workflow** — copy to clipboard (`Ctrl+C` / `Enter`), copy recognized OCR text (`E` / `Ctrl+Shift+C`, automatically masking active blur boxes as `[REDACTED]`), save to PNG or JPEG (`Ctrl+S`) with optional **2× upscale on export** for sharper small UI text, toggle **Include mouse cursor**, configure save folder, filename mask, hotkeys, MCP policy, and Custom PII rules in the native Windows 11 Dark **Settings** window (`Cancel` / `Apply` / `OK`) accessible from the dark tray menu, and toggle **Start with Windows** directly from Settings or tray.
- **Custom company PII rules** — define your own `RegexPatterns` (with optional named capture groups, executed with ReDoS-safe `NonBacktracking` matching), `FieldLabels` (including table-column labels), and suppress false positives with `AllowlistPatterns` and `IgnoreLabels` in `settings.json`.
- **Headless CLI** — `MuteSnip.exe capture ...` and `MuteSnip.exe redact ...` run offline without launching the tray UI, bypassing the tray singleton mutex for scripts, CI, and automation.
- **Privacy-Safe MCP server** — `MuteSnip.exe mcp` exposes a local `stdio` MCP server (`capture_screen`, `redact_image`, `get_qa_context`, `list_monitors`) to AI coding agents with fail-closed PII redaction.
- **Offline by default & zero telemetry** — MuteSnip runs 100% locally with no accounts, no analytics, and no network code.

## Privacy & Roadmap

MuteSnip is designed to work safely in both strict corporate NDA environments and personal/indie workflows:

- **v1.3 (Current):** 100% offline, zero third-party NuGet dependencies, zero network calls. Adds **Evidence / Story Mode** (multi-step capture + `EVIDENCE.md`), multi-file **`Open image…` queue**, optional **2× export upscale**, **`Include mouse cursor`** GUI toggle, per-box `[REDACTED]` OCR placeholders, and mixed-DPI toolbar/popup scaling.
- **v1.2:** Toolbar split-buttons, **Copy Text (OCR)** with automatic blur masking, DBeaver column recall, and 2-step Vision-assisted MCP redaction (`inspect_ocr_boxes` + `redact_image` `extra_boxes` / `exclude_boxes`).
- **v1.1:** Custom company PII rules, Headless CLI (`MuteSnip.exe capture ...` / `redact ...`), local Privacy-Safe MCP server (`stdio`), compact toolbar, native dark Settings window, and `winget`/`scoop` manifests.
- **v1.0:** Initial offline release — multi-monitor capture, inline annotations, on-device PII Auto-Blur, and QA context footer/Markdown snippet.
- **v2.0 (Planned):** Cross-platform **macOS** support with native on-device OCR and distribution via Homebrew.

See the full [Roadmap](docs/ROADMAP.md) for upcoming features and ideas.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `PrintScreen` / `Ctrl+Shift+S` | Start region capture (customizable in `settings.json`) |
| `Enter` (before selection) | Select full screen |
| `Hover + Drag` | Move any existing annotation directly by its edge/body without switching tools (undoable with `Ctrl+Z`) |
| `Hover + Delete / Backspace` | Remove the annotation or blur region under the cursor (undoable with `Ctrl+Z`) |
| `1` / `R` | Rectangle tool |
| `7` / `O` | Oval / Ellipse tool (hold `Shift` for a circle) |
| `8` / `I` | Straight line tool without arrowhead (hold `Shift` to snap 45°) |
| `2` / `A` | Arrow tool (hold `Shift` to snap 45°) |
| `3` / `N` | Numbered step badge (`1-2-3`) |
| `4` / `B` | Manual blur/redaction region (click existing box to toggle) |
| `5` / `L` | Translucent highlighter |
| `6` / `T` | Inline multiline text (`Shift+Enter` new line, `Enter` to apply, `Esc` to cancel) |
| `Hold Ctrl` | Temporarily hide floating toolbar to inspect underneath |
| `S` | Cycle quick annotation size presets (`70% / 100% / 150%`) |
| `Mouse wheel` | Smoothly adjust annotation size (`50%–200%` in `10%` steps) |
| `P` | Run Auto-Blur / re-scan after resize / toggle detected PII layers |
| `X` | Switch redaction style (`Mosaic` / `Solid`) |
| `H` | Toggle all blur layers |
| `F` | Toggle QA environment footer bar |
| `M` | Copy Markdown environment snippet |
| `Ctrl+Z` | Undo last annotation |
| `Ctrl+C` / `Enter` | Copy screenshot to clipboard |
| `E` / `Ctrl+Shift+C` | Copy recognized OCR text (with `[REDACTED]` for active blur boxes) |
| `Ctrl+S` | Save screenshot to default folder |
| `Ctrl+Enter` | Add current capture as next Evidence / Story Mode step |
| `Ctrl+Shift+Enter` | Finish Evidence session, export folder + `EVIDENCE.md`, and copy Markdown |
| `Right-click` | Cancel active drawing/resize (or cancel capture before selection) |
| `Esc` | Cancel capture |

## Requirements

- Windows 10 (19041+) or Windows 11
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (or [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) for building from source)
- Windows OCR language packs installed for the languages you want Auto-Blur to recognize (e.g., English and/or Russian)

> [!NOTE]
> Pre-built release binaries are currently unsigned (no paid EV code-signing certificate), so Windows SmartScreen may show a warning on first launch. You can verify the binary against the published `SHA256SUMS.txt` or build directly from source below.

## Build, Test & Run

```powershell
dotnet build
dotnet test
dotnet run --project src/MuteSnip/MuteSnip.csproj
```

Publish a single-file Release executable:

```powershell
dotnet publish src/MuteSnip/MuteSnip.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/release
```

Create Desktop & Start Menu shortcuts for the Release binary:

```powershell
.\scripts\Create-Shortcut.ps1
```

## Configuration

Open `%AppData%\MuteSnip\settings.json` directly from the system tray (**Edit settings.json...**), save your edits, and click **Reload settings** in the tray menu:

```json
{
  "OutputDirectory": "C:\\Users\\<you>\\Pictures\\MuteSnip",
  "FileNameMask": "MuteSnip_{yyyy-MM-dd_HH-mm-ss}",
  "ExportFormat": "png",
  "JpegQuality": 90,
  "ExportUpscale2x": false,
  "AutoBlurOnSelect": false,
  "IncludeCursor": true,
  "IncludeContextFooter": false,
  "SanitizeContextUrl": true,
  "UseSolidRedaction": false,
  "AnnotationSize": "M",
  "EnablePrintScreen": true,
  "CaptureHotkey": "Ctrl+Shift+S",
  "CustomPiiRules": {
    "RegexPatterns": [
      { "Name": "Employee ID", "Pattern": "EMP-\\d{6}", "Category": "Custom PII", "IgnoreCase": true }
    ],
    "FieldLabels": [
      { "Label": "Employee ID", "Category": "Custom PII", "IsTableColumn": false }
    ],
    "AllowlistPatterns": ["EXAMPLE-\\d+"],
    "IgnoreLabels": ["Order Number"]
  },
  "Mcp": {
    "DefaultAutoBlur": true,
    "AllowUnredacted": false,
    "DefaultRedactionStyle": "solid"
  }
}
```

## Headless CLI

Run capture and redaction offline without the tray UI (useful for scripts, CI, and automation). The CLI bypasses the tray singleton mutex, so it can run alongside the tray app:

```powershell
# Capture the screen to a PNG with on-device PII Auto-Blur (solid) and JSON result
MuteSnip.exe capture --out C:\shots\bug.png --auto-blur --solid --json

# Redact PII in an existing image offline
MuteSnip.exe redact --in C:\shots\raw.png --out C:\shots\safe.png --solid --json

# Capture a specific background window without stealing focus (matched by title or process)
MuteSnip.exe capture --window-title "Sandbox" --out C:\shots\sandbox.png --auto-blur --json
MuteSnip.exe capture --window-process chrome --out C:\shots\chrome.png --auto-blur --json
```

Run `MuteSnip.exe --help` for the full list of capture/redact options (`--monitor`, `--window active`, `--window-title`, `--window-process`, `--region`, `--delay`, `--no-cursor`, `--footer`, `--mosaic`, etc.).

## Privacy-Safe MCP Server (`stdio`)

`MuteSnip.exe mcp` starts a local, privacy-safe [Model Context Protocol](https://modelcontextprotocol.io/) server over `stdio` so AI coding agents can capture already-redacted screenshots and QA context without leaking secrets:

```json
{
  "mcpServers": {
    "mutesnip": {
      "command": "C:\\path\\to\\MuteSnip.exe",
      "args": ["mcp"]
    }
  }
}
```

| Tool | Purpose |
|---|---|
| `capture_screen` | Capture a monitor / window / region as a PNG with on-device PII Auto-Blur. Set `target: "window"` with `window_title`, `window_process`, or `window_handle` (from `list_windows`) to capture a specific window in the background via `PrintWindow` without stealing focus. |
| `redact_image` | Redact PII in an existing image file offline. Supports 2-step Vision-assisted redaction via `extra_boxes` (additional rectangles to mask) and `exclude_boxes` (suppress false positives when `AllowUnredacted: true`). |
| `inspect_ocr_boxes` | Run on-device Windows OCR on a local image and return image dimensions, deduplicated word bounding boxes with `autoPiiCategory`, and reading-order text (fail-closed: PII words are masked as `[REDACTED]` unless `AllowUnredacted: true`). |
| `get_qa_context` | Return OS version, active app, DPI, and sanitized browser URL. |
| `list_monitors` | Enumerate connected monitors with dimensions and DPI. |
| `list_windows` | Enumerate visible top-level windows (handle, title, process name, bounds) for background capture via `capture_screen`, without bringing them to the foreground. |

Redaction policy is read from the `"Mcp"` section of `settings.json` and reloaded on every call without restarting the server:

- `DefaultAutoBlur: true` — Auto-Blur is on by default.
- `AllowUnredacted: false` (default **fail-closed**) — unredacted captures are refused unless explicitly opted in.
- `DefaultRedactionStyle: "solid"` — irreversible solid fill by default (override to `"mosaic"` if preferred).

## Project Structure

```text
├── MuteSnip.sln
├── docs/
│   ├── ARCHITECTURE.md         # Architecture overview: pipeline, modules, design principles
│   ├── ROADMAP.md              # Public roadmap: shipped, near-term, and planned features
│   ├── assets/                 # README icon & demo screenshots
│   └── pii-test-sandbox.html   # Local synthetic page for testing Auto-Blur across jurisdictions
├── scripts/
│   └── Create-Shortcut.ps1     # Creates Desktop / Start Menu shortcuts for the Release executable
├── src/
│   └── MuteSnip/
│       ├── Program.cs          # Entry point: routes GUI (no args), CLI (capture/redact), or MCP (stdio)
│       ├── Annotations/        # Non-destructive annotation models & GDI+ renderer
│       ├── Assets/             # Multi-resolution application icon (app.ico)
│       ├── Automation/         # Shared headless capture/redact pipeline used by CLI & MCP
│       ├── Capture/            # Multi-monitor / PerMonitorV2 screen + cursor capture
│       ├── Cli/                # Argument parsing and headless CLI runner
│       ├── Configuration/      # Persistent user settings (%AppData%\MuteSnip\settings.json)
│       ├── Context/            # OS, active app, DPI, and browser URL collection + Markdown formatter
│       ├── Export/             # Clipboard, PNG export, filename masks, and footer renderer
│       ├── Mcp/                # Local Privacy-Safe MCP server over stdio
│       ├── Overlay/            # Fullscreen capture overlay, resize handles & floating toolbar
│       ├── Privacy/            # Local Windows.Media.Ocr wrapper, PII/secret detector & custom PII rules
│       └── SystemIntegration/  # System tray icon, menu, and global hotkeys
└── tests/
    └── MuteSnip.Tests/         # xUnit tests for PII detection, annotations, settings, context, and export
```

## Testing Auto-Blur Locally

Open `docs/pii-test-sandbox.html` in any browser, capture the page, and press `P`. The page contains synthetic sample data covering GDPR/CCPA/UK, CIS/152-FZ forms, PCI-DSS payment card tables, and common developer secrets.

## License

GNU GPL v3 — see [LICENSE](LICENSE).  
Created by **Artur Maghakyan** ([@arturmaghakyan](https://github.com/arturmaghakyan)).
