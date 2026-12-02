# PvZ Fusion Localizer v2.0 — Multi-Language Workbench & Builder

A dedicated **Windows (.NET 10 WPF)** desktop workbench and stdio **MCP server** for creating, editing, validating, and building translations for *Plants vs. Zombies: Fusion*.

### 📥 Downloads
Go to the persistent **[Dev Tools Release](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/dev-tools)** and choose one of the two Windows (`win-x64`) packages:

| Package | Requirements | Best For |
|---|---|---|
| **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** | None (self-contained single-file) | Translators who want to extract and run immediately with zero setup |
| **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** | [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | Lightweight download (~250 KB) if .NET 10 is already installed |

> [!TIP]
> You can launch `PvzFusionLocalizer.exe` directly inside a cloned repository—it automatically detects the `localization/` and `scripts/` folders—or select any repository folder inside **Settings & Locales** (`Ctrl+5`).

---

## Key Capabilities

### 1. Dashboard & Cross-Table Search (`Ctrl+1`)
- **Live Locale KPIs**: Tracks total translated entries, remaining strings, active linter warnings, and localized UI texture coverage across all tables.
- **Per-Table Breakdown**: One-click **Edit** or **Warnings** jump links for every table.
- **Global Search**: Searches keys, Chinese source text, English reference text, and your target translations across every table at once. Double-click any search hit to jump straight to that row.
- **Locale Metadata Editor**: Update `name`, `native_name`, and `game_version` in `localization/<locale>/locale.json`.

### 2. String Tables Workbench (`Ctrl+2`)
- **Unified Multi-Table Editing**: Edits stay cached in memory across table switches with unsaved badges, **Save Table** (`Ctrl+S`), **Save All** (`Ctrl+Shift+S`), **Revert Entry** (`Ctrl+R`), and close protection.
- **Clean Toolbar & View Controls**:
  - **Pagination**: `50`, `100`, `250`, `500`, or `All` rows per page.
  - **Sub-Selectors**: Grouped **Filters ▾** (`Untranslated`, `Warnings`, `Modified`, `Protected`), **Columns ▾** visibility toggles, **Tools ▾** (`Next Untranslated`, `Next Warning`, `Find & Replace`, `+ Add Entry`, `Fill Empty ← English`, `Trim Whitespace`, `Revert Table`, `CSV Export / Import`), and **View ▾** (`Entry Inspector`, `Rich-Text / Card Preview`, in-cell rich text & line wrapping).
- **Rich-Text Preview, Almanac Card & Regex Tester**:
  - Live Unity Rich-Text preview (`<color>`, `<b>`, `<i>`, `<u>`, `<size>`, `<align>`, `\n`).
  - Dedicated **Suburban Almanac Card Preview** when editing `Plants Almanac & Names` or `Zombies Almanac & Names`.
  - Embedded **Live Regex Rule Tester** when editing `translation_regexs.json` to test sample Chinese strings against patterns and `{1}`/`$1` replacements.
  - Typing `<` in the target editor opens tag autocomplete suggestions; typing `>` auto-inserts matching closing tags (configurable in Settings).
- **Right-Click Copy Menu**: Right-click any row in the table to copy its **Source (Chinese)**, **English Reference**, **Target Translation**, or **Key** directly to the clipboard.
- **Plant & Zombie Glossary (`Ctrl+G`)**: Live dictionary synced with Almanac plant/zombie names, supporting search, category filtering, **In Entry** auto-matching, and one-click cursor insertion.
- **Zen Mode (`F10` / `Ctrl+Shift+Z`)**: Distraction-free two-column editing view with fixed proportional cards (`Source`, `English Reference`, `Target Translation`, and `Live Preview`) and quick entry stepping (`Alt+Left` / `Alt+Right`).
- **Built-in Translation Linter**: Checks `{0}` / `{1}` placeholder parity, 1-based regex capture bounds, Unity rich-text tag balance, protected enum identifiers (`shooting_group_names.json`), and remaining CJK characters for non-CJK locales.

### 3. UI Textures Inspector (`Ctrl+3`)
- **UI Texture Inspector**: Alpha checkerboard side-by-side comparison between English reference sprites and localized overrides (`Textures/`):
  - `Ctrl + Scroll` to zoom, **Right Mouse Button (`RMB`) drag** to pan, **Reset Fit** to re-center.
  - Drag-and-drop PNG/JPG onto the Target panel, **Copy from EN**, **Reset Override**, and automatic dimension mismatch warnings.

### 4. Build & Audit Console (`Ctrl+4`)
- Build directly from the app for **PC** (`scripts/build_pc.py`) or **Android** (`scripts/build_android.py`) with granular component checkboxes:
  - **Strings**
  - **Textures**
  - **Textures (enhanced)**
  - **Audios**
- Includes live elapsed build timer, **CJK Audit** (`scripts/audit_remaining_cjk.py`), auto-scroll toggle, log copy, and log export.

### 5. Multi-Locale Creation, Font & Settings (`Ctrl+5`)
- Click **+ New Locale** to bootstrap a new language folder under `localization/<code>/` with presets for common languages (optionally seeded from English or initialized with empty targets).
- **Active Locale Font (`.ttf`)**: Preview glyph/diacritic coverage with an editable sample box and size slider, or swap in a new TrueType font for the locale.
- App preferences (theme, page size, columns, build flags, repo path) persist in `%APPDATA%/PvzFusionLocalizer/settings.json`.

---

## AI Agent Integration (Built-in MCP Server)

`PvzFusionLocalizer.exe` ships with a zero-dependency **Model Context Protocol (MCP)** stdio JSON-RPC 2.0 server (`--mcp`) so AI assistants (Claude Desktop, Cursor, Gemini CLI, Antigravity) can read untranslated entries/warnings, inspect the glossary, and write validated translations directly to JSON files.

In **Settings & Locales (`Ctrl+5`)**, click **Copy MCP Config JSON** to copy a ready-to-use server block, or configure manually:

```json
{
  "mcpServers": {
    "pvz-fusion-localizer": {
      "command": "C:\\path\\to\\PvzFusionLocalizer.exe",
      "args": [
        "--mcp",
        "--repo",
        "C:\\path\\to\\Pvz Fusion Translation"
      ]
    }
  }
}
```

### Exposed MCP Tools
| Tool | Description |
|---|---|
| `list_locales` | Lists available language packs under `localization/` |
| `list_tables` | Lists tables for a locale with entry counts, untranslated counts, and warning counts |
| `get_entries` | Paginated query with `only_untranslated`, `only_warnings`, and `search` filters |
| `get_glossary` | Queries Plant & Zombie terminology for consistent translation |
| `update_translations` | Applies batch translations and runs `TranslationLinter` validation before saving |
| `create_locale` | Creates a new `localization/<code>/` pack with `locale.json` |

After an external agent updates files on disk, click **Reload Disk** in **Settings & Locales** to refresh the UI.

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+1` .. `Ctrl+5` | Switch sections (Dashboard, String Tables, Assets & Font, Build & Audit, Settings & Locales) |
| `Ctrl+S` | Save current table |
| `Ctrl+Shift+S` | Save all modified tables |
| `Ctrl+F` | Focus string table search box |
| `Ctrl+H` | Toggle Find & Replace bar |
| `Ctrl+G` | Toggle Plant & Zombie Glossary panel |
| `Ctrl+Shift+E` | Copy English reference into selected entry |
| `Ctrl+Shift+C` | Copy Chinese source into selected entry |
| `Ctrl+R` | Revert selected entry to last saved value |
| `Alt+Down` or `F3` | Jump to next untranslated entry |
| `Alt+W` | Jump to next entry with a linter warning |
| `Alt+Left` / `Ctrl+PageUp` | Previous page (or previous entry in Zen Mode) |
| `Alt+Right` / `Ctrl+PageDown` | Next page (or next entry in Zen Mode) |
| `F10` or `Ctrl+Shift+Z` | Toggle Zen Mode |
| `F11` | Toggle Fullscreen / Windowed mode |
| `Esc` | Exit Zen Mode (or exit Fullscreen if Zen Mode is inactive) |

---

## Building From Source

Requires the **.NET 10 SDK** on Windows:

```powershell
# Run in Debug/Release
dotnet build tools\PvzFusionLocalizer\PvzFusionLocalizer.csproj -c Release

# Package both Standalone and Lightweight (.NET 10) release ZIPs
.\.venv\Scripts\python.exe scripts\package_localizer.py
```
