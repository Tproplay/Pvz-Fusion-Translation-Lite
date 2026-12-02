# PvZ: Fusion — Dev Tools (PvZ Fusion Localizer v2.0)

Standalone Windows (`.NET 10` WPF) localization workbench and built-in stdio MCP server (`--mcp`) for *Plants vs. Zombies: Fusion* translation packs.

- **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** *(Recommended)* — Self-contained single-file build (no .NET installation required).
- **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** — Lightweight build (requires [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)).

📖 **Setup Guide, MCP Config & Shortcuts**: [docs/LOCALIZER.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/docs/LOCALIZER.md)  
🤝 **Contributor & PR Guide**: [CONTRIBUTING.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/CONTRIBUTING.md)

---

## ✨ What's New
- **GitHub Translation Update Checker & Downloader**: Automatically checks `main` for new translation commits on startup (or on-demand via **Check Updates** / **Download Updates**) with Git auto-stash/merge and non-Git ZIP snapshot sync.
- **Optional Repository Setup Wizard**: Clone the repo (or your fork with automatic `upstream`), download a standalone ZIP pack without Git, open an existing folder, or optionally initialize Python `.venv` and PC game directory.
- **In-Game Almanac Card & `<align=...>` Rich-Text Preview**: Plant (wooden brown frame, yellow `{Name}({ID})`) and Zombie (stone frame, green `{Name}({ID})`) parchment previews, plus full `<align=left|center|right|justify>` rendering.
- **UI & Workflow Upgrades**: Collapsible icon-only workspace sidebar (`«` / `»`), color-graded progress bars (`Red -> Amber -> Green`), table group hover hints, **Textures** scroll-to-zoom, and a dedicated **Help (`Ctrl+6`)** tab linked to GitHub issue forms for untranslated text and feedback.

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.13 MB (58,851,451 bytes) | `e0857840003312263c6e85409ef874aef71baf852e1a8deb9392fcad18ed15f3` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.30 MB (314,007 bytes) | `f5ad6fc055842d6e12aed0efe03cff1a19fd8b84524e880e1e11e7021960e65c` |
