# PvZ: Fusion — Dev Tools (PvZ Fusion Localizer v2.0)

Standalone Windows (`.NET 10` WPF) localization workbench and built-in stdio MCP server (`--mcp`) for *Plants vs. Zombies: Fusion* translation packs.

- **`PvzFusionLocalizer-v2.0-win-x64-standalone.zip`** *(Recommended)* — Self-contained single-file build (no .NET installation required).
- **`PvzFusionLocalizer-v2.0-win-x64-net10.zip`** — Lightweight build (requires [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)).

📖 **Setup Guide, MCP Config & Shortcuts**: [docs/LOCALIZER.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/docs/LOCALIZER.md)  
🤝 **Contributor & PR Guide**: [CONTRIBUTING.md](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/blob/main/CONTRIBUTING.md)

---

## ✨ What's New
- **Built-In App Self-Updater & Incremental Translation Sync**: Automatically checks `dev-tools` for new `PvzFusionLocalizer.exe` builds (**Update & Restart**) and checks `main` for new translation commits (downloading only changed files via Git delta pull or GitHub Compare API).
- **Optional Repository Setup Wizard**: Clone the repo (or your fork with automatic `upstream`), download a standalone ZIP pack without Git, open an existing folder, or optionally initialize Python `.venv` and PC game directory.
- **In-Game Almanac Card & `<align=...>` Rich-Text Preview**: Plant (wooden brown frame, yellow `{Name}({ID})`) and Zombie (stone frame, green `{Name}({ID})`) parchment previews, plus full `<align=left|center|right|justify>` rendering.
- **UI & Workflow Upgrades**: Collapsible icon-only workspace sidebar (`«` / `»`), color-graded progress bars (`Red -> Amber -> Green`), table group hover hints, **Textures** scroll-to-zoom, and a dedicated **Help (`Ctrl+6`)** tab linked to GitHub issue forms for untranslated text and feedback.

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.13 MB (58,860,167 bytes) | `594833ecef772c659f40d560302d36dd4a761567e9780a361cdeec7d4a1756ef` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.31 MB (322,215 bytes) | `bac78cb2d342fe1cfe8bf8ceb55084b9c8a772dbe372831092142a1c1710d7a2` |
