# PvZ: Fusion — Dev Tools & Localization Workbench (v2.0)

This persistent **Dev Tools** release hosts standalone contributor and translator utilities for *Plants vs. Zombies: Fusion*, kept separate from player game releases (`v4.2`).

---

## 📦 Included Assets

### 1. PvZ Fusion Localizer v2.0 (`.NET 10` WPF Workbench + MCP Server)
A visual multi-language localization workbench, linter, asset inspector, build runner, and built-in **MCP stdio server (`--mcp`)** for `localization/<locale>/` translation packs.

- **Choose your Windows (`win-x64`) package**:
  - **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** *(Recommended)* — Self-contained single-file build; requires **no .NET installation**. Extract and run `PvzFusionLocalizer.exe`.
  - **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** — Lightweight build for machines that already have the **.NET 10 Desktop Runtime (x64)** installed.

#### Key Features
- **Dashboard & Global Cross-Table Search**: Live completion KPIs, warning badges, locale metadata editor (`locale.json`), and instant search across all string, Almanac, and Enum tables.
- **String Tables Pro Workbench**: Pagination (`50 / 100 / 250 / 500 / All`), column visibility selector, grouped `Filters ▾` / `Tools ▾` / `View ▾` popups, inline Find & Replace (`Ctrl+H`), collapsible Entry Inspector & preview panes, and full-screen **Zen Mode (`F10`)**.
- **Specialized Inspectors & Editors**: Live Unity Rich-Text preview (`<color>`, `<b>`, `<i>`, `<u>`, `<size>`, `<align>`), tag autocomplete on `<` with auto-close, dedicated **Suburban Almanac Card Preview**, embedded **Live Regex Rule Tester**, and live **Plant & Zombie Glossary (`Ctrl+G`)**.
- **Assets & Font Manager**: Live `.ttf` glyph previewer and side-by-side checkerboard UI texture inspector (`Ctrl+Scroll` zoom, **Right Mouse Button drag** pan, drag-and-drop PNG replacement, dimension mismatch detection).
- **Build & Audit Console**: Run PC or Android builds directly from the UI with component toggles (**Strings**, **Textures**, **Textures (enhanced)**, **Audios**) and CJK audits.
- **Built-in AI Agent MCP Server (`--mcp`)**: Zero-dependency stdio JSON-RPC 2.0 server (`list_locales`, `list_tables`, `get_entries`, `get_glossary`, `update_translations`, `create_locale`).

📖 Full guide & keyboard shortcuts: [docs/LOCALIZER.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/docs/LOCALIZER.md)

### 2. Custom Level Port Converter (`PvZ-Fusion-Custom-Level-Converter.zip`)
Standalone Python + Windows drag-and-drop (`convert_level.bat`) tool to translate Chinese custom level JSON port/node names (`"触发"`, `"行"`, `"完成"`, etc.) into English port names so community levels work properly in the English build.

📖 Full guide: [docs/CUSTOM-LEVEL-CONVERTER.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/docs/CUSTOM-LEVEL-CONVERTER.md)

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 55.99 MB (58,705,364 bytes) | `da9f74c0fbc6355ccdb4d73107a075f6e03f2bae9c0843efff76dabe359413e4` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.16 MB (168,331 bytes) | `44b1724ddda9fcba54a0be3c89c0891c6338b34ce29312841334101783e595ab` |
| `PvZ-Fusion-Custom-Level-Converter.zip` | 0.03 MB (35,284 bytes) | `4c8989c13547166ab813d00bd63f121ee27352b9eb3489c0a7767b5110540089` |
