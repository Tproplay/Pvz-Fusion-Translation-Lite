using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PvzFusionLocalizer.Services;

public sealed record AppUpdateStatus(
    bool Checked,
    bool UpdateAvailable,
    bool IsSourceDevBuild,
    string PackageVariant,
    string AssetName,
    string DownloadUrl,
    string RemoteDigest,
    DateTimeOffset? RemoteUpdatedAt,
    long SizeBytes,
    string Summary,
    string? ErrorMessage);

public sealed class AppUpdaterService
{
    private const string ReleaseApiUrl =
        "https://api.github.com/repos/Tproplay/Pvz-Fusion-Translation-Lite/releases/tags/dev-tools";
    private const string AppManifestFileName = ".pvz-localizer-app.json";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PvzFusionLocalizer", "2.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static (string AppDir, string ExePath, string Variant, bool IsSourceDevBuild) DetectInstallInfo()
    {
        var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PvzFusionLocalizer.exe");
        var appDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        bool isNet10 = File.Exists(Path.Combine(appDir, "PvzFusionLocalizer.deps.json")) ||
                       File.Exists(Path.Combine(appDir, "PvzFusionLocalizer.runtimeconfig.json"));
        var variant = isNet10 ? "net10" : "standalone";
        bool isSourceDev = appDir.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        return (appDir, exePath, variant, isSourceDev);
    }

    public async Task<AppUpdateStatus> CheckForAppUpdateAsync(CancellationToken ct = default)
    {
        var (appDir, exePath, variant, isSourceDev) = DetectInstallInfo();
        var expectedAssetName = variant == "net10"
            ? "PvzFusionLocalizer-v2.0-win-x64-net10.zip"
            : "PvzFusionLocalizer-v2.0-win-x64-standalone.zip";

        if (isSourceDev)
        {
            return new AppUpdateStatus(false, false, true, variant, expectedAssetName, string.Empty, string.Empty,
                null, 0, "Running from source build directory (self-update disabled).", null);
        }

        try
        {
            using var resp = await Http.GetAsync(ReleaseApiUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AppUpdateStatus(false, false, false, variant, expectedAssetName, string.Empty, string.Empty,
                    null, 0, "Could not check GitHub for Localizer updates.",
                    $"GitHub API returned {(int)resp.StatusCode} ({resp.ReasonPhrase}).");
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            {
                return new AppUpdateStatus(false, false, false, variant, expectedAssetName, string.Empty, string.Empty,
                    null, 0, "Release metadata had no assets.", "No assets found in dev-tools release.");
            }

            JsonElement? matched = null;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nProp) ? nProp.GetString() : null;
                if (string.Equals(name, expectedAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    matched = asset;
                    break;
                }
            }

            if (matched == null)
            {
                return new AppUpdateStatus(false, false, false, variant, expectedAssetName, string.Empty, string.Empty,
                    null, 0, $"Asset {expectedAssetName} not found in release.", "Matching package asset not found.");
            }

            var el = matched.Value;
            var downloadUrl = el.TryGetProperty("browser_download_url", out var uProp) ? uProp.GetString() ?? string.Empty : string.Empty;
            var remoteDigest = el.TryGetProperty("digest", out var dProp) ? dProp.GetString() ?? string.Empty : string.Empty;
            long sizeBytes = el.TryGetProperty("size", out var sProp) && sProp.TryGetInt64(out long sz) ? sz : 0;
            DateTimeOffset? remoteUpdated = null;
            if (el.TryGetProperty("updated_at", out var tProp) && DateTimeOffset.TryParse(tProp.GetString(), out var parsed))
            {
                remoteUpdated = parsed;
            }

            var (localDigest, localBuiltUtc) = ReadLocalManifest(appDir, exePath);
            bool updateAvailable;
            if (!string.IsNullOrEmpty(localDigest) && !string.IsNullOrEmpty(remoteDigest))
            {
                updateAvailable = !string.Equals(localDigest, remoteDigest, StringComparison.OrdinalIgnoreCase);
            }
            else if (remoteUpdated.HasValue)
            {
                // Allow a 10-minute window between local build/publish and GitHub upload
                updateAvailable = remoteUpdated.Value > localBuiltUtc.AddMinutes(10);
            }
            else
            {
                updateAvailable = false;
            }

            var sizeMb = sizeBytes > 0 ? $"{sizeBytes / (1024.0 * 1024.0):0.0} MB" : "";
            var dateStr = remoteUpdated.HasValue ? remoteUpdated.Value.LocalDateTime.ToString("MMM d, HH:mm") : "latest";
            var summary = updateAvailable
                ? $"New PvZ Fusion Localizer update available ({variant}, {sizeMb}, {dateStr})."
                : $"PvZ Fusion Localizer is up to date ({variant}, {dateStr}).";

            return new AppUpdateStatus(true, updateAvailable, false, variant, expectedAssetName,
                downloadUrl, remoteDigest, remoteUpdated, sizeBytes, summary, null);
        }
        catch (Exception ex)
        {
            return new AppUpdateStatus(false, false, false, variant, expectedAssetName, string.Empty, string.Empty,
                null, 0, "Could not check for Localizer app updates.", ex.Message);
        }
    }

    public async Task<RepoSyncResult> DownloadAndScheduleSelfUpdateAsync(
        AppUpdateStatus status,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(status.DownloadUrl))
        {
            return new RepoSyncResult(false, "Missing download URL for Localizer update.");
        }

        var (appDir, exePath, _, isSourceDev) = DetectInstallInfo();
        if (isSourceDev)
        {
            return new RepoSyncResult(false, "Cannot self-update while running from a source build bin/ folder.");
        }

        var stageId = Guid.NewGuid().ToString("N");
        var tempZip = Path.Combine(Path.GetTempPath(), $"pvz_localizer_app_{stageId}.zip");
        var tempExtract = Path.Combine(Path.GetTempPath(), $"pvz_localizer_app_{stageId}");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"pvz_localizer_apply_{stageId}.ps1");

        try
        {
            onProgress?.Invoke($"Downloading {status.AssetName}...");
            using (var resp = await Http.GetAsync(status.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    return new RepoSyncResult(false, $"Download failed: HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}).");
                }

                await using var netStream = await resp.Content.ReadAsStreamAsync();
                await using var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read));
                    totalRead += read;
                    if (totalRead % (512 * 1024) < 81920)
                    {
                        if (status.SizeBytes > 0)
                        {
                            var pct = Math.Clamp((int)(totalRead * 100 / status.SizeBytes), 0, 100);
                            onProgress?.Invoke($"Downloading {status.AssetName}... {pct}% ({totalRead / (1024.0 * 1024.0):0.0} MB)");
                        }
                        else
                        {
                            onProgress?.Invoke($"Downloading {status.AssetName}... ({totalRead / (1024.0 * 1024.0):0.0} MB)");
                        }
                    }
                }
            }

            onProgress?.Invoke("Extracting update package...");
            ZipFile.ExtractToDirectory(tempZip, tempExtract, overwriteFiles: true);

            var extractedExe = Path.Combine(tempExtract, "PvzFusionLocalizer.exe");
            if (!File.Exists(extractedExe))
            {
                return new RepoSyncResult(false, "Update package did not contain PvzFusionLocalizer.exe.");
            }

            WriteLocalManifest(tempExtract, status.PackageVariant, status.RemoteDigest, status.RemoteUpdatedAt);

            int pid = Environment.ProcessId;
            var psScript = $@"
$ErrorActionPreference = 'SilentlyContinue'
$pidToWait = {pid}
for ($i = 0; $i -lt 60; $i++) {{
    if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 300
Copy-Item -Path '{tempExtract.Replace("'", "''")}\*' -Destination '{appDir.Replace("'", "''")}' -Recurse -Force
Start-Process -FilePath '{exePath.Replace("'", "''")}'
Remove-Item -LiteralPath '{tempZip.Replace("'", "''")}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{tempExtract.Replace("'", "''")}' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{scriptPath.Replace("'", "''")}' -Force -ErrorAction SilentlyContinue
";
            await File.WriteAllTextAsync(scriptPath, psScript, new UTF8Encoding(false));

            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);

            return new RepoSyncResult(true, "Update downloaded! PvZ Fusion Localizer will now restart to apply the update.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, recursive: true); } catch { }
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
            return new RepoSyncResult(false, $"Self-update failed: {ex.Message}");
        }
    }

    private static (string Digest, DateTimeOffset BuiltAtUtc) ReadLocalManifest(string appDir, string exePath)
    {
        var manifestPath = Path.Combine(appDir, AppManifestFileName);
        if (File.Exists(manifestPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                var root = doc.RootElement;
                var digest = root.TryGetProperty("asset_digest", out var dProp) ? dProp.GetString() ?? string.Empty : string.Empty;
                if (root.TryGetProperty("built_at_utc", out var bProp) && DateTimeOffset.TryParse(bProp.GetString(), out var built))
                {
                    return (digest, built);
                }
                if (root.TryGetProperty("updated_at_utc", out var uProp) && DateTimeOffset.TryParse(uProp.GetString(), out var updated))
                {
                    return (digest, updated);
                }
                return (digest, new DateTimeOffset(File.GetLastWriteTimeUtc(exePath), TimeSpan.Zero));
            }
            catch
            {
            }
        }
        return (string.Empty, new DateTimeOffset(File.GetLastWriteTimeUtc(exePath), TimeSpan.Zero));
    }

    private static void WriteLocalManifest(string targetDir, string variant, string digest, DateTimeOffset? updatedAt)
    {
        try
        {
            var payload = new
            {
                package_variant = variant,
                asset_digest = digest,
                updated_at_utc = (updatedAt ?? DateTimeOffset.UtcNow).ToString("O"),
                built_at_utc = DateTimeOffset.UtcNow.ToString("O")
            };
            File.WriteAllText(
                Path.Combine(targetDir, AppManifestFileName),
                JsonSerializer.Serialize(payload, JsonOptions),
                new UTF8Encoding(false));
        }
        catch
        {
        }
    }
}
