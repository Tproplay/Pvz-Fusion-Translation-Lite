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

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.18 MB | `7c2d543d912d63f5ba8b4e1350d7bfb503ae87ba32ab0cdbf37c3317d725f76c` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.34 MB | `1cd5e06fea92a7195afaba5d8f3b9c032f82220d7ebbde3c54a0f60c3917ae6b` |
