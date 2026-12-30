# MuteSnip Roadmap

Coarse-grained direction for MuteSnip — no fixed ETAs, only general themes and ideas. Core principle: **100% offline by default**, zero telemetry, and no built-in network auto-updater.

## Shipped (v1.0.x – v1.3.0)

- Offline, multi-monitor / Per-Monitor DPI screen capture with cursor support (`v1.0.0`–`v1.0.2`), optional `Include mouse cursor` toggle in `Settings → General`, and mixed-DPI overlay toolbar/popup scale compensation (`v1.3.0`).
- Inline annotations (rectangles, ellipses, straight lines, arrows with Shift snapping, numbered steps, highlighter, multiline text, hover-to-move, hover + `Delete`/`Backspace` removal with `Ctrl+Z` undo, `50%–200%` size slider + mouse wheel, 8-color palette, temporary toolbar hide on `Ctrl`).
- Compact Windows 11 Snipping Tool-style floating toolbar with split-buttons (`🛡 PII | ▾` 1-click Auto-Blur, blue `Copy | ▾` menu with `Copy Image`, `Copy Text — OCR (E / Ctrl+Shift+C)`, and `Copy QA Markdown (M)`, and `Save | ▾` menu with single Save and Evidence Mode actions), 1-click vector footer icon, and dark-stage framing for small opened/pasted images (`v1.1.1`–`v1.3.0`).
- **Evidence / Story Mode** (`v1.3.0`): capture up to 20 sequential annotated steps with optional captions (`Ctrl+Enter` to add step, `Ctrl+Shift+Enter` or tray menu to finish), exporting an `Evidence_yyyy-MM-dd_HH-mm-ss` folder with `step-XX.png` images, `EVIDENCE.md` report, and clipboard Markdown.
- **Multi-file `Open image…` queue** (`v1.3.0`): select multiple existing images in one dialog, step through them with a live `N/M` queue badge (`Save`/`Copy`/`Add to Evidence` advances, `Esc` cancels remaining, corrupt files skip gracefully).
- **Optional 2× export upscale** (`v1.3.0`): `Settings → General → 2× upscale on export` (`HighQualityBicubic` + light unsharp mask, auto-skipped above `2560×1440` source / `5K` output) for sharper small UI text in PNG/JPEG/clipboard/Evidence exports.
- **Copy Text (OCR)** with shared OCR cache and per-box `[REDACTED]` placeholder masking of all active auto-blur and manual blur regions (`v1.2.0`–`v1.3.0`).
- Native Windows 11 Fluent Dark `Settings` window (`General`, `Privacy & QA`, `MCP`, in-UI `Custom PII` editor, `Cancel` / `Apply` / `OK`) and dark-themed tray menu (`v1.1.1`–`v1.3.0`).
- On-device `Windows.Media.Ocr` Auto-Blur with Mosaic ↔ Solid redaction (`X`), optional `AutoBlurOnSelect`, DBeaver/SQL schema metadata false-positive suppression, `first_name`/`last_name`/`middle_name` + DB-grid icon prefix (`A-Z`/`123`/`#`) table recall, and custom company PII rules (ReDoS-safe regex patterns, field labels, allowlist, ignore labels).
- Open existing image / paste from clipboard into the editor, plus PNG and JPEG (`JpegQuality`) export.
- QA environment footer (`F`) and Markdown snippet (`M`) with URL secret sanitization.
- Headless CLI (`MuteSnip.exe capture` and `redact`) bypassing the tray singleton mutex.
- Built-in local Privacy-Safe MCP server (`stdio`) with background `PrintWindow` capture, fail-closed redaction policy, and 2-step **Vision-assisted MCP redaction** (`inspect_ocr_boxes` + `redact_image` `extra_boxes` / `exclude_boxes`) (`v1.1.0`–`v1.2.0`).
- Windows package manager manifests (`winget` / `scoop`) under `packaging/` without adding network code to `MuteSnip.exe` (`v1.1.1`+).

## Next & Exploring

- **Live PII category filter:** optional per-category toggles inside the `PII` popup for quick one-off adjustments.
- **Optional semantic / NDA redaction pass** over OCR text via OpenAI-compatible endpoints (local/on-premise models first; cloud strictly opt-in and off by default).

## v2.0+ & Exploring

- Cross-platform **macOS** support with native on-device OCR and Homebrew distribution.
- Local browser companion extension to attach console errors and failed 4xx/5xx network logs offline.
- Copy recognized OCR text as table (TSV).
- Short video / GIF capture.
- Multi-language UI localization (i18n).
