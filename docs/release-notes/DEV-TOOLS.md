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
- **UI & Workflow Upgrades**: Collapsible icon-only workspace sidebar (`«` / `»`), color-graded progress bars (`Red -> Amber -> Green`), table group hover hints, **Textures** scroll-to-zoom, and a dedicated **Help (`Ctrl+6`)** tab linked to GitHub issue forms for untranslated text and feedback.

---

## 🔐 Verification Checksums (SHA-256)

| File | Size | SHA-256 |
|---|---|---|
| `PvzFusionLocalizer-v2.0-win-x64-standalone.zip` | 56.15 MB (58,876,091 bytes) | `840c2dc27863118d300b033fc1d91ca0682979a85e6443109f75a4826e8d6bf` |
| `PvzFusionLocalizer-v2.0-win-x64-net10.zip` | 0.32 MB (340,536 bytes) | `dfe182c2edface471297a15323556afc5354890a450ab866a567eec60dd040f0` |
