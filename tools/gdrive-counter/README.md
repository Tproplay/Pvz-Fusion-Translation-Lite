# Google Drive Download Click Counter (Cloudflare Worker)

Redirects short slugs (e.g. `/v4.2-pc-lite`) to Google Drive while counting clicks in Cloudflare KV and exposing `/stats` for `scripts/sync_download_stats.py`.

## Setup

1. **Authenticate Wrangler** (from `tools/gdrive-counter/`):
   ```powershell
   npx wrangler login
   ```
2. **Create the KV namespace**:
   ```powershell
   npx wrangler kv namespace create CLICKS
   ```
   Copy the returned `id` into `wrangler.toml` replacing `REPLACE_WITH_YOUR_KV_NAMESPACE_ID`.
3. **Deploy the Worker**:
   ```powershell
   npx wrangler deploy
   ```
   Note the deployed URL (e.g. `https://pvz-fusion-gdrive-counter.<you>.workers.dev`).
4. **Connect to GitHub Actions**:
   Add a repository variable named `GDRIVE_STATS_URL` set to:
   ```text
   https://pvz-fusion-gdrive-counter.<you>.workers.dev/stats
   ```
   Both `.github/workflows/sync-downloads.yml` and `.github/workflows/build-release.yml` will automatically read it.
5. **Update Google Drive mirror links** in `README.md` to point to:
   - `https://<worker-url>/v4.2-pc-lite`
   - `https://<worker-url>/v4.2-pc-enhanced`
   - `https://<worker-url>/v4.2-android-lite`
   - `https://<worker-url>/v4.2-android-enhanced`
   - `https://<worker-url>/v4.2-converter`
   - `https://<worker-url>/v4.2-folder`
   - `https://<worker-url>/releases-folder`

## Notes
- Bots, link-preview crawlers, and browser prefetches are excluded from click counts.
- KV writes run via `ctx.waitUntil(...)`, so redirects happen immediately with zero extra latency.
- `scripts/sync_download_stats.py` preserves `max(existing, remote)` so counts never go backwards.
