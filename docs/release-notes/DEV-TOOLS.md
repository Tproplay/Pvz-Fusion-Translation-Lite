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
- **RTL, Editor & Build Fixes**: Fixed Persian/Arabic RTL shaping to keep base Unicode isolated forms (`U+0600..U+06FF`), preserve `<align=...>` at line start, and split multi-line `<size=...>` boundaries; fixed tag autocomplete (`Enter`/`Tab`/click) and `>` auto-close to edit only the active `TextBox` with `Ctrl+Z` undo support; made separate artifact copying in `scripts/build_pc.py` opt-in (`--copy-artifacts`), removed redundant `--variant` from Localizer/build calls, and aligned flat vs categorized `Strings/` path resolution between `PvzFusionLocalizer` and the Python build scripts.
- **Workbench UI/UX Polish & Editor Fixes**: Centralized semantic theme tokens (`BgBase`/`BgPanel`/`BgRowAlt`/`TextSecondary`/`Accent`/`Success`/`Warn`/`Danger`/`Info`/`BrandBrush`), fixed-dark Build Console (`ConsoleBg`/`ConsoleText`) with clickable log-level filter dots + batched 55k->50k cap, fixed-dark Rich-Text Preview with `<size=NNN%>` relative sizing, visible-char `LengthChip`, cross-editor per-entry `Ctrl+Z`/`Ctrl+Y` undo/redo, tag autocomplete prefix filtering, Zen Mode splitters & tag quick-fix, single-surface `ConfirmDialog` with owner scrim, collapsible Inspector reference strip, `40x40` async texture thumbnails, and cursor-anchored texture zoom.

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.19 MB | `b4a22cac854c1e94188bd5a9fda244a0290b816435089d9e36e3eca22c26f10f` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.36 MB | `552e577397e0f878efdc04c122e73ab83b42caffc4e4ad5bf4141b8af92d2284` |

### 🌐 Google Drive Mirror
- [PvZ Fusion Translation Releases Folder](https://pvz-fusion-gdrive-counter.gdrive-counter.workers.dev/releases-folder)
