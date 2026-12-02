# PvZ Fusion Localizer v2.0 — Setup & User Guide

A dedicated **Windows (.NET 10 WPF)** desktop workbench and stdio **MCP server** for creating, editing, validating, and building translations for *Plants vs. Zombies: Fusion*.

---

## Setup Guide

### Option A: For Translators (Prebuilt Release — Recommended)

1. **Fork & Clone the Repository**
   - Fork [`Tproplay/Pvz-Fusion-Translation-Lite`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite) on GitHub (if you plan to submit translations via Pull Request).
   - Clone your fork to your PC:
     ```powershell
     git clone https://github.com/<your-username>/Pvz-Fusion-Translation-Lite.git
     ```

2. **Download PvZ Fusion Localizer**
   Go to the **[Dev Tools Release](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/releases/tag/dev-tools)** and download one of the Windows (`win-x64`) packages:

   | Package | Requirements | Best For |
   |---|---|---|
   | **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** | None (self-contained single-file) | Translators who want to extract and run immediately with zero setup |
   | **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** | [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | Lightweight download (~280 KB) if .NET 10 is already installed |

3. **Extract & Launch**
   - Extract the ZIP into any folder (or directly inside your cloned repository folder).
   - Double-click `PvzFusionLocalizer.exe`.

4. **Connect or Clone Your Repository (Optional Setup Wizard)**
   - If launched inside the repository folder, Localizer auto-detects `localization/` and `scripts/`.
   - If no repository is found (or if you click **Setup / Clone...** in **Locales (`Ctrl+5`)** or **Settings (`Ctrl+7`)**), the optional **Repository Setup Wizard** lets you:
     - **Clone via Git** (official repo or your GitHub fork, optionally auto-adding `upstream`).
     - **Download Translation Pack (ZIP)** directly from GitHub if you don't have Git installed.
     - **Open Existing Folder** or **Skip for Now**.
   - Optionally configure a Python virtual environment (`.venv`) and PC game directory during setup.

5. **Check & Download Updated Translations + Localizer App Updates**
   - Localizer automatically checks GitHub for newer translations on startup (toggleable in **Settings**) and shows a notification banner on the **Dashboard** whenever new commits are available.
   - Click **Check Updates** or **Download Updates** in the **Dashboard** or **Locales (`Ctrl+5`)** to download only the changed files (via Git delta pull or GitHub Compare API for ZIP packs).
   - Localizer also checks the **`dev-tools`** release on startup (and via **Settings -> Check App Update**) and lets you click **Update & Restart** to download and apply new `PvzFusionLocalizer.exe` builds automatically.

5. **Select or Create a Locale**
   - Open **Locales (`Ctrl+5`)** to switch between existing language packs (e.g., `en`) or click **+ New Locale** to bootstrap a new language pack under `localization/<code>/`.

6. **(Optional) Configure Game Build Paths**
   - Only needed if you want to build and test patched game files from **Build & Audit (`Ctrl+4`)**:
     - Set **PC Game Directory** (folder containing `PlantsVsZombiesRH.exe`) and/or **Base Android APK** in **Build & Audit** or **Settings**.
     - Ensure Python 3.10+ and project dependencies (`.\.venv`) are available if running build scripts from the GUI.

### Option B: Building From Source (Developers)

Requires the **.NET 10 SDK** on Windows and Python `.venv` (for packaging):

```powershell
# Build Release binary
dotnet build tools\PvzFusionLocalizer\PvzFusionLocalizer.csproj -c Release

# Publish runnable folder to build\PvzFusionLocalizer\
dotnet publish tools\PvzFusionLocalizer\PvzFusionLocalizer.csproj -c Release -r win-x64 --no-self-contained -o build\PvzFusionLocalizer -p:DebugType=none -p:DebugSymbols=false

# Package both Standalone and Lightweight (.NET 10) release ZIPs
.\.venv\Scripts\python.exe scripts\package_localizer.py
```

---

## Workspace Overview

You can collapse the left navigation rail at any time using the **`«` / `»`** toggle button at the top of the sidebar to switch between full labels and an icon-only rail. Progress bars across the workspace smoothly color-grade from **Red -> Amber -> Green** based on completion.

### 1. Dashboard (`Ctrl+1`)
- **Live Locale KPIs**: Tracks overall completion percentage, untranslated remaining entries, active linter warnings, and localized texture coverage.
- **Per-Table Breakdown**: Hover any table row for a description of what it translates, or click **Edit** / **Warnings** to jump straight into it.
- **Global Search**: Searches keys, Chinese source text, English reference text, and your target translations across every table at once. Double-click any search hit to jump straight to that row.
- **Locale Metadata Editor**: Update `name`, `native_name`, and `game_version` in `localization/<locale>/locale.json`.

### 2. String Tables Workbench (`Ctrl+2`)
- **Unified Multi-Table Editing**: Edits stay cached in memory across table switches with unsaved badges, **Save Table** (`Ctrl+S`), **Save All** (`Ctrl+Shift+S`), **Revert Entry** (`Ctrl+R`), and close protection.
- **Table Group Hints**: Hover over any table in the left table list (or the category filter dropdown) to see a tooltip describing its file and purpose.
- **Combined Almanac Entries**: Plants and Zombies Almanac entries combine `name`, `info`, and `introduce` into unified rows (and merge `type` with `name` when identical) for faster editing.
- **Clean Toolbar & View Controls**:
  - **Pagination**: `50`, `100`, `250`, `500`, or `All` rows per page.
  - **Filters ▾**: `Untranslated`, `Warnings`, `Modified`, `Protected`.
  - **Columns ▾**: Toggle visibility of `Key`, `Source (Chinese)`, `English Reference`, `Target Translation`, and `Warnings`.
  - **Tools ▾**: `Next Untranslated`, `Next Warning`, `Find & Replace`, `+ Add Entry`, `Fill Empty ← English`, `Trim Whitespace`, `Revert Table`, `CSV Export / Import`.
  - **View ▾**: Toggle `Entry Inspector`, `Rich-Text / Card Preview`, in-cell rich text, line wrapping, and `Color Tag & Regex Patterns`.
- **Rich-Text Preview, In-Game Almanac Card & Regex Tester**:
  - Live Unity Rich-Text preview supporting `<color>`, `<b>`, `<i>`, `<u>`, `<size>`, `<align=left|center|right|justify>`, and `\n`.
  - Dedicated **In-Game Almanac Card Preview** when editing `Plants Almanac & Names` (wooden brown frame, yellow `{Name}({ID})`, warm parchment) or `Zombies Almanac & Names` (stone grey-purple frame, green `{Name}({ID})`, cool lavender parchment).
  - Embedded **Live Regex Rule Tester** when editing `Strings/core/translation_regexs.json` to test sample Chinese strings against patterns and 1-based `{1}`/`$1` replacements.
  - Typing `<` in the target editor opens tag autocomplete suggestions; typing `>` auto-inserts matching closing tags (configurable in **Settings**).
- **Right-Click Copy Menu**: Right-click any row in the table to copy its **Source (Chinese)**, **English Reference**, **Target Translation**, or **Key** directly to the clipboard.
- **Plant & Zombie Glossary (`Ctrl+G`)**: Live dictionary synced with Almanac plant/zombie names, supporting search, category filtering, **In Entry** auto-matching, and one-click cursor insertion.
- **Zen Mode (`F10` / `Ctrl+Shift+Z`)**: Distraction-free two-column editing view with proportional cards (`Source`, `English Reference`, `Target Translation`, and `Live Preview`) and quick entry stepping (`Alt+Left` / `Alt+Right`).
- **Built-in Translation Linter**: Checks `{0}` / `{1}` placeholder parity, 1-based regex capture bounds, Unity rich-text tag balance, protected enum identifiers (`shooting_group_names.json`), and remaining CJK characters for non-CJK locales.

### 3. Textures (`Ctrl+3`)
- **UI Texture Inspector**: Alpha checkerboard side-by-side comparison between English reference sprites and localized overrides (`Textures/`):
  - **Mouse Wheel** to zoom in/out, **Right Mouse Button (`RMB`) drag** to pan, **Reset Fit** to re-center.
  - Drag-and-drop PNG/JPG onto the Target panel, **Copy from EN**, **Reset Override**, and automatic dimension mismatch warnings.

### 4. Build & Audit (`Ctrl+4`)
- Build directly from the app for **PC** (`scripts/build_pc.py`) or **Android** (`scripts/build_android.py`) with granular component checkboxes (**Strings**, **Textures**, **Textures (enhanced)**, **Audios**).
- Includes live elapsed build timer, **CJK Audit** (`scripts/audit_remaining_cjk.py`), auto-scroll toggle, log copy, and log export.

### 5. Locales (`Ctrl+5`)
- **+ New Locale**: Bootstrap a new language folder under `localization/<code>/` with presets for common languages (optionally seeded from English or initialized with empty targets).
- **Reload Disk**: Refresh in-memory tables after external Git pulls or AI/MCP edits.
- **Active Locale Font (`.ttf`)**: Preview glyph/diacritic coverage with an editable sample box and size slider, or swap in a new TrueType font for the locale.

### 6. Help & Feedback (`Ctrl+6`)
- **Report Untranslated**: Opens the dedicated GitHub `Report Untranslated Text` issue form pre-filled with the active locale, table, entry key, and source snippet.
- **Send Feedback**: Opens the dedicated GitHub `Send Feedback (Localizer)` issue form.
- **Keyboard Shortcuts & Quick Tips**: Quick reference right inside the app.

### 7. Settings (`Ctrl+7`)
- **Appearance & Workspace**: Toggle Dark/Light theme, set the Repository Root path, and configure tag autocomplete & build log behavior.
- **MCP Integration**: One-click **Copy MCP Config JSON** for AI coding assistants.
- **Credits & Attribution**: Project and tool contributor credits.
- Preferences persist in `%APPDATA%/PvzFusionLocalizer/settings.json`.

---

## AI Agent Integration (Built-in MCP Server)

`PvzFusionLocalizer.exe` ships with a zero-dependency **Model Context Protocol (MCP)** stdio JSON-RPC 2.0 server (`--mcp`) so AI assistants (Claude Desktop, Cursor, Gemini CLI, Antigravity) can read untranslated entries/warnings, inspect the glossary, and write validated translations directly to JSON files.

In **Settings (`Ctrl+7`)**, click **Copy MCP Config JSON** to copy a ready-to-use server block, or configure manually:

```json
{
  "mcpServers": {
    "pvz-fusion-localizer": {
      "command": "C:\\path\\to\\PvzFusionLocalizer.exe",
      "args": [
        "--mcp",
        "--repo",
        "C:\\path\\to\\Pvz-Fusion-Translation-Lite"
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

After an external agent updates files on disk, click **Reload Disk** in **Locales (`Ctrl+5`)** to refresh the UI.

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+1` .. `Ctrl+7` | Switch sections (Dashboard, String Tables, Textures, Build & Audit, Locales, Help, Settings) |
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
