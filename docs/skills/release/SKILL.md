---
name: release
description: Build, package, verify, and publish an official PC + Android release (all locales & variants) to GitHub and Google Drive.
---

# Release

1. **Validate**: Run `.\.venv\Scripts\python.exe scripts/tools/validate_localization.py` to confirm zero JSON/regex errors across all locales (`en`, `fa`, etc.).
2. **Base Game Check**: Ensure the clean base PC zip (`PC_PVZ-Fusion-4.2-Base.zip`) and base APK (`pvzrh4.2.apk`) are uploaded under `Base Game/<version>/` on Google Drive (`anyoneWithLink` reader access) and match `pc_drive_id` / `apk_drive_id` in `.github/workflows/build-release.yml`.
3. **Build & Publish via GitHub Actions** (PC & Android, Lite & Enhanced, `en` & `fa`):
   - Trigger `.github/workflows/build-release.yml` from GitHub Actions UI or CLI:
     `gh workflow run build-release.yml --ref main -f tag=<tag> -f locales=en,fa -f platforms=both -f variants=both -f prerelease=false -f upload_to_gdrive=true`
   - The parallel `locale × platform × variant` matrix builds all zips/APKs and uploads them automatically to:
     - **GitHub Releases** (`<tag>`)
     - **Google Drive** (`Pvz-Fusion-Translation-Releases/Version 4.2/<Language>/` via `RCLONE_GDRIVE_CONFIG`)
4. **Companion Tools** (when applicable):
   - **Level Converter** (every release): Run `scripts/tools/generate_eventnode_map.py`, then `scripts/package_converter.py` → `build/PvZ-Fusion-Custom-Level-Converter.zip`.
   - **Harmony Fix** (if applicable): Run `scripts/package_harmony_fix.py` → `build/BepInEx-Harmony-Fix-v4.2.zip`.
5. **Verify & Finalize**:
   - Confirm all GitHub Actions matrix jobs succeeded (`gh run view <run-id>`) and verify release assets on GitHub and Google Drive.
   - Update `docs/release-notes/`, commit, and push to `origin/main` (and update release notes via `scripts/publish_github_release.py` if needed).
