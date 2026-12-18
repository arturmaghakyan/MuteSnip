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
- **Fast inline annotations & live resize** — rectangles, arrows, numbered step badges (`1-2-3`), manual blur/redaction regions, translucent highlighter, inline text labels, 3 size presets (`S / M / L`), color palette, 8-point selection resize handles (preserving annotation positions), undo (`Ctrl+Z`), and a compact draggable floating toolbar.
- **On-device PII & secret Auto-Blur** — uses local `Windows.Media.Ocr` (multi-language, with upscaling and contrast inversion for dark DevTools/terminal blocks) plus deterministic pattern and 2D form/table detection to redact sensitive data in one click:
  - **Personal & financial data:** emails, phone numbers (E.164 & local), Luhn-validated payment cards, EU/CIS IBANs (Mod-97), US SSN, UK NINO, Russian INN/SNILS/passport/bank accounts, cadastral numbers, VINs, IPv4/MAC addresses, and labeled form fields / card tables (`Expire Date`, `CVV/CSC2`, `First/Last Name`, `DOB`, etc.).
  - **Developer secrets:** JWTs, `Bearer`/`Basic` auth headers, prefixed API keys (`sk-`, `ghp_`, `AKIA`, `AIza`, `glpat-`, `npm_`, `pypi-`, `hf_`, `SG.`, etc.), Telegram bot tokens, database connection strings with credentials, and `key=value` / env-var secrets.
  - **Mosaic & irreversible Solid Redaction (`X`)** — switch between pixelated mosaic and opaque solid fill; all redaction layers remain non-destructive until export and can be toggled globally or per region.
- **QA environment context** — automatically reads OS version/build, active app name & version, window title, screen resolution/DPI, and active browser URL (via Windows UI Automation), with automatic redaction of sensitive URL query parameters, OAuth fragments, JWTs, and credentials:
  - **Live footer bar (`F`)** appended cleanly below the screenshot.
  - **Markdown snippet (`M`)** copied straight to the clipboard for Jira, GitHub, Linear, or TestRail.
- **Configurable local workflow** — copy to clipboard (`Ctrl+C` / `Enter`), save to PNG (`Ctrl+S`) using `MuteSnip_{yyyy-MM-dd_HH-mm-ss}.png`, customize save folder and global hotkeys in `%AppData%\MuteSnip\settings.json`, apply changes via tray **Reload settings** without restarting, and toggle **Start with Windows** directly from the tray.
- **Offline by default & zero telemetry** — v1.0 runs 100% locally with no accounts, no analytics, and no network code.

## Privacy & Roadmap

MuteSnip is designed to work safely in both strict corporate NDA environments and personal/indie workflows:

- **v1.0 (Current):** 100% offline, zero third-party NuGet dependencies, zero network calls. Safe for strict NDA and air-gapped environments.
- **v1.1 (Planned):** Headless CLI (`MuteSnip.exe capture --out ...`) and built-in local **Privacy-Safe MCP** server (`stdio`) so AI coding agents can capture already-redacted screenshots without leaking secrets into context.
- **v1.2 (Planned):** Optional AI-assisted NDA/context redaction over OCR text via OpenAI-compatible endpoints — supporting **local/on-premise models** (Ollama, LM Studio, vLLM, corporate gateways) as well as **strictly opt-in cloud endpoints**. Cloud mode will always be **off by default** and never required for NDA-sensitive teams.
- **v2.0 (Planned):** Cross-platform **macOS** support with native on-device OCR and distribution via Homebrew.

See the full [Roadmap](docs/ROADMAP.md) for upcoming features and ideas.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `PrintScreen` / `Ctrl+Shift+S` | Start region capture (customizable in `settings.json`) |
| `Enter` (before selection) | Select full screen |
| `1` / `R` | Rectangle tool |
| `2` / `A` | Arrow tool |
| `3` / `N` | Numbered step badge (`1-2-3`) |
| `4` / `B` | Manual blur/redaction region (click existing box to toggle) |
| `5` / `L` | Translucent highlighter |
| `6` / `T` | Inline text label (`Enter` to apply, `Esc` to cancel) |
| `S` | Cycle annotation size (`S / M / L`) |
| `Shift` (while drawing an arrow) | Snap arrow to 45° / horizontal / vertical |
| `Mouse wheel` | Adjust annotation size (`S / M / L`) |
| `P` | Run Auto-Blur / re-scan after resize / toggle detected PII layers |
| `X` | Switch redaction style (`Mosaic` / `Solid`) |
| `H` | Toggle all blur layers |
| `F` | Toggle QA environment footer bar |
| `M` | Copy Markdown environment snippet |
| `Ctrl+Z` | Undo last annotation |
| `Ctrl+C` / `Enter` | Copy screenshot to clipboard |
| `Ctrl+S` | Save screenshot to default folder |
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
  "IncludeContextFooter": false,
  "SanitizeContextUrl": true,
  "UseSolidRedaction": false,
  "AnnotationSize": "M",
  "EnablePrintScreen": true,
  "CaptureHotkey": "Ctrl+Shift+S"
}
```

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
│       ├── Annotations/        # Non-destructive annotation models & GDI+ renderer
│       ├── Assets/             # Multi-resolution application icon (app.ico)
│       ├── Capture/            # Multi-monitor / PerMonitorV2 screen + cursor capture
│       ├── Configuration/      # Persistent user settings (%AppData%\MuteSnip\settings.json)
│       ├── Context/            # OS, active app, DPI, and browser URL collection + Markdown formatter
│       ├── Export/             # Clipboard, PNG export, filename masks, and footer renderer
│       ├── Overlay/            # Fullscreen capture overlay, resize handles & floating toolbar
│       ├── Privacy/            # Local Windows.Media.Ocr wrapper and PII/secret detector
│       └── SystemIntegration/  # System tray icon, menu, and global hotkeys
└── tests/
    └── MuteSnip.Tests/         # xUnit tests for PII detection, annotations, settings, context, and export
```

## Testing Auto-Blur Locally

Open `docs/pii-test-sandbox.html` in any browser, capture the page, and press `P`. The page contains synthetic sample data covering GDPR/CCPA/UK, CIS/152-FZ forms, PCI-DSS payment card tables, and common developer secrets.

## License

GNU GPL v3 — see [LICENSE](LICENSE).  
Created by **Artur Maghakyan** ([@arturmaghakyan](https://github.com/arturmaghakyan)).
