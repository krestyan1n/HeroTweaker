using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HeroTweaker.Core.Services;

public static class SelfUpdateService
{
    private const long MaxArchiveExpandedBytes = 1024L * 1024 * 1024;
    private const int MaxArchiveEntries = 5000;

    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromMinutes(15) };

    private const string ApplyScript = """
        param(
            [int]$TargetPid,
            [string]$InstallDirectory,
            [string]$StageDirectory,
            [string]$JobDirectory,
            [string]$ManifestPath,
            [string]$BackupDirectory,
            [string]$DataDirectory,
            [string]$ExecutableName
        )
        $ErrorActionPreference = 'Stop'
        $logPath = Join-Path $DataDirectory 'Updates\last-update.log'
        function Write-UpdateLog([string]$Message) {
            $stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
            Add-Content -LiteralPath $logPath -Value "[$stamp] $Message" -Encoding UTF8
        }
        function Normalize-RelativePath([string]$Path) {
            if ([string]::IsNullOrWhiteSpace($Path)) { throw "Unsafe update path: $Path" }
            $normalized = $Path.Replace('\','/')
            if ($normalized.StartsWith('/') -or [IO.Path]::IsPathRooted($normalized) -or $normalized.Contains(':')) { throw "Unsafe update path: $Path" }
            $parts = $normalized.Split('/')
            if ($parts | Where-Object { $_ -eq '..' -or $_ -eq '.' -or $_ -eq '' }) { throw "Unsafe update path: $Path" }
            return $normalized
        }
        function Get-InstallPath([string]$Root, [string]$RelativePath) {
            return (Join-Path $Root ($RelativePath.Replace('/','\')))
        }
        try {
            New-Item -ItemType Directory -Force -Path $DataDirectory, $BackupDirectory | Out-Null
            Write-UpdateLog "Waiting for process $TargetPid to exit."
            for ($i = 0; $i -lt 180; $i++) {
                if (-not (Get-Process -Id $TargetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Seconds 1
            }
            if (Get-Process -Id $TargetPid -ErrorAction SilentlyContinue) { throw 'HeroTweaker did not close in time.' }
            Start-Sleep -Milliseconds 600

            $InstallDirectory = [IO.Path]::GetFullPath($InstallDirectory)
            $StageDirectory = [IO.Path]::GetFullPath($StageDirectory)
            $newEntries = @((Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json).files)
            if ($newEntries.Count -eq 0) { throw 'Update package manifest is incomplete.' }
            $newSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            $newItems = [Collections.Generic.List[object]]::new()
            foreach ($entry in $newEntries) {
                $entryRawPath = if ($entry -is [string]) { [string]$entry } else { [string]$entry.path }
                $entryPath = Normalize-RelativePath $entryRawPath
                $entryHash = if ($entry -is [string]) { '' } else { ([string]$entry.sha256).ToLowerInvariant() }
                if ($entryHash -notmatch '^[0-9a-f]{64}$') { throw "Invalid hash in update manifest: $entryPath" }
                if (-not $newSet.Add($entryPath)) { throw "Duplicate path in update manifest: $entryPath" }
                $newItems.Add([pscustomobject]@{ path = $entryPath; sha256 = $entryHash })
            }
            if (-not $newSet.Contains($ExecutableName)) { throw 'Update package manifest is incomplete.' }

            $installedManifest = Join-Path $DataDirectory 'installed-files.json'
            $oldSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            [void]$oldSet.Add((Normalize-RelativePath $ExecutableName))
            if (Test-Path -LiteralPath $installedManifest) {
                try {
                    Copy-Item -LiteralPath $installedManifest -Destination (Join-Path $BackupDirectory 'installed-files.json') -Force
                    $oldFiles = @((Get-Content -LiteralPath $installedManifest -Raw -Encoding UTF8 | ConvertFrom-Json).files)
                    foreach ($oldEntry in $oldFiles) {
                        $oldRawPath = if ($oldEntry -is [string]) { [string]$oldEntry } else { [string]$oldEntry.path }
                        if ([string]::IsNullOrWhiteSpace($oldRawPath)) { continue }
                        $oldPath = Normalize-RelativePath $oldRawPath
                        [void]$oldSet.Add($oldPath)
                    }
                }
                catch {
                    Write-UpdateLog "Could not read installed-files.json; continuing with directory reconciliation: $($_.Exception.Message)"
                }
            }
            $installRoot = $InstallDirectory.TrimEnd([char[]]@('\','/'))
            foreach ($uiDirectoryName in @('ui-dist', 'ui-v2')) {
                $uiDirectory = Join-Path $InstallDirectory $uiDirectoryName
                if (Test-Path -LiteralPath $uiDirectory -PathType Container) {
                    foreach ($uiFile in (Get-ChildItem -LiteralPath $uiDirectory -Recurse -File)) {
                        $relative = $uiFile.FullName.Substring($installRoot.Length).TrimStart([char[]]@('\','/'))
                        $relative = Normalize-RelativePath $relative
                        [void]$oldSet.Add($relative)
                    }
                }
            }
            $backupSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($file in $oldSet) { [void]$backupSet.Add($file) }
            foreach ($file in $newSet) {
                if (Test-Path -LiteralPath (Get-InstallPath $InstallDirectory $file) -PathType Leaf) { [void]$backupSet.Add($file) }
            }
            foreach ($file in $backupSet) {
                $source = Get-InstallPath $InstallDirectory $file
                if (Test-Path -LiteralPath $source -PathType Leaf) {
                    $backup = Get-InstallPath $BackupDirectory $file
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $backup) | Out-Null
                    Copy-Item -LiteralPath $source -Destination $backup -Force
                }
            }

            try {
                foreach ($item in $newItems) {
                    $file = $item.path
                    $source = Get-InstallPath $StageDirectory $file
                    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing staged file: $file" }
                    $actualHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()
                    if ($actualHash -ne $item.sha256) { throw "Hash mismatch for staged file: $file" }
                    $destination = Get-InstallPath $InstallDirectory $file
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
                    Copy-Item -LiteralPath $source -Destination $destination -Force
                    $destinationHash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
                    if ($destinationHash -ne $item.sha256) { throw "Hash mismatch after installing file: $file" }
                }

                foreach ($file in $oldSet) {
                    if (-not $newSet.Contains($file)) {
                        $obsolete = Get-InstallPath $InstallDirectory $file
                        if (Test-Path -LiteralPath $obsolete -PathType Leaf) { Remove-Item -LiteralPath $obsolete -Force }
                    }
                }

                $manifestTemp = "$installedManifest.tmp"
                [IO.File]::WriteAllText($manifestTemp, (ConvertTo-Json -InputObject @{ files = @($newItems) } -Depth 5), [Text.UTF8Encoding]::new($false))
                Move-Item -LiteralPath $manifestTemp -Destination $installedManifest -Force
                $appPath = Join-Path $InstallDirectory $ExecutableName
                if (-not (Test-Path -LiteralPath $appPath -PathType Leaf)) { throw 'Updated executable is missing.' }
                Start-Process -FilePath $appPath -WorkingDirectory $InstallDirectory | Out-Null
                Write-UpdateLog 'Update succeeded and the application restarted.'
                Remove-Item -LiteralPath $BackupDirectory -Recurse -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath $JobDirectory -Recurse -Force -ErrorAction SilentlyContinue
                exit 0
            }
            catch {
                $updateError = $_.Exception.Message
                Write-UpdateLog "Update failed; restoring backup. $updateError"
                foreach ($file in $newSet) {
                    $destination = Get-InstallPath $InstallDirectory $file
                    if (Test-Path -LiteralPath $destination -PathType Leaf) { Remove-Item -LiteralPath $destination -Force -ErrorAction SilentlyContinue }
                }
                foreach ($file in $backupSet) {
                    $backup = Get-InstallPath $BackupDirectory $file
                    if (Test-Path -LiteralPath $backup -PathType Leaf) {
                        $destination = Get-InstallPath $InstallDirectory $file
                        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
                        Copy-Item -LiteralPath $backup -Destination $destination -Force
                    }
                }
                $oldManifestBackup = Join-Path $BackupDirectory 'installed-files.json'
                if (Test-Path -LiteralPath $oldManifestBackup) { Copy-Item -LiteralPath $oldManifestBackup -Destination $installedManifest -Force }
                else { Remove-Item -LiteralPath $installedManifest -Force -ErrorAction SilentlyContinue }
                Write-UpdateLog 'Rollback completed.'
                $noticePath = Join-Path $DataDirectory 'Updates\pending-error.txt'
                try { Set-Content -LiteralPath $noticePath -Value "Не удалось завершить обновление. Предыдущая версия восстановлена.`r`n`r`n$updateError" -Encoding UTF8 } catch { }
                Start-Process -FilePath (Join-Path $InstallDirectory $ExecutableName) -WorkingDirectory $InstallDirectory | Out-Null
                exit 1
            }
        }
        catch {
            Write-UpdateLog "Updater could not begin: $($_.Exception.Message)"
            $noticePath = Join-Path $DataDirectory 'Updates\pending-error.txt'
            try { New-Item -ItemType Directory -Force -Path (Split-Path -Parent $noticePath) | Out-Null; Set-Content -LiteralPath $noticePath -Value "Не удалось запустить обновление.`r`n`r`n$($_.Exception.Message)" -Encoding UTF8 } catch { }
            try {
                if (-not (Get-Process -Id $TargetPid -ErrorAction SilentlyContinue)) {
                    $fallbackExe = Join-Path ([IO.Path]::GetFullPath($InstallDirectory)) $ExecutableName
                    if (Test-Path -LiteralPath $fallbackExe -PathType Leaf) {
                        Start-Process -FilePath $fallbackExe -WorkingDirectory (Split-Path -Parent $fallbackExe) | Out-Null
                    }
                }
            } catch { }
            exit 2
        }
        """;

    public static async Task DownloadVerifyAndLaunchAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!update.HasUpdate || !update.CanInstall)
            throw new InvalidOperationException("Для найденного релиза нет проверенного ZIP-пакета.");
        if (!Uri.TryCreate(update.PackageUrl, UriKind.Absolute, out var assetUri) || assetUri.Scheme != Uri.UriSchemeHttps ||
            !assetUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !assetUri.AbsolutePath.StartsWith("/krestyan1n/HeroTweaker/releases/download/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Адрес пакета не прошёл проверку.");

        Dictionary<string, string>? expectedFileHashes = null;
        if (!string.IsNullOrWhiteSpace(update.ManifestUrl))
        {
            if (!Uri.TryCreate(update.ManifestUrl, UriKind.Absolute, out var manifestUri) || manifestUri.Scheme != Uri.UriSchemeHttps ||
                !manifestUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                !manifestUri.AbsolutePath.StartsWith("/krestyan1n/HeroTweaker/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Адрес манифеста обновления не прошёл проверку.");
            if (!Regex.IsMatch(update.ManifestSha256 ?? string.Empty, "^[a-fA-F0-9]{64}$"))
                throw new InvalidDataException("Для манифеста обновления не указан корректный SHA-256.");

            var manifestBytes = await HttpClient.GetByteArrayAsync(update.ManifestUrl, cancellationToken);
            if (manifestBytes.Length == 0 || manifestBytes.Length > 1024 * 1024)
                throw new InvalidDataException("Манифест обновления имеет недопустимый размер.");
            if (update.ManifestSize > 0 && manifestBytes.Length != update.ManifestSize)
                throw new InvalidDataException("Размер манифеста обновления не совпадает с метаданными релиза.");
            var actualManifestHash = Convert.ToHexString(await SHA256.HashDataAsync(new MemoryStream(manifestBytes), cancellationToken));
            if (!actualManifestHash.Equals(update.ManifestSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 манифеста обновления не совпадает с digest GitHub Releases.");
            expectedFileHashes = ParseManifest(manifestBytes, update);
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            throw new InvalidOperationException("Не удалось определить путь запущенного HeroTweaker.exe.");
        var executableName = Path.GetFileName(executablePath);
        var installDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var filesystemRoot = Path.GetPathRoot(installDirectory);
        if (string.Equals(installDirectory.TrimEnd(Path.DirectorySeparatorChar), filesystemRoot?.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Обновление из корня диска запрещено; поместите приложение в отдельную папку.");
        var windowsDirectory = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (installDirectory.StartsWith(windowsDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Обновление из системной папки Windows заблокировано.");

        var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker");
        var updateRoot = Path.Combine(dataDirectory, "Updates");
        var jobDirectory = Path.Combine(updateRoot, $"{SanitizeTag(update.LatestTag)}-{Guid.NewGuid():N}");
        var archivePath = Path.Combine(jobDirectory, update.PackageName);
        var stageDirectory = Path.Combine(jobDirectory, "staged");
        var manifestPath = Path.Combine(jobDirectory, "package-manifest.json");
        var backupDirectory = Path.Combine(updateRoot, "backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDirectory);

        try
        {
            using var response = await HttpClient.GetAsync(update.PackageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var actualContentLength = response.Content.Headers.ContentLength;
            if (actualContentLength.HasValue && actualContentLength.Value != update.PackageSize)
                throw new InvalidDataException("Размер ZIP не совпадает с метаданными релиза.");

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destination = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
            {
                var buffer = new byte[128 * 1024];
                long received = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    received += read;
                    if (received > update.PackageSize || received > 800L * 1024 * 1024)
                        throw new InvalidDataException("Загружаемый архив превышает размер, заявленный GitHub.");
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    progress?.Report(Math.Min(65, received * 65d / update.PackageSize));
                }
                if (received != update.PackageSize)
                    throw new InvalidDataException("Загрузка архива завершилась не полностью.");
            }

            await using (var archiveStream = File.OpenRead(archivePath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(archiveStream, cancellationToken));
                if (!actualHash.Equals(update.PackageSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 архива не совпадает с digest GitHub Releases.");
            }
            progress?.Report(70);

            var files = ValidateArchive(archivePath, executableName);
            Directory.CreateDirectory(stageDirectory);
            ZipFile.ExtractToDirectory(archivePath, stageDirectory, overwriteFiles: false);

            if (expectedFileHashes != null)
            {
                var extractedFiles = Directory.GetFiles(stageDirectory, "*", SearchOption.AllDirectories)
                    .Select(file => Path.GetRelativePath(stageDirectory, file))
                    .ToArray();
                if (extractedFiles.Length != expectedFileHashes.Count)
                    throw new InvalidDataException("Количество файлов в архиве не совпадает с манифестом обновления.");
                foreach (var relative in extractedFiles)
                {
                    if (!expectedFileHashes.TryGetValue(relative, out var expectedHash))
                        throw new InvalidDataException($"Файл {relative} отсутствует в манифесте обновления.");
                    await using var stream = File.OpenRead(Path.Combine(stageDirectory, relative));
                    var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
                    if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"SHA-256 файла {relative} не совпадает с манифестом обновления.");
                }
            }

            var manifestEntries = new List<PackageFileManifest>();
            foreach (var relative in files)
            {
                await using var stream = File.OpenRead(Path.Combine(stageDirectory, relative));
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
                manifestEntries.Add(new PackageFileManifest(relative.Replace('\\', '/'), hash));
            }
            var packageManifest = new PackageManifest(manifestEntries.OrderBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray());
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(packageManifest, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
            progress?.Report(90);

            Directory.CreateDirectory(Path.GetDirectoryName(GetApplyScriptPath())!);
            await File.WriteAllTextAsync(GetApplyScriptPath(), ApplyScript, cancellationToken);
            LaunchUpdater(Environment.ProcessId, installDirectory, stageDirectory, jobDirectory, manifestPath, backupDirectory, dataDirectory, executableName);
            progress?.Report(100);
        }
        catch
        {
            try { if (Directory.Exists(jobDirectory)) Directory.Delete(jobDirectory, recursive: true); } catch { }
            try { if (Directory.Exists(backupDirectory)) Directory.Delete(backupDirectory, recursive: true); } catch { }
            throw;
        }
    }

    private static string[] ValidateArchive(string archivePath, string executableName)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaxArchiveEntries)
            throw new InvalidDataException("В ZIP некорректное количество файлов.");

        long expandedBytes = 0;
        var files = new List<string>();
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var containsExecutable = false;
        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.StartsWith('/') || Path.IsPathRooted(normalized) || normalized.Contains(':'))
                throw new InvalidDataException("Архив содержит абсолютный путь.");
            var segments = normalized.Split('/');
            if (segments.Any(segment => segment is ".." or "."))
                throw new InvalidDataException("Архив содержит путь за пределы папки приложения.");
            if (string.IsNullOrEmpty(segments[^1])) continue;
            if (!uniquePaths.Add(normalized))
                throw new InvalidDataException("Архив содержит повторяющиеся пути.");

            var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixFileType == 0xA000)
                throw new InvalidDataException("Архив с символическими ссылками не разрешён.");
            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > MaxArchiveExpandedBytes)
                throw new InvalidDataException("Распакованный архив превышает лимит 1 ГБ.");

            files.Add(normalized.Replace('/', Path.DirectorySeparatorChar));
            if (normalized.Equals(executableName, StringComparison.OrdinalIgnoreCase)) containsExecutable = true;
        }

        if (!containsExecutable)
            throw new InvalidDataException($"В корне архива не найден {executableName}.");
        return files.ToArray();
    }

    private static void LaunchUpdater(int processId, string installDirectory, string stageDirectory, string jobDirectory, string manifestPath, string backupDirectory, string dataDirectory, string executableName)
    {
        var powerShellPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powerShellPath)) powerShellPath = "powershell.exe";
        var startInfo = new ProcessStartInfo
        {
            FileName = powerShellPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(GetApplyScriptPath());
        AddArgument(startInfo, "-TargetPid", processId.ToString());
        AddArgument(startInfo, "-InstallDirectory", installDirectory);
        AddArgument(startInfo, "-StageDirectory", stageDirectory);
        AddArgument(startInfo, "-JobDirectory", jobDirectory);
        AddArgument(startInfo, "-ManifestPath", manifestPath);
        AddArgument(startInfo, "-BackupDirectory", backupDirectory);
        AddArgument(startInfo, "-DataDirectory", dataDirectory);
        AddArgument(startInfo, "-ExecutableName", executableName);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows не запустила updater-процесс.");
    }

    private static void AddArgument(ProcessStartInfo startInfo, string name, string value)
    {
        startInfo.ArgumentList.Add(name);
        startInfo.ArgumentList.Add(value);
    }

    private static string GetApplyScriptPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Updates", "apply-update.ps1");

    public static string? TakePendingUpdateError()
    {
        var noticePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Updates", "pending-error.txt");
        try
        {
            if (!File.Exists(noticePath)) return null;
            var message = File.ReadAllText(noticePath);
            File.Delete(noticePath);
            return string.IsNullOrWhiteSpace(message) ? null : message;
        }
        catch { return null; }
    }

    private static Dictionary<string, string> ParseManifest(byte[] manifestBytes, UpdateCheckResult update)
    {
        string text;
        using (var reader = new StreamReader(new MemoryStream(manifestBytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            text = reader.ReadToEnd();
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Манифест обновления повреждён.");

        var manifestVersion = root.TryGetProperty("version", out var versionElement) ? versionElement.GetString() ?? string.Empty : string.Empty;
        if (!string.IsNullOrWhiteSpace(manifestVersion) && !string.Equals(manifestVersion, update.LatestTag, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Манифест обновления относится к другой версии.");

        var archiveSha = root.TryGetProperty("archiveSha256", out var archiveElement) ? archiveElement.GetString() ?? string.Empty : string.Empty;
        if (!Regex.IsMatch(archiveSha, "^[a-fA-F0-9]{64}$"))
            throw new InvalidDataException("В манифесте обновления отсутствует корректный SHA-256 архива.");
        if (!archiveSha.Equals(update.PackageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Архив не соответствует хэшу из манифеста обновления.");

        if (!root.TryGetProperty("files", out var filesElement) || filesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("В манифесте обновления нет списка файлов.");

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in filesElement.EnumerateArray())
        {
            var path = entry.TryGetProperty("path", out var pathElement) ? pathElement.GetString() ?? string.Empty : string.Empty;
            var hash = entry.TryGetProperty("sha256", out var hashElement) ? hashElement.GetString() ?? string.Empty : string.Empty;
            var normalized = path.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(normalized) || normalized.StartsWith('/') || Path.IsPathRooted(normalized) || normalized.Contains(':') ||
                normalized.Split('/').Any(segment => segment is ".." or "." or ""))
                throw new InvalidDataException("Манифест обновления содержит небезопасный путь файла.");
            if (!Regex.IsMatch(hash, "^[a-fA-F0-9]{64}$"))
                throw new InvalidDataException($"В манифесте обновления некорректный SHA-256 для файла {normalized}.");
            var key = normalized.Replace('/', Path.DirectorySeparatorChar);
            if (!map.TryAdd(key, hash))
                throw new InvalidDataException("Манифест обновления содержит повторяющиеся пути.");
        }
        if (map.Count == 0)
            throw new InvalidDataException("Манифест обновления пуст.");
        return map;
    }

    private static string SanitizeTag(string tag) => string.Concat(tag.Select(character => char.IsLetterOrDigit(character) || character is '.' or '-' ? character : '_'));

    private sealed record PackageFileManifest(string Path, string Sha256);
    private sealed record PackageManifest(PackageFileManifest[] Files);
}
