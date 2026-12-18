# MuteSnip Architecture

## 1. Design Principles

1. **100% local & offline-first:**
   No network calls, no telemetry, no cloud APIs, no accounts. Safe for strict NDA and air-gapped environments.
2. **Fast path first, heavy work off the UI thread:**
   On `PrintScreen` the desktop is captured immediately (all monitors, physical pixels) so transient UI such as menus and tooltips is frozen, and the overlay appears without waiting for any analysis. QA context collection (including UI Automation for the browser URL) and local OCR (`Windows.Media.Ocr`) run on background `Task` workers with timeouts and `CancellationToken`s.
3. **Non-destructive redaction until export:**
   Manual blur/redaction regions and Auto-Blur PII layers are stored as annotation layers. They can be toggled globally (`H`) or per region, switched between mosaic and solid fill (`X`), and are only baked into pixels when rendering the exported PNG / clipboard bitmap.
4. **Per-Monitor DPI awareness (`PerMonitorV2`):**
   Each monitor is captured at its own physical resolution and DPI scale; overlay coordinates, resize handles, and rendered annotations are mapped back correctly across mixed-DPI setups.
5. **Zero third-party NuGet dependencies:**
   Built purely on the .NET 9 Desktop Runtime plus WinRT (`Windows.Media.Ocr`) and Win32 interop (`RegisterHotKey`, `GetCursorPos`, startup registry, etc.).

---

## 2. Pipeline

```text
[Global Hotkey: PrintScreen / Ctrl+Shift+S]
        │
        ├──► (1) Sync/Fast: Capture all monitors (PerMonitorV2, physical pixels + cursor)
        │        └──► Show fullscreen WPF Overlay window(s) immediately
        │
        ├──► (2) Async Background: QA Context Collector
        │        ├── OS version/build, timestamp, resolution & DPI info
        │        ├── Active window title & process/version (Win32)
        │        └── Active browser URL (Windows UI Automation, with timeout)
        │             └── UrlSanitizer (query params, OAuth fragments, JWTs, credentials)
        │
        └──► (3) User selects region on Overlay
                 ├──► Inline annotations (rectangles, arrows, step badges, highlighter,
                 │     text, manual blur/solid regions) + 8-point resize handles
                 │
                 └──► Async Background: OCR + PII Worker (on demand via `P`)
                      ├── Optional 2x upscale for small UI fonts
                      ├── Contrast inversion for dark regions (DevTools, terminals)
                      ├── Windows.Media.Ocr -> words + bounding boxes
                      └── PiiDetector (regex + heuristics + 2D form/table detection)
                           └──► Highlighted redaction layers on Overlay (1-click blur / solid)
```

---

## 3. Module Layout (`src/MuteSnip`)

- `Annotations/` — non-destructive annotation models (shapes, text, numbered steps, manual blur, mosaic & solid redaction layers) and the GDI+ renderer that composites them at export time.
- `Assets/` — application resources, including the multi-resolution icon (`app.ico`).
- `Capture/` — multi-monitor / `PerMonitorV2` screen capture, virtual-screen geometry, and mouse cursor compositing.
- `Configuration/` — `AppSettings` persisted as JSON in `%AppData%\MuteSnip\settings.json` with and normalization of values (file mask, hotkey, annotation size).
- `Context/` — QA environment context collection: OS version/build, active app name & version, window title, resolution/DPI, and browser URL via Windows UI Automation, plus the Markdown formatter for bug-report snippets.
- `Export/` — clipboard copy, PNG export, filename mask expansion (`MuteSnip_{yyyy-MM-dd_HH-mm-ss}.png`), and `ContextFooterRenderer` for the optional QA footer bar appended below the image.
- `Overlay/` — fullscreen WPF capture overlay: region selection, 8-point resize handles, floating draggable toolbar, keyboard shortcuts, PII highlight rendering, and live footer preview.
- `Privacy/` — `WindowsOcrService` (local `Windows.Media.Ocr` wrapper with upscaling and dark-region contrast inversion), `PiiDetector` (personal/financial data, developer secrets, 2D form & card tables), and `UrlSanitizer`.
- `SystemIntegration/` — WinForms system tray icon and menu, global hotkey registration (`RegisterHotKey`), and Windows startup registry management.

---

## 4. Tests

- `tests/MuteSnip.Tests/` — xUnit suite covering `PiiDetector`, `UrlSanitizer`, annotation models and rendering helpers, `AppSettings` load/save, context formatting, and export filename masks.

---

## 5. Roadmap

### v1.0 (Current)
- [x] System tray, global hotkeys (`PrintScreen`, `Ctrl+Shift+S`), Windows startup toggle.
- [x] Multi-monitor / Per-Monitor DPI capture with cursor and delayed capture.
- [x] Fullscreen overlay with region selection, 8-point resize handles, and floating toolbar.
- [x] Inline annotations: rectangles, arrows, numbered steps, manual blur/redaction, highlighter, text labels, size presets, color palette, undo.
- [x] On-device PII Auto-Blur via `Windows.Media.Ocr`, with mosaic ↔ solid redaction toggle.
- [x] QA environment context (OS, app, DPI, browser URL) as live footer and Markdown snippet, with URL sanitization.
- [x] Local `settings.json` configuration with reload without restart.

### v1.1 (Planned)
- [ ] Headless CLI (`MuteSnip.exe capture --out ...`).
- [ ] Built-in local, privacy-safe MCP server (`stdio`) exposing already-redacted captures to AI coding agents.

### v1.2 (Planned)
- [ ] Optional AI-assisted NDA/context redaction over OCR text via OpenAI-compatible endpoints (local/on-premise models first; cloud strictly opt-in and off by default).

### v2.0 (Planned)
- [ ] Cross-platform **macOS** support with native on-device OCR and Homebrew distribution.
