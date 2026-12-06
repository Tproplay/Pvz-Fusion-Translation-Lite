# PvZ: Fusion — Dev Tools (PvZ Fusion Localizer v2.0)

Standalone Windows (`.NET 10` WPF) localization workbench and built-in stdio MCP server (`--mcp`) for *Plants vs. Zombies: Fusion* translation packs.

- **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** *(Recommended)* — Self-contained single-file build (no .NET installation required).
- **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** — Lightweight build (requires [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)).

📖 **Setup Guide, MCP Config & Shortcuts**: [docs/LOCALIZER.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/docs/LOCALIZER.md)  
🤝 **Contributor & PR Guide**: [CONTRIBUTING.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/CONTRIBUTING.md)

---

## ✨ What's New
- **Built-In App Self-Updater & Incremental Translation Sync**: Automatically checks `dev-tools` for new `PvzFusionLocalizer.exe` builds (**Update & Restart**) and checks `main` for new translation commits (downloading only changed files via Git delta pull or GitHub Compare API, with 3-way JSON merge & an interactive **Merge Conflict Resolver**).
- **Optional Repository Setup & Developer Debug Mode**: Clone the repo (or your fork with automatic `upstream`), download a standalone ZIP pack without Git, or launch with `--debug` (or Settings toggle) for local build diagnostics and conflict testing.
- **Configurable Pull Request Workflow**: Moved **Configure & Submit PR...** to **Locales (`Ctrl+5`)** with scope filters and per-file checkboxes.
- **In-Game Almanac Card & `<align=...>` Rich-Text Preview**: Plant (wooden brown frame, yellow `{Name}({ID})`) and Zombie (stone frame, green `{Name}({ID})`) parchment previews, plus full `<align=left|center|right|justify>` rendering.
- **UI & Workflow Upgrades**: Syntax-colored `<color=...>` / tag-pair letters and yellow wavy warning underlines in the inspector, VS Code-style HSV+Alpha Color Picker (`Ctrl+Click` or button) with `Ctrl+Z` undo, Zen Mode **Sync Scroll**, grouped toolbar (`⋯` overflow), `?` Keyboard Shortcuts overlay, completed-table checkmarks, and a dedicated **Help (`Ctrl+6`)** tab linked to GitHub issue forms.
- **RTL, Editor & Build Fixes**: Fixed Persian/Arabic RTL shaping to keep base Unicode isolated forms (`U+0600..U+06FF`), preserve `<align=...>` at line start, and split multi-line `<size=...>` boundaries; fixed tag autocomplete (`Enter`/`Tab`/click) and `>` auto-close to edit only the active `TextBox` with `Ctrl+Z` undo support; made separate artifact copying in `scripts/build_pc.py` opt-in (`--copy-artifacts`) and removed redundant `--variant` from Localizer/build calls.

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.18 MB | `96c782e4d54e2b851c80026e0f831f799af32a497b42a04e785dbf09c645cb37` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.34 MB | `31dd6306f9c90210d945eb9b823b735426bd501a5793b4f82055a729faa28bda` |
