using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroTweaker.Core.Services;

public record UpdateCheckResult(
    bool HasUpdate,
    bool CanInstall,
    string LatestTag,
    string ReleaseUrl,
    string ReleaseNotes,
    string PackageUrl,
    string PackageName,
    string PackageSha256,
    long PackageSize,
    string Status,
    string ManifestUrl = "",
    string ManifestSha256 = "",
    long ManifestSize = 0,
    bool IsPreviousVersion = false);

public sealed record ReleaseHistoryItem(
    string Tag,
    string Name,
    string ReleaseUrl,
    string Notes,
    string PublishedAt);

public static class UpdateCheckerService
{
    private const string RepoOwner = "krestyan1n";
    private const string RepoName = "HeroTweaker";
    public const string PackageAssetName = "HeroTweaker-win-x64-update.zip";
    private const string LegacyPackageAssetName = "HeroTweaker-win-x64.zip";
    public const string ManifestAssetName = "HeroTweaker-update-manifest.json";

    public static string CurrentVersion
    {
        get
        {
            var version = typeof(UpdateCheckerService).Assembly.GetName().Version;
            if (version == null) return "0.0.0";
            int major = Math.Max(0, version.Major);
            int minor = Math.Max(0, version.Minor);
            int build = Math.Max(0, version.Build);
            int revision = Math.Max(0, version.Revision);
            return revision > 0 ? $"{major}.{minor}.{build}.{revision}" : $"{major}.{minor}.{build}";
        }
    }

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    static UpdateCheckerService()
    {
        HttpClient.DefaultRequestHeaders.Add("User-Agent", "HeroTweaker-UpdateChecker");
    }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "update-settings.json");

    public static string GetSkippedVersion()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return string.Empty;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            return doc.RootElement.TryGetProperty("skippedVersion", out var value) ? value.GetString() ?? string.Empty : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static void SkipVersion(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        SaveSkippedVersion(tag.Trim());
    }

    public static void ClearSkippedVersion() => SaveSkippedVersion(string.Empty);

    private static void SaveSkippedVersion(string tag)
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(new { skippedVersion = tag });
            WriteFileAtomic(SettingsPath, json);
        }
        catch { }
    }

    private static void WriteFileAtomic(string path, string content)
    {
        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, Path.GetFileName(path) + ".tmp");
        File.WriteAllText(tempPath, content, new System.Text.UTF8Encoding(false));
        if (File.Exists(path))
        {
            File.Replace(tempPath, path, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, path);
        }
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=30";
            using var response = await HttpClient.GetAsync(url, ct);

            if (!response.IsSuccessStatusCode)
                return EmptyResult($"GitHub вернул HTTP {(int)response.StatusCode}.");

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return EmptyResult("GitHub Releases вернул неожиданный формат списка релизов.");

            var candidates = new List<(Version Version, JsonElement Release)>();
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (!IsStableRelease(release, out var tag) || !TryParseVersion(tag, out var version)) continue;
                candidates.Add((version, release));
            }

            var chosen = candidates.OrderByDescending(item => item.Version).Select(item => item.Release).FirstOrDefault();
            if (chosen.ValueKind != JsonValueKind.Object)
                return EmptyResult("Стабильных релизов GitHub не найдено. Обновления до pre-release не выполняются.");

            return ParseRelease(chosen, previousChannel: false);
        }
        catch (Exception ex)
        {
            return EmptyResult($"Не удалось проверить GitHub Releases: {ex.Message}");
        }
    }

    public static async Task<UpdateCheckResult> GetPreviousReleaseAsync(CancellationToken ct = default)
    {
        try
        {
            string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=30";
            using var response = await HttpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return EmptyResult($"GitHub вернул HTTP {(int)response.StatusCode}.");

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return EmptyResult("GitHub Releases вернул неожиданный формат списка релизов.");

            if (!TryParseVersion(CurrentVersion, out var current))
                return EmptyResult("Не удалось определить текущую версию приложения.");

            var candidates = new List<(Version Version, JsonElement Release)>();
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (!IsStableRelease(release, out var tag) || !TryParseVersion(tag, out var version) || version >= current) continue;
                candidates.Add((version, release));
            }

            var chosen = candidates.OrderByDescending(item => item.Version).Select(item => (item.Version, item.Release)).FirstOrDefault();
            if (chosen.Release.ValueKind != JsonValueKind.Object)
                return new UpdateCheckResult(false, false, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, 0,
                    $"Предыдущих стабильных релизов новее не найдено (текущая версия {CurrentVersion}).", IsPreviousVersion: true);

            return ParseRelease(chosen.Release, previousChannel: true);
        }
        catch (Exception ex)
        {
            return EmptyResult($"Не удалось получить список релизов GitHub: {ex.Message}");
        }
    }

    public static async Task<IReadOnlyList<ReleaseHistoryItem>> GetRecentReleasesAsync(int limit = 10, CancellationToken ct = default)
    {
        try
        {
            int bounded = Math.Clamp(limit, 1, 10);
            string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=30";
            using var response = await HttpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return Array.Empty<ReleaseHistoryItem>();

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Array.Empty<ReleaseHistoryItem>();

            var result = new List<ReleaseHistoryItem>();
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (!IsStableRelease(release, out var tag) || !TryParseVersion(tag, out _)) continue;
                result.Add(new ReleaseHistoryItem(
                    tag,
                    GetString(release, "name"),
                    GetString(release, "html_url"),
                    GetString(release, "body"),
                    GetString(release, "published_at")));
                if (result.Count >= bounded) break;
            }
            return result;
        }
        catch
        {
            return Array.Empty<ReleaseHistoryItem>();
        }
    }

    private static UpdateCheckResult ParseRelease(JsonElement root, bool previousChannel)
    {
        string tagName = GetString(root, "tag_name");
        string htmlUrl = GetString(root, "html_url");
        string body = GetString(root, "body");
        if (!IsStableRelease(root, out _))
        {
            return new UpdateCheckResult(false, false, tagName, htmlUrl, body, string.Empty, string.Empty, string.Empty, 0,
                $"Релиз {tagName} является pre-release и не устанавливается автоматически.", IsPreviousVersion: previousChannel);
        }

        bool hasNewerVersion = TryParseVersion(tagName, out var remoteVersion) && TryParseVersion(CurrentVersion, out var currentVersion) && remoteVersion > currentVersion;
        bool hasOlderVersion = TryParseVersion(tagName, out remoteVersion) && TryParseVersion(CurrentVersion, out currentVersion) && remoteVersion < currentVersion;

        if (previousChannel ? !hasOlderVersion : !hasNewerVersion)
        {
            string noUpdateStatus = previousChannel
                ? $"Предыдущих стабильных релизов не найдено (текущая версия {CurrentVersion})."
                : $"Установлена версия {CurrentVersion}; последний релиз — {tagName}.";
            return new UpdateCheckResult(false, false, tagName, htmlUrl, body, string.Empty, string.Empty, string.Empty, 0, noUpdateStatus, IsPreviousVersion: previousChannel);
        }

        if (!previousChannel)
        {
            var skipped = GetSkippedVersion();
            if (!string.IsNullOrEmpty(skipped) && string.Equals(tagName, skipped, StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateCheckResult(false, false, tagName, htmlUrl, body, string.Empty, string.Empty, string.Empty, 0,
                    $"Версия {tagName} пропущена пользователем. Новые релизы появятся позже.", IsPreviousVersion: false);
            }
        }

        var expectedPackageName = PackageAssetName;
        var package = FindAsset(root, expectedPackageName);
        if (package.ValueKind != JsonValueKind.Object && previousChannel)
        {
            expectedPackageName = LegacyPackageAssetName;
            package = FindAsset(root, expectedPackageName);
        }
        if (package.ValueKind != JsonValueKind.Object)
        {
            return new UpdateCheckResult(true, false, tagName, htmlUrl, body, string.Empty, string.Empty, string.Empty, 0,
                $"Доступен {tagName}, но в релизе ещё нет {PackageAssetName}.", IsPreviousVersion: previousChannel);
        }

        var packageUrl = GetString(package, "browser_download_url");
        var packageName = GetString(package, "name");
        var digestValue = ReadDigest(package);
        var size = TryGetSize(package);
        bool packageValid = IsTrustedReleaseAssetUrl(packageUrl) && packageName.Equals(expectedPackageName, StringComparison.OrdinalIgnoreCase) &&
            size is > 0 and <= 800L * 1024 * 1024 && IsSha256(digestValue);

        string manifestUrl = string.Empty;
        string manifestSha = string.Empty;
        long manifestSize = 0;
        bool manifestValid = true;
        var manifestAsset = FindAsset(root, ManifestAssetName);
        if (manifestAsset.ValueKind == JsonValueKind.Object)
        {
            var url = GetString(manifestAsset, "browser_download_url");
            var digest = ReadDigest(manifestAsset);
            var manifestByteSize = TryGetSize(manifestAsset);
            if (IsTrustedReleaseAssetUrl(url) && IsSha256(digest) && manifestByteSize is > 0 and <= 1024 * 1024)
            {
                manifestUrl = url;
                manifestSha = digest;
                manifestSize = manifestByteSize;
            }
            else
            {
                manifestValid = false;
            }
        }

        bool canInstall = packageValid && manifestValid;
        string status;
        if (!packageValid)
            status = "Метаданные ZIP не прошли проверку безопасности; установка недоступна.";
        else if (!manifestValid)
            status = "Манифест обновления не прошёл проверку безопасности; установка недоступна.";
        else if (!string.IsNullOrEmpty(manifestUrl))
            status = $"{tagName} готов к загрузке ({FormatSize(size)}); манифест будет проверен по SHA-256.";
        else
            status = $"{tagName} готов к загрузке ({FormatSize(size)}).";

        return new UpdateCheckResult(true, canInstall, tagName, htmlUrl, body, packageUrl, packageName, digestValue, size, status, manifestUrl, manifestSha, manifestSize, previousChannel);
    }

    private static JsonElement FindAsset(JsonElement root, string assetName)
    {
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (string.Equals(GetString(asset, "name"), assetName, StringComparison.OrdinalIgnoreCase))
                    return asset;
            }
        }
        return default;
    }

    private static string ReadDigest(JsonElement asset)
    {
        var digest = GetString(asset, "digest");
        return digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : string.Empty;
    }

    private static long TryGetSize(JsonElement asset) =>
        asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var size) ? size : 0;

    private static bool IsSha256(string value) => Regex.IsMatch(value ?? string.Empty, "^[a-fA-F0-9]{64}$");

    private static bool IsStableRelease(JsonElement release, out string tag)
    {
        tag = string.Empty;
        if (release.ValueKind != JsonValueKind.Object) return false;
        if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return false;
        if (release.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True) return false;
        tag = GetString(release, "tag_name");
        if (string.IsNullOrWhiteSpace(tag)) return false;
        if (tag.Contains("-", StringComparison.Ordinal)) return false;
        return true;
    }

    private static UpdateCheckResult EmptyResult(string status) =>
        new(false, false, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, 0, status);

    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static bool IsTrustedReleaseAssetUrl(string rawUrl) =>
        Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith($"/{RepoOwner}/{RepoName}/releases/download/", StringComparison.OrdinalIgnoreCase);

    private static string FormatSize(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024d / 1024d / 1024d:F1} ГБ"
        : $"{bytes / 1024d / 1024d:F0} МБ";

    private static bool TryParseVersion(string raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var match = Regex.Match(raw ?? string.Empty, @"\d+(\.\d+){1,3}");
        if (!match.Success) return false;
        try
        {
            var parts = match.Value.Split('.').Select(int.Parse).ToArray();
            var padded = new int[4];
            for (int i = 0; i < Math.Min(4, parts.Length); i++) padded[i] = parts[i];
            version = new Version(padded[0], padded[1], padded[2], padded[3]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void OpenReleaseUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }
}
