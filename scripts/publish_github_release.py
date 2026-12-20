#!/usr/bin/env python3
"""Publish PvZ Fusion 4.2 English Release to GitHub.

Creates or updates the GitHub release for tag v4.2 and uploads:
1. PvZ-Fusion-4.2-English-PC.zip
2. PvZ-Fusion-4.2-English-Android.apk
3. BepInEx-Harmony-Fix-v4.2.zip
4. PvZ-Fusion-Custom-Level-Converter.zip
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

if str(Path(__file__).resolve().parent) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from lib.common import DEFAULT_GAME_VERSION, configure_utf8_stdio, version_to_slug  # noqa: E402
from sync_download_stats import sync_download_stats  # noqa: E402

configure_utf8_stdio()


def get_github_token() -> str:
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
        if data.get("password"):
            return data["password"]
    except OSError as exc:
        print(f"Warning: git credential fill failed: {exc}", file=sys.stderr)

    raise RuntimeError("Could not obtain GitHub token. Set GITHUB_TOKEN environment variable.")


def api_request(
    url: str,
    token: str,
    method: str = "GET",
    data: dict | None = None,
) -> dict:
    headers = {
        "Authorization": f"Bearer {token}",
        "Accept": "application/vnd.github+json",
        "User-Agent": "PvZ-Fusion-Release-Builder",
    }
    payload = None
    if data is not None:
        payload = json.dumps(data).encode("utf-8")
        headers["Content-Type"] = "application/json"

    req = urllib.request.Request(url, data=payload, headers=headers, method=method)
    with urllib.request.urlopen(req) as resp:
        if resp.status == 204:
            return {}
        return json.loads(resp.read().decode("utf-8"))


def upload_asset_with_curl(
    upload_url_base: str,
    token: str,
    file_path: Path,
    asset_name: str,
) -> None:
    curl_bin = shutil.which("curl.exe") or shutil.which("curl") or "curl"
    encoded_name = urllib.parse.quote(asset_name)
    target_url = f"{upload_url_base}?name={encoded_name}"
    size_mb = file_path.stat().st_size / (1024 * 1024)
    print(f"\n--> Uploading {asset_name} ({size_mb:.2f} MB) via {curl_bin}...")

    cmd = [
        curl_bin,
        "-L",
        "--fail",
        "-X", "POST",
        "-H", f"Authorization: Bearer {token}",
        "-H", "Content-Type: application/octet-stream",
        "-H", "Accept: application/vnd.github+json",
        "--upload-file", str(file_path),
        "--progress-bar",
        target_url,
    ]
    res = subprocess.run(cmd)
    if res.returncode != 0:
        raise RuntimeError(f"curl upload failed with code {res.returncode}")
    print(f"\nUploaded {asset_name} successfully.")


def build_compact_release_body(owner: str, repo: str, notes_file: Path) -> str:
    """Build a compact GitHub Release body: link to full notes + Downloads section."""
    full_text = notes_file.read_text(encoding="utf-8")
    repo_root = Path(__file__).resolve().parent.parent
    try:
        rel_path = notes_file.resolve().relative_to(repo_root).as_posix()
    except ValueError:
        return full_text

    notes_url = f"https://github.com/{owner}/{repo}/blob/main/{rel_path}"
    match = re.search(r"(?m)^## .*Downloads.*$", full_text)
    if not match:
        return f"📖 **Full Release Notes**: [{rel_path}]({notes_url})\n"

    downloads_section = full_text[match.start():].strip()
    return f"📖 **Full Release Notes**: [{rel_path}]({notes_url})\n\n{downloads_section}\n"


def publish_release(
    owner: str = "Tproplay",
    repo: str = "Pvz-Fusion-Translation-Lite",
    tag: str = f"v{DEFAULT_GAME_VERSION}",
    name: str = f"PvZ: Fusion v{DEFAULT_GAME_VERSION} — English Release (PC & Android)",
    notes_file: Path | None = None,
    pc_zip: Path | None = None,
    android_apk: Path | None = None,
    harmony_fix_zip: Path | None = None,
    converter_zip: Path | None = None,
) -> int:
    token = get_github_token()

    if notes_file and notes_file.exists():
        body = build_compact_release_body(owner, repo, notes_file)
    else:
        body = f"# PvZ Fusion {tag} English Release\n\nDual-platform release for Windows PC and Android."

    repo_url = f"https://api.github.com/repos/{owner}/{repo}"

    print(f"Checking existing release for tag {tag} in {owner}/{repo}...")
    release_info = None
    try:
        release_info = api_request(f"{repo_url}/releases/tags/{tag}", token)
        print(f"Found existing release: ID {release_info['id']} ({release_info['html_url']})")
    except urllib.error.HTTPError as exc:
        if exc.code == 404:
            print(f"No release found for {tag}. Creating new release...")
        else:
            raise

    if release_info is None:
        create_data = {
            "tag_name": tag,
            "target_commitish": "main",
            "name": name,
            "body": body,
            "draft": False,
            "prerelease": False,
        }
        release_info = api_request(f"{repo_url}/releases", token, method="POST", data=create_data)
        print(f"Created release: ID {release_info['id']} ({release_info['html_url']})")
    else:
        update_data = {"name": name, "body": body}
        release_info = api_request(
            f"{repo_url}/releases/{release_info['id']}",
            token,
            method="PATCH",
            data=update_data,
        )
        print(f"Updated release metadata for ID {release_info['id']}")

    upload_url_base = release_info["upload_url"].split("{")[0]
    existing_assets = {a["name"]: a["id"] for a in release_info.get("assets", [])}

    assets_to_upload = [
        (p, p.name)
        for p in (pc_zip, android_apk, harmony_fix_zip, converter_zip)
        if p and p.exists()
    ]

    if existing_assets and assets_to_upload:
        try:
            updated, changed = sync_download_stats(owner=owner, repo=repo, token=token)
            state = "updated" if changed else "unchanged"
            print(f"Pre-upload download stats snapshot {state}: {updated['total_downloads']:,} total.")
        except Exception as exc:
            print(f"Warning: pre-upload download stats snapshot failed: {exc}", file=sys.stderr)

    for path, asset_name in assets_to_upload:
        if asset_name in existing_assets:
            asset_id = existing_assets[asset_name]
            print(f"Deleting existing asset {asset_name} (ID: {asset_id})...")
            api_request(f"{repo_url}/releases/assets/{asset_id}", token, method="DELETE")
        upload_asset_with_curl(upload_url_base, token, path, asset_name)

    final_info = api_request(f"{repo_url}/releases/{release_info['id']}", token)
    print("\n" + "=" * 70)
    print("RELEASE PUBLISHED SUCCESSFULLY!")
    print(f"Release URL: {final_info['html_url']}")
    print("Assets:")
    for asset in final_info.get("assets", []):
        size_mb = asset["size"] / (1024 * 1024)
        print(f"  - {asset['name']} ({size_mb:.2f} MB): {asset['browser_download_url']}")
    print("=" * 70)
    return 0


def main() -> int:
    ver = DEFAULT_GAME_VERSION
    slug = version_to_slug(ver)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--owner", default="Tproplay", help="GitHub repo owner")
    parser.add_argument("--repo", default="Pvz-Fusion-Translation-Lite", help="GitHub repo name")
    parser.add_argument("--tag", default=f"v{ver}", help="Git tag name")
    parser.add_argument(
        "--name",
        default=f"PvZ: Fusion v{ver} — English Release (PC & Android)",
        help="Release title",
    )
    parser.add_argument(
        "--notes",
        type=Path,
        default=Path("docs/release-notes/NEXT-RELEASE.md"),
        help="Path to release notes",
    )
    parser.add_argument(
        "--pc-zip",
        type=Path,
        default=Path(f"build/PvZ-Fusion-{ver}-English-PC.zip"),
        help="Path to PC zip asset",
    )
    parser.add_argument(
        "--android-apk",
        type=Path,
        default=Path(f"build/android-{slug}/PvZ-Fusion-{ver}-English-Android.apk"),
        help="Path to Android APK asset",
    )
    parser.add_argument(
        "--harmony-fix-zip",
        type=Path,
        default=Path(f"build/BepInEx-Harmony-Fix-v{ver}.zip"),
        help="Path to BepInEx Harmony Fix zip asset",
    )
    parser.add_argument(
        "--converter-zip",
        type=Path,
        default=Path("build/PvZ-Fusion-Custom-Level-Converter.zip"),
        help="Path to Custom Level Converter zip asset",
    )

    args = parser.parse_args()
    try:
        return publish_release(
            owner=args.owner,
            repo=args.repo,
            tag=args.tag,
            name=args.name,
            notes_file=args.notes,
            pc_zip=args.pc_zip,
            android_apk=args.android_apk,
            harmony_fix_zip=args.harmony_fix_zip,
            converter_zip=args.converter_zip,
        )
    except Exception as exc:
        print(f"Failed to publish release: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
