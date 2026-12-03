using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TheNetGuy.Core.Services;

public sealed class UpdateCheckResult
{
    public bool IsSuccess { get; set; }
    public bool IsUpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = string.Empty;
    public string TagName { get; set; } = string.Empty;
    public string ReleaseName { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string? ChecksumsUrl { get; set; }
    public string? ExpectedSha256 { get; set; }
    public long AssetSizeBytes { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string? Error { get; set; }
}

public sealed record UpdateDownloadProgress(long BytesDownloaded, long TotalBytes, double Percent);

public sealed class AutoUpdateService
{
    public const string DefaultOwner = "pimentelleo";
    public const string DefaultRepo = "thenetguy";
    public const string AssetFileName = "TheNetGuy-win-x64.exe";
    public const string ChecksumsFileName = "SHA256SUMS.txt";

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly string _owner;
    private readonly string _repo;
    private readonly string _updatesDirectory;

    public AutoUpdateService(string? updatesDirectory = null, string owner = DefaultOwner, string repo = DefaultRepo)
    {
        _owner = owner;
        _repo = repo;
        _updatesDirectory = updatesDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TheNetGuy", "updates");
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TheNetGuy/{GetCurrentVersionString()} (+https://github.com/{DefaultOwner}/{DefaultRepo})");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion(Assembly? assembly = null)
    {
        var asm = assembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var infoAttr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoAttr) && TryParseSemVer(infoAttr, out var parsedInfo))
            return parsedInfo;

        var v = asm.GetName().Version;
        return v is not null ? new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build)) : new Version(1, 0, 0);
    }

    public static string GetCurrentVersionString(Assembly? assembly = null)
    {
        var v = GetCurrentVersion(assembly);
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static bool TryParseSemVer(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var clean = raw.Trim();
        if (clean.StartsWith('v') || clean.StartsWith('V'))
            clean = clean[1..];

        // Strip build metadata (+sha) and prerelease suffix (-rc1)
        var plusIdx = clean.IndexOf('+');
        if (plusIdx >= 0) clean = clean[..plusIdx];
        var dashIdx = clean.IndexOf('-');
        if (dashIdx >= 0) clean = clean[..dashIdx];

        if (!Version.TryParse(clean, out var v))
            return false;

        version = new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
        return true;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(Version? currentVersionOverride = null, CancellationToken ct = default)
    {
        var currentVer = currentVersionOverride ?? GetCurrentVersion();
        var currentStr = $"{currentVer.Major}.{currentVer.Minor}.{currentVer.Build}";

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            var url = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";
            using var resp = await Http.GetAsync(url, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    IsSuccess = false,
                    CurrentVersion = currentStr,
                    Error = $"GitHub API returned HTTP {(int)resp.StatusCode}."
                };
            }

            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            return ParseLatestReleaseJson(json, currentVer);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                CurrentVersion = currentStr,
                Error = "Update check timed out."
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                CurrentVersion = currentStr,
                Error = ex.Message
            };
        }
    }

    public static UpdateCheckResult ParseLatestReleaseJson(string json, Version currentVersion)
    {
        var currentStr = $"{currentVersion.Major}.{currentVersion.Minor}.{currentVersion.Build}";
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tagName = GetStr(root, "tag_name");
        if (!TryParseSemVer(tagName, out var latestVer))
        {
            return new UpdateCheckResult
            {
                IsSuccess = false,
                CurrentVersion = currentStr,
                Error = $"Unable to parse release tag '{tagName}'."
            };
        }

        string downloadUrl = string.Empty;
        string? checksumsUrl = null;
        string? expectedSha256 = null;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = GetStr(asset, "name");
                var browserUrl = GetStr(asset, "browser_download_url");

                if (name.Equals(AssetFileName, StringComparison.OrdinalIgnoreCase) ||
                    (string.IsNullOrEmpty(downloadUrl) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    downloadUrl = browserUrl;
                    assetSize = asset.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number
                        ? sz.GetInt64()
                        : 0;

                    var digest = GetStr(asset, "digest");
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        expectedSha256 = digest["sha256:".Length..].Trim().ToLowerInvariant();
                }
                else if (name.Equals(ChecksumsFileName, StringComparison.OrdinalIgnoreCase))
                {
                    checksumsUrl = browserUrl;
                }
            }
        }

        DateTime? publishedAt = null;
        var pubStr = GetStr(root, "published_at");
        if (DateTime.TryParse(pubStr, out var dt))
            publishedAt = dt;

        bool isNewer = latestVer > currentVersion && !string.IsNullOrWhiteSpace(downloadUrl);

        return new UpdateCheckResult
        {
            IsSuccess = true,
            IsUpdateAvailable = isNewer,
            CurrentVersion = currentStr,
            LatestVersion = $"{latestVer.Major}.{latestVer.Minor}.{latestVer.Build}",
            TagName = tagName,
            ReleaseName = GetStr(root, "name"),
            ReleaseNotes = GetStr(root, "body"),
            ReleaseUrl = GetStr(root, "html_url"),
            DownloadUrl = downloadUrl,
            ChecksumsUrl = checksumsUrl,
            ExpectedSha256 = expectedSha256,
            AssetSizeBytes = assetSize,
            PublishedAt = publishedAt
        };
    }

    public static string? ParseSha256Sums(string content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var hash = parts[0].Trim().ToLowerInvariant();
                var name = parts[^1].Trim().TrimStart('*');
                if (hash.Length == 64 && name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    return hash;
            }
        }
        return null;
    }

    public async Task<string> DownloadAndVerifyUpdateAsync(
        UpdateCheckResult release,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            throw new InvalidOperationException("No downloadable .exe asset found in release.");

        Directory.CreateDirectory(_updatesDirectory);

        // Fetch SHA256SUMS.txt if digest was not already in GitHub API metadata
        string? expectedHash = release.ExpectedSha256;
        if (string.IsNullOrWhiteSpace(expectedHash) && !string.IsNullOrWhiteSpace(release.ChecksumsUrl))
        {
            try
            {
                var sumsText = await Http.GetStringAsync(release.ChecksumsUrl, ct);
                expectedHash = ParseSha256Sums(sumsText, AssetFileName);
            }
            catch { /* proceed if checksums file temporarily unavailable */ }
        }

        var safeTag = string.Concat(release.TagName.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'));
        if (string.IsNullOrEmpty(safeTag)) safeTag = "latest";

        var finalPath = Path.Combine(_updatesDirectory, $"TheNetGuy-{safeTag}.exe");
        var partPath = finalPath + ".part";

        try
        {
            using var resp = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long totalBytes = resp.Content.Headers.ContentLength ?? release.AssetSizeBytes;
            long downloaded = 0;

            await using (var remote = await resp.Content.ReadAsStreamAsync(ct))
            await using (var local = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                int read;
                var lastReport = Stopwatch.StartNew();

                while ((read = await remote.ReadAsync(buf, ct)) > 0)
                {
                    await local.WriteAsync(buf.AsMemory(0, read), ct);
                    downloaded += read;

                    if (lastReport.ElapsedMilliseconds >= 100 || (totalBytes > 0 && downloaded >= totalBytes))
                    {
                        double pct = totalBytes > 0 ? Math.Clamp(downloaded * 100.0 / totalBytes, 0, 100) : 0;
                        progress?.Report(new UpdateDownloadProgress(downloaded, totalBytes, pct));
                        lastReport.Restart();
                    }
                }
            }

            // Integrity verification via SHA-256
            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                await using var verifyStream = File.OpenRead(partPath);
                var hashBytes = await SHA256.HashDataAsync(verifyStream, ct);
                var actualHash = Convert.ToHexString(hashBytes).ToLowerInvariant();
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partPath);
                    throw new InvalidDataException($"SHA-256 verification failed. Expected {expectedHash[..12]}…, got {actualHash[..12]}…");
                }
            }

            File.Move(partPath, finalPath, overwrite: true);
            progress?.Report(new UpdateDownloadProgress(downloaded, totalBytes > 0 ? totalBytes : downloaded, 100));
            return finalPath;
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Cleans up leftover .old backup files created during a previous self-update.
    /// </summary>
    public static void CleanupOldUpdateBackup()
    {
        try
        {
            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe)) return;
            var oldBackup = currentExe + ".old";
            if (File.Exists(oldBackup))
                File.Delete(oldBackup);
        }
        catch { }
    }

    /// <summary>
    /// Launches a detached Windows helper script that waits for the current process to exit,
    /// replaces the running portable executable in-place, and relaunches the updated app.
    /// </summary>
    public static bool LaunchSelfUpdaterAndPrepareExit(string downloadedExePath, out string? error)
    {
        error = null;
        if (!File.Exists(downloadedExePath))
        {
            error = "Downloaded update file not found.";
            return false;
        }

        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
        {
            error = "Cannot determine current executable path.";
            return false;
        }

        var currentDir = Path.GetDirectoryName(currentExe) ?? string.Empty;
        bool isFrameworkDependentDir = File.Exists(Path.Combine(currentDir, "TheNetGuy.App.dll"));

        // If running from a multi-file dev/framework-dependent directory, don't corrupt that folder;
        // copy the portable exe to %LOCALAPPDATA%\TheNetGuy\app\TheNetGuy-win-x64.exe and launch it.
        string targetExePath;
        if (isFrameworkDependentDir)
        {
            var portableDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TheNetGuy", "app");
            Directory.CreateDirectory(portableDir);
            targetExePath = Path.Combine(portableDir, AssetFileName);
        }
        else
        {
            targetExePath = currentExe;
        }

        int currentPid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), $"thenetguy-update-{Guid.NewGuid():N}.cmd");
        var backupPath = targetExePath + ".old";

        var script = new StringBuilder();
        script.AppendLine("@echo off");
        script.AppendLine("chcp 65001 >nul");
        script.AppendLine("setlocal");
        script.AppendLine($"set \"PID={currentPid}\"");
        script.AppendLine($"set \"SRC={downloadedExePath}\"");
        script.AppendLine($"set \"DST={targetExePath}\"");
        script.AppendLine($"set \"BAK={backupPath}\"");
        script.AppendLine("set /a TRIES=0");
        script.AppendLine(":waitloop");
        script.AppendLine("tasklist /FI \"PID eq %PID%\" /FO CSV /NH 2>nul | find \"\"\"%PID%\"\"\" >nul");
        script.AppendLine("if %ERRORLEVEL%==0 (");
        script.AppendLine("  set /a TRIES+=1");
        script.AppendLine("  if %TRIES% GEQ 40 goto replace");
        script.AppendLine("  ping 127.0.0.1 -n 2 >nul");
        script.AppendLine("  goto waitloop");
        script.AppendLine(")");
        script.AppendLine(":replace");
        script.AppendLine("set /a RTRIES=0");
        script.AppendLine(":retrymove");
        script.AppendLine("if exist \"%BAK%\" del /F /Q \"%BAK%\" >nul 2>&1");
        script.AppendLine("if exist \"%DST%\" move /Y \"%DST%\" \"%BAK%\" >nul 2>&1");
        script.AppendLine("copy /Y \"%SRC%\" \"%DST%\" >nul 2>&1");
        script.AppendLine("if not exist \"%DST%\" (");
        script.AppendLine("  set /a RTRIES+=1");
        script.AppendLine("  if %RTRIES% LSS 10 (");
        script.AppendLine("    ping 127.0.0.1 -n 2 >nul");
        script.AppendLine("    goto retrymove");
        script.AppendLine("  )");
        script.AppendLine("  if exist \"%BAK%\" move /Y \"%BAK%\" \"%DST%\" >nul 2>&1");
        script.AppendLine("  goto cleanup");
        script.AppendLine(")");
        script.AppendLine("del /F /Q \"%SRC%\" >nul 2>&1");
        script.AppendLine("del /F /Q \"%BAK%\" >nul 2>&1");
        script.AppendLine("start \"\" \"%DST%\"");
        script.AppendLine(":cleanup");
        script.AppendLine("del /F /Q \"%~f0\" >nul 2>&1");

        File.WriteAllText(scriptPath, script.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C \"\"{scriptPath}\"\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process.Start(psi);
        return true;
    }

    private static string GetStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? string.Empty) : string.Empty;
}
