#!/usr/bin/env python3
"""Sync GitHub Release asset download counts into stats/downloads.json.

Preserves historical download counts even when release assets are overwritten
or deleted, by tracking each asset's GitHub asset ID alongside archived counts.
Also generates stats/badge.json for a Shields.io endpoint badge.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import urllib.error
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import configure_utf8_stdio  # noqa: E402

configure_utf8_stdio()

DEFAULT_OWNER = "Tproplay"
DEFAULT_REPO = "Pvz-Fusion-Translation-Lite"
REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_LEDGER_PATH = REPO_ROOT / "stats" / "downloads.json"
DEFAULT_BADGE_PATH = REPO_ROOT / "stats" / "badge.json"


def _optional_github_token() -> str | None:
    token = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if token:
        return token
    try:
        proc = subprocess.run(
            ["git", "credential", "fill"],
            input="protocol=https\nhost=github.com\n\n",
            capture_output=True,
            text=True,
            check=False,
        )
        data = dict(line.split("=", 1) for line in proc.stdout.strip().splitlines() if "=" in line)
        return data.get("password") or None
    except OSError:
        return None


def fetch_releases(owner: str, repo: str, token: str | None = None) -> list[dict]:
    """Fetch all GitHub Releases (paginated) for owner/repo."""
    releases: list[dict] = []
    page = 1
    while True:
        url = f"https://api.github.com/repos/{owner}/{repo}/releases?per_page=100&page={page}"
        headers = {
            "Accept": "application/vnd.github+json",
            "User-Agent": "PvZ-Fusion-Download-Tracker",
        }
        if token:
            headers["Authorization"] = f"Bearer {token}"
        req = urllib.request.Request(url, headers=headers, method="GET")
        with urllib.request.urlopen(req, timeout=30) as resp:
            batch = json.loads(resp.read().decode("utf-8"))
        if not batch:
            break
        releases.extend(batch)
        if len(batch) < 100:
            break
        page += 1
    return releases


def fetch_gdrive_stats(stats_url: str) -> dict:
    """Fetch click counts JSON from the Cloudflare Worker /stats endpoint."""
    headers = {
        "Accept": "application/json",
        "User-Agent": "PvZ-Fusion-Download-Tracker",
    }
    req = urllib.request.Request(stats_url, headers=headers, method="GET")
    with urllib.request.urlopen(req, timeout=20) as resp:
        return json.loads(resp.read().decode("utf-8"))


def format_compact_count(count: int) -> str:
    """Format download count compactly for Shields.io badge display."""
    if count >= 1_000_000:
        return f"{count / 1_000_000:.1f}M".replace(".0M", "M")
    if count >= 1_000:
        return f"{count / 1_000:.1f}k".replace(".0k", "k")
    return str(count)


def load_ledger(path: Path) -> dict:
    if path.exists():
        return json.loads(path.read_text(encoding="utf-8"))
    return {
        "schema_version": 1,
        "repo": f"{DEFAULT_OWNER}/{DEFAULT_REPO}",
        "github_downloads": 0,
        "gdrive_downloads": 0,
        "total_downloads": 0,
        "updated_at": "",
        "releases": {},
    }


def merge_releases_into_ledger(
    ledger: dict,
    releases: list[dict],
    repo_slug: str,
    gdrive_stats: dict | None = None,
) -> tuple[dict, bool]:
    """Merge live GitHub release asset counts into the ledger without losing overwritten counts.

    Returns (updated_ledger, counts_changed).
    """
    prev_releases: dict = ledger.get("releases", {})
    new_releases: dict = {}
    counts_changed = False

    seen_tags: set[str] = set()
    for rel in releases:
        tag = rel.get("tag_name") or f"id-{rel.get('id')}"
        seen_tags.add(tag)
        prev_rel = prev_releases.get(tag, {})
        prev_assets = prev_rel.get("assets", {})
        new_assets: dict = {}

        seen_asset_names: set[str] = set()
        for asset in rel.get("assets", []):
            name = asset["name"]
            seen_asset_names.add(name)
            live_id = asset["id"]
            live_count = int(asset.get("download_count", 0))

            prev_entry = prev_assets.get(name)
            if prev_entry is None:
                archived = 0
                current_id = live_id
                current_count = live_count
                counts_changed = True
            else:
                archived = int(prev_entry.get("archived_downloads", 0))
                prev_id = prev_entry.get("current_asset_id")
                prev_count = int(prev_entry.get("current_downloads", 0))

                if prev_id == live_id:
                    current_id = live_id
                    current_count = max(prev_count, live_count)
                    if current_count != prev_count:
                        counts_changed = True
                elif prev_id is None:
                    current_id = live_id
                    current_count = live_count
                    counts_changed = True
                else:
                    # Asset was overwritten/replaced since last snapshot: archive previous count.
                    archived += prev_count
                    current_id = live_id
                    current_count = live_count
                    counts_changed = True

            new_assets[name] = {
                "current_asset_id": current_id,
                "current_downloads": current_count,
                "archived_downloads": archived,
                "total_downloads": archived + current_count,
            }

        # Preserve assets that were deleted from this release.
        for name, prev_entry in prev_assets.items():
            if name in seen_asset_names:
                continue
            archived = int(prev_entry.get("archived_downloads", 0)) + int(
                prev_entry.get("current_downloads", 0)
            )
            if prev_entry.get("current_asset_id") is not None or int(prev_entry.get("current_downloads", 0)) != 0:
                counts_changed = True
            new_assets[name] = {
                "current_asset_id": None,
                "current_downloads": 0,
                "archived_downloads": archived,
                "total_downloads": archived,
            }

        rel_total = sum(a["total_downloads"] for a in new_assets.values())
        new_releases[tag] = {
            "total_downloads": rel_total,
            "assets": dict(sorted(new_assets.items())),
        }

    # Preserve releases that were deleted from GitHub entirely.
    for tag, prev_rel in prev_releases.items():
        if tag in seen_tags:
            continue
        archived_assets: dict = {}
        for name, prev_entry in prev_rel.get("assets", {}).items():
            archived = int(prev_entry.get("archived_downloads", 0)) + int(
                prev_entry.get("current_downloads", 0)
            )
            if prev_entry.get("current_asset_id") is not None or int(prev_entry.get("current_downloads", 0)) != 0:
                counts_changed = True
            archived_assets[name] = {
                "current_asset_id": None,
                "current_downloads": 0,
                "archived_downloads": archived,
                "total_downloads": archived,
            }
        new_releases[tag] = {
            "total_downloads": sum(a["total_downloads"] for a in archived_assets.values()),
            "assets": dict(sorted(archived_assets.items())),
        }

    prev_gdrive_downloads = max(0, int(ledger.get("gdrive_downloads", 0)))
    gdrive_downloads = prev_gdrive_downloads
    prev_gdrive_links = ledger.get("gdrive_links") if isinstance(ledger.get("gdrive_links"), dict) else {}
    gdrive_links: dict[str, int] = dict(prev_gdrive_links)

    if gdrive_stats is not None:
        remote_links = gdrive_stats.get("links")
        if isinstance(remote_links, dict):
            for slug, raw_val in remote_links.items():
                val = max(0, int(raw_val))
                prev_val = max(0, int(gdrive_links.get(slug, 0)))
                if val > prev_val:
                    gdrive_links[slug] = val
                    counts_changed = True
                elif slug not in gdrive_links:
                    gdrive_links[slug] = prev_val
        remote_total = max(0, int(gdrive_stats.get("total_clicks", 0)))
        gdrive_downloads = max(prev_gdrive_downloads, remote_total, sum(gdrive_links.values()))
        if gdrive_downloads != prev_gdrive_downloads:
            counts_changed = True

    github_total = sum(r["total_downloads"] for r in new_releases.values())
    grand_total = github_total + gdrive_downloads
    if (
        "github_downloads" not in ledger
        or "gdrive_downloads" not in ledger
        or github_total != int(ledger.get("github_downloads", 0))
        or grand_total != int(ledger.get("total_downloads", 0))
    ):
        counts_changed = True

    updated_at = (
        datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        if counts_changed or not ledger.get("updated_at")
        else ledger["updated_at"]
    )

    updated = {
        "schema_version": 1,
        "repo": repo_slug,
        "github_downloads": github_total,
        "gdrive_downloads": gdrive_downloads,
        "total_downloads": grand_total,
        "updated_at": updated_at,
        "releases": dict(sorted(new_releases.items())),
    }
    if gdrive_links:
        updated["gdrive_links"] = dict(sorted(gdrive_links.items()))
    return updated, counts_changed


def build_badge_payload(total_downloads: int) -> dict:
    return {
        "schemaVersion": 1,
        "label": "Total Downloads",
        "message": format_compact_count(total_downloads),
        "color": "brightgreen",
    }


def sync_download_stats(
    owner: str = DEFAULT_OWNER,
    repo: str = DEFAULT_REPO,
    ledger_path: Path = DEFAULT_LEDGER_PATH,
    badge_path: Path = DEFAULT_BADGE_PATH,
    token: str | None = None,
    gdrive_stats_url: str | None = None,
) -> tuple[dict, bool]:
    """Fetch releases (and optional GDrive worker stats), update ledger + badge JSONs if changed."""
    auth_token = token or _optional_github_token()
    releases = fetch_releases(owner, repo, auth_token)
    stats_url = (gdrive_stats_url or os.environ.get("GDRIVE_STATS_URL") or "").strip() or None
    gdrive_stats: dict | None = None
    if stats_url:
        try:
            gdrive_stats = fetch_gdrive_stats(stats_url)
        except Exception as exc:
            print(f"Warning: failed to fetch GDrive stats from {stats_url}: {exc}", file=sys.stderr)
    ledger = load_ledger(ledger_path)
    updated, changed = merge_releases_into_ledger(ledger, releases, f"{owner}/{repo}", gdrive_stats=gdrive_stats)

    if changed or not ledger_path.exists() or not badge_path.exists():
        ledger_path.parent.mkdir(parents=True, exist_ok=True)
        ledger_path.write_text(
            json.dumps(updated, indent=2, ensure_ascii=False) + "\n",
            encoding="utf-8",
            newline="\n",
        )
        badge_path.parent.mkdir(parents=True, exist_ok=True)
        badge_path.write_text(
            json.dumps(build_badge_payload(updated["total_downloads"]), indent=2) + "\n",
            encoding="utf-8",
            newline="\n",
        )
        changed = True

    return updated, changed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--owner", default=DEFAULT_OWNER, help="GitHub repo owner")
    parser.add_argument("--repo", default=DEFAULT_REPO, help="GitHub repo name")
    parser.add_argument("--ledger", type=Path, default=DEFAULT_LEDGER_PATH, help="Path to downloads.json")
    parser.add_argument("--badge", type=Path, default=DEFAULT_BADGE_PATH, help="Path to badge.json")
    parser.add_argument(
        "--gdrive-stats-url",
        default=os.environ.get("GDRIVE_STATS_URL", "").strip() or None,
        help="Optional Cloudflare Worker /stats URL for Google Drive click counts",
    )
    args = parser.parse_args()

    try:
        updated, changed = sync_download_stats(
            owner=args.owner,
            repo=args.repo,
            ledger_path=args.ledger,
            badge_path=args.badge,
            gdrive_stats_url=args.gdrive_stats_url,
        )
    except urllib.error.HTTPError as exc:
        print(f"GitHub API error ({exc.code}): {exc.reason}", file=sys.stderr)
        return 1
    except Exception as exc:
        print(f"Failed to sync download stats: {exc}", file=sys.stderr)
        return 1

    status = "updated" if changed else "unchanged"
    print(
        f"Download stats {status}: {updated['total_downloads']:,} total "
        f"(GitHub: {updated['github_downloads']:,}, GDrive: {updated['gdrive_downloads']:,}) "
        f"across {len(updated['releases'])} release(s)."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
