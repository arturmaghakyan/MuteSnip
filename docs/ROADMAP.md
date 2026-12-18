# MuteSnip Roadmap

Coarse-grained direction for MuteSnip — no fixed ETAs, only general themes and ideas. Core principle: **100% offline by default**, zero telemetry, and no built-in network auto-updater.

## Shipped (v1.0.x)

- Offline, multi-monitor / Per-Monitor DPI screen capture with cursor support (v1.0.0–v1.0.2).
- Inline annotations (rectangles, arrows, numbered steps, highlighter, text labels), Shift arrow snapping, and mouse-wheel size cycling.
- On-device `Windows.Media.Ocr` Auto-Blur with Mosaic ↔ Solid redaction (`X`), preserving non-PII values.
- QA environment footer (`F`) and Markdown snippet (`M`) with URL secret sanitization.

## Near-Term Quick Wins

- Custom company PII rules in `settings.json` (user-defined regex patterns and field labels).
- Windows package manager distribution (`winget` / `scoop`) without adding network code to `MuteSnip.exe`.
- Additional annotation polish: oval/ellipse tool and temporary toolbar hide on `Ctrl`.

## v1.1 — Automation & Privacy-Safe AI Workflows

- Headless CLI (`MuteSnip.exe capture --out ... --auto-blur`).
- Built-in local Privacy-Safe MCP server (`stdio`) so AI coding agents can capture already-redacted screenshots without leaking secrets into context.

## v1.2 — Optional AI-Assisted NDA Redaction

- Optional semantic / NDA redaction pass over OCR text via OpenAI-compatible endpoints — **local/on-premise models first** (Ollama, LM Studio, vLLM, corporate gateways), with cloud endpoints strictly opt-in and **off by default**.

## v2.0+ & Exploring

- Cross-platform **macOS** support with native on-device OCR and Homebrew distribution.
- Evidence / Story Mode for multi-step bug-report capture series.
- Local browser companion extension to attach console errors and failed 4xx/5xx network logs offline.
- Compact Settings UI over `settings.json`.
- Short video / GIF capture.
- Multi-language UI localization (i18n).
