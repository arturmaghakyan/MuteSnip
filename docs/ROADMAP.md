# MuteSnip Roadmap

Coarse-grained direction for MuteSnip — no fixed ETAs, only general themes and ideas. Core principle: **100% offline by default**, zero telemetry, and no built-in network auto-updater.

## Shipped (v1.0.x – v1.1.0)

- Offline, multi-monitor / Per-Monitor DPI screen capture with cursor support (v1.0.0–v1.0.2).
- Inline annotations (rectangles, ellipses, straight lines, arrows with Shift snapping, numbered steps, highlighter, multiline text, hover-to-move, mouse-wheel size cycling, temporary toolbar hide on `Ctrl`).
- On-device `Windows.Media.Ocr` Auto-Blur with Mosaic ↔ Solid redaction (`X`), optional `AutoBlurOnSelect`, and custom company PII rules in `settings.json` (ReDoS-safe regex patterns, field labels, allowlist, ignore labels).
- Open existing image / paste from clipboard into the editor, plus PNG and JPEG (`JpegQuality`) export.
- QA environment footer (`F`) and Markdown snippet (`M`) with URL secret sanitization.
- Headless CLI (`MuteSnip.exe capture` and `redact`) bypassing the tray singleton mutex.
- Built-in local Privacy-Safe MCP server (`stdio`) with background `PrintWindow` capture and fail-closed redaction policy (`v1.1.0`).

## Near-Term (v1.1.x)

- Compact floating editor toolbar redesign (Windows 11 Snipping Tool-style dropdowns + thickness slider) and fixed top toolbar for opened/pasted images.
- Compact Settings UI over `settings.json` + dark-themed tray menu.
- Windows package manager distribution (`winget` / `scoop`) without adding network code to `MuteSnip.exe`.

## v1.2 — Optional AI-Assisted NDA Redaction

- Optional semantic / NDA redaction pass over OCR text via OpenAI-compatible endpoints — **local/on-premise models first** (Ollama, LM Studio, vLLM, corporate gateways), with cloud endpoints strictly opt-in and **off by default**.

## v2.0+ & Exploring

- Cross-platform **macOS** support with native on-device OCR and Homebrew distribution.
- Evidence / Story Mode for multi-step bug-report capture series.
- Local browser companion extension to attach console errors and failed 4xx/5xx network logs offline.
- Compact Settings UI over `settings.json`.
- Short video / GIF capture.
- Multi-language UI localization (i18n).
