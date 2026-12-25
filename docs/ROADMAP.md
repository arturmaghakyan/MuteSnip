# MuteSnip Roadmap

Coarse-grained direction for MuteSnip — no fixed ETAs, only general themes and ideas. Core principle: **100% offline by default**, zero telemetry, and no built-in network auto-updater.

## Shipped (v1.0.x – v1.1.1)

- Offline, multi-monitor / Per-Monitor DPI screen capture with cursor support (v1.0.0–v1.0.2).
- Inline annotations (rectangles, ellipses, straight lines, arrows with Shift snapping, numbered steps, highlighter, multiline text, hover-to-move, hover + `Delete`/`Backspace` removal with `Ctrl+Z` undo, `50%–200%` size slider + mouse wheel, 8-color palette, temporary toolbar hide on `Ctrl`).
- Compact Windows 11 Snipping Tool-style floating toolbar with embedded popups (`Shapes`, `Style`, `PII`, `QA`) and fixed top-center toolbar for opened/pasted images (`v1.1.1`).
- Native Windows 11 Fluent Dark `Settings` window (`General`, `Privacy & QA`, `MCP`, in-UI `Custom PII` editor, `Cancel` / `Apply` / `OK`) and dark-themed tray menu (`v1.1.1`).
- On-device `Windows.Media.Ocr` Auto-Blur with Mosaic ↔ Solid redaction (`X`), optional `AutoBlurOnSelect`, DBeaver/SQL schema metadata false-positive suppression, and custom company PII rules (ReDoS-safe regex patterns, field labels, allowlist, ignore labels).
- Open existing image / paste from clipboard into the editor, plus PNG and JPEG (`JpegQuality`) export.
- QA environment footer (`F`) and Markdown snippet (`M`) with URL secret sanitization.
- Headless CLI (`MuteSnip.exe capture` and `redact`) bypassing the tray singleton mutex.
- Built-in local Privacy-Safe MCP server (`stdio`) with background `PrintWindow` capture and fail-closed redaction policy (`v1.1.0`).
- Windows package manager manifests (`winget` / `scoop`) under `packaging/` without adding network code to `MuteSnip.exe` (`v1.1.1`).

## v1.2 — Productivity, Recall & Optional AI-Assisted NDA Redaction

- **Copy text (OCR):** one-click copy of recognized text from the screenshot directly inside the editor (`QA` / `OCR` action).
- **DBeaver & table recall improvements:** recognize `first_name` / `last_name` / `middle_name` columns and normalize table icon prefixes (e.g. `A-Z`) in database grids.
- **Live PII category filter:** optional per-category toggles inside the `PII` popup for quick one-off adjustments.
- Optional semantic / NDA redaction pass over OCR text via OpenAI-compatible endpoints — **local/on-premise models first** (Ollama, LM Studio, vLLM, corporate gateways), with cloud endpoints strictly opt-in and **off by default**.

## v2.0+ & Exploring

- Cross-platform **macOS** support with native on-device OCR and Homebrew distribution.
- Evidence / Story Mode for multi-step bug-report capture series.
- Local browser companion extension to attach console errors and failed 4xx/5xx network logs offline.
- Multi-file `Open image…` queue / tabs.
- Optional 2× export upscale / sharpen pass for tiny UI text.
- Copy recognized OCR text as table (TSV).
- Short video / GIF capture.
- Multi-language UI localization (i18n).
