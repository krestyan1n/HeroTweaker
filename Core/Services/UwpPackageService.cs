using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json;
using HeroTweaker.Core.Models;
using Microsoft.Win32;
using System.ServiceProcess;

namespace HeroTweaker.Core.Services;

public static class UwpPackageService
{
    public sealed record StoreCandidate(string Name, string Id, string Version);

    public static Task RestoreMicrosoftStoreRegistrationAsync() => Task.Run(() =>
    {
        const string script = @"
$ErrorActionPreference = 'Stop'
$p = Get-AppxPackage -Name 'Microsoft.WindowsStore' | Where-Object { $_.InstallLocation } | Select-Object -First 1
if (-not $p) { $p = Get-AppxPackage -AllUsers -Name 'Microsoft.WindowsStore' | Where-Object { $_.InstallLocation } | Select-Object -First 1 }
if (-not $p) { throw 'Локальный пакет Microsoft Store не найден. Официальный способ восстановления отсутствующего Store — восстановление или переустановка Windows.' }
$manifest = Join-Path $p.InstallLocation 'AppxManifest.xml'
if (-not (Test-Path -LiteralPath $manifest)) { throw 'Манифест Microsoft Store отсутствует в локальном payload Windows.' }
Add-AppxPackage -DisableDevelopmentMode -Register $manifest -ErrorAction Stop
";
        RunPowerShell(script);
    });

    public static void ResetMicrosoftStoreCache()
    {
        var process = Process.Start(new ProcessStartInfo { FileName = "wsreset.exe", UseShellExecute = true });
        if (process == null) throw new InvalidOperationException("Не удалось запустить штатный сброс кэша Microsoft Store.");
    }

    public static Task<IReadOnlyList<UwpPackageModel>> GetPackagesAsync() => Task.Run(() =>
    {
        const string script = @"
$ErrorActionPreference = 'Stop'
$installed = @(Get-AppxPackage | ForEach-Object {
  [pscustomobject]@{ Name=$_.Name; PackageFullName=$_.PackageFullName; PackageFamilyName=$_.PackageFamilyName; Publisher=$_.Publisher; Version=$_.Version.ToString(); InstallLocation=$_.InstallLocation; IsInstalledForCurrentUser=$true; IsSystemComponent=($_.IsFramework -or $_.NonRemovable) }
} | Where-Object { -not $_.IsSystemComponent })
$provisioned = @()
try { $provisioned = @(Get-AppxProvisionedPackage -Online | ForEach-Object {
  [pscustomobject]@{ Name=$_.DisplayName; ProvisionedPackageName=$_.PackageName; PackagePath=$_.PackagePath; IsProvisioned=$true }
}) } catch { }
$map = @{}
foreach ($p in $provisioned) { if ($p.Name -like 'Microsoft.*' -and $p.Name -notmatch '^(Microsoft\.VCLibs|Microsoft\.NET\.Native|Microsoft\.UI\.Xaml|Microsoft\.WindowsAppRuntime)' -and -not $map.ContainsKey($p.Name)) { $map[$p.Name]=$p } }
$result = @(
  foreach ($p in $installed) {
    if ($p.Name -like 'Microsoft.*' -and $p.Name -notmatch '^(Microsoft\.VCLibs|Microsoft\.NET\.Native|Microsoft\.UI\.Xaml|Microsoft\.WindowsAppRuntime)') {
      $prov = $map[$p.Name]
      if ($prov) { $p | Add-Member -NotePropertyName IsProvisioned -NotePropertyValue $true -Force; $p | Add-Member -NotePropertyName ProvisionedPackageName -NotePropertyValue $prov.ProvisionedPackageName -Force; $p | Add-Member -NotePropertyName PackagePath -NotePropertyValue $prov.PackagePath -Force }
      $p
    }
  }
  foreach ($p in $provisioned) { if ($p.Name -like 'Microsoft.*' -and $p.Name -notmatch '^(Microsoft\.VCLibs|Microsoft\.NET\.Native|Microsoft\.UI\.Xaml|Microsoft\.WindowsAppRuntime)' -and -not ($installed.Name -contains $p.Name)) { $p } }
)
if ($result.Count -eq 0) { '[]' } else { $result | ConvertTo-Json -Depth 4 -Compress }
";
        var json = RunPowerShell(script).Trim();
        if (string.IsNullOrWhiteSpace(json)) return (IReadOnlyList<UwpPackageModel>)Array.Empty<UwpPackageModel>();
        var jsonStart = json.IndexOfAny(new[] { '[', '{' });
        if (jsonStart < 0) throw new InvalidOperationException("PowerShell вернул не JSON при получении списка UWP.");
        if (jsonStart > 0) json = json[jsonStart..];
        using var document = JsonDocument.Parse(json);
        var entries = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.EnumerateArray().ToArray()
            : new[] { document.RootElement };
        return entries.Select(item => new UwpPackageModel
        {
            Name = Read(item, "Name"),
            PackageFullName = Read(item, "PackageFullName"),
            PackageFamilyName = Read(item, "PackageFamilyName"),
            Publisher = Read(item, "Publisher"),
            Version = Read(item, "Version"),
            InstallLocation = Read(item, "InstallLocation"),
            ProvisionedPackageName = Read(item, "ProvisionedPackageName"),
            PackagePath = Read(item, "PackagePath"),
            IsInstalledForCurrentUser = ReadBool(item, "IsInstalledForCurrentUser"),
            IsProvisioned = ReadBool(item, "IsProvisioned"),
            IsSystemComponent = ReadBool(item, "IsSystemComponent")
        }).Where(item => !string.IsNullOrWhiteSpace(item.Name))
          .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    });

    public static Task ApplyAsync(UwpPackageModel package, bool install) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(package);
        var name = Escape(package.Name);
        string script;
        if (install)
        {
            if (package.IsInstalledForCurrentUser) return;
            if (!string.IsNullOrWhiteSpace(package.PackagePath))
            {
                var path = Escape(package.PackagePath);
                script = $"$p='{path}'; if (Test-Path -LiteralPath $p -PathType Container) {{ $m=Join-Path $p 'AppxManifest.xml'; if (-not (Test-Path -LiteralPath $m)) {{ throw 'Манифест пакета Windows не найден.' }}; Add-AppxPackage -DisableDevelopmentMode -Register $m -ErrorAction Stop }} elseif ((Test-Path -LiteralPath $p -PathType Leaf) -and $p.EndsWith('.xml',[StringComparison]::OrdinalIgnoreCase)) {{ Add-AppxPackage -DisableDevelopmentMode -Register $p -ErrorAction Stop }} elseif (Test-Path -LiteralPath $p -PathType Leaf) {{ Add-AppxPackage -Path $p -ErrorAction Stop }} else {{ throw 'Пакетный файл Windows не найден.' }}";
            }
            else if (!string.IsNullOrWhiteSpace(package.PackageFamilyName))
            {
                var family = Escape(package.PackageFamilyName);
                script = $"Add-AppxPackage -RegisterByFamilyName -MainPackage '{family}' -ErrorAction Stop";
            }
            else if (!string.IsNullOrWhiteSpace(package.InstallLocation))
            {
                var location = Escape(package.InstallLocation);
                script = $"$m=Join-Path '{location}' 'AppxManifest.xml'; if (-not (Test-Path -LiteralPath $m)) {{ throw 'Манифест установленного пакета не найден.' }}; Add-AppxPackage -DisableDevelopmentMode -Register $m -ErrorAction Stop";
            }
            else throw new InvalidOperationException("Windows не сохранила локальный пакет для переустановки. Установите приложение через Microsoft Store.");
        }
        else
        {
            if (!package.CanRemove) throw new InvalidOperationException("Этот системный компонент нельзя удалить из HeroTweaker.");
            var provisioned = package.IsProvisioned && !string.IsNullOrWhiteSpace(package.ProvisionedPackageName)
                ? $"; $prov=Get-AppxProvisionedPackage -Online | Where-Object {{ $_.PackageName -eq '{Escape(package.ProvisionedPackageName)}' }}; if ($prov) {{ Remove-AppxProvisionedPackage -Online -PackageName $prov.PackageName -ErrorAction Stop | Out-Null }}"
                : string.Empty;
            script = $"$p=Get-AppxPackage -Name '{name}'; if ($p) {{ Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop }}{provisioned}; if (-not $p -and -not $prov) {{ throw 'Пакет уже отсутствует в текущем профиле и образе Windows.' }}";
        }
        RunPowerShell(script);
    });

    public static Task<IReadOnlyList<UwpResidueModel>> FindResidualsAsync(UwpPackageModel package) => Task.Run<IReadOnlyList<UwpResidueModel>>(() =>
    {
        ArgumentNullException.ThrowIfNull(package);
        var results = new List<UwpResidueModel>();
        var family = package.PackageFamilyName.Trim();
        if (!string.IsNullOrWhiteSpace(family))
        {
            var packagesRoot = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
            var dataPath = Path.GetFullPath(Path.Combine(packagesRoot, family));
            if (IsChildPath(packagesRoot, dataPath) && Directory.Exists(dataPath))
                results.Add(new UwpResidueModel { Id = "folder:" + dataPath, PackageName = package.Name, Path = dataPath, Kind = "Данные приложения", Description = "Локальные настройки, кэш и данные текущего пользователя" });
        }

        var registryNames = new[] { package.Name, family }.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        foreach (var root in new[] { "Software", "Software\\Classes" })
        foreach (var name in registryNames)
        {
            var subKey = $@"{root}\{name}";
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(subKey);
                if (key != null)
                    results.Add(new UwpResidueModel
                    {
                        Id = $"registry:{hive}:{view}:{subKey}",
                        PackageName = package.Name,
                        Path = $@"{hive}\{subKey}" + (view == RegistryView.Registry32 ? " (32-bit)" : string.Empty),
                        Kind = "Ключ реестра приложения",
                        Description = "Точное имя пакета или Package Family Name"
                    });
            }
            catch { }
        }

        var installLocation = package.InstallLocation;
        if (!string.IsNullOrWhiteSpace(installLocation))
        {
            try
            {
                using var servicesRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
                foreach (var serviceName in servicesRoot?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    try
                    {
                        using var serviceKey = servicesRoot!.OpenSubKey(serviceName);
                        var imagePath = Expand(serviceKey?.GetValue("ImagePath")?.ToString());
                        var serviceDll = Expand(serviceKey?.OpenSubKey("Parameters")?.GetValue("ServiceDll")?.ToString());
                        if (!IsInside(installLocation, imagePath) && !IsInside(installLocation, serviceDll)) continue;
                        results.Add(new UwpResidueModel { Id = "service:" + serviceName, PackageName = package.Name, Path = serviceName, Kind = "Фоновая служба пакета", Description = "Исполняемый файл службы расположен внутри каталога именно этого пакета" });
                    }
                    catch { }
                }
            }
            catch { }
        }
        return results;
    });

    public sealed record ResidualCleanupResult(int Removed, IReadOnlyList<string> Errors, string? BackupDirectory = null);

    public static Task<ResidualCleanupResult> RemoveResidualsAsync(UwpPackageModel package, IEnumerable<string> selectedIds) => Task.Run(() =>
    {
        if (package == null) throw new ArgumentNullException(nameof(package));
        var selected = selectedIds?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = FindResidualsAsync(package).GetAwaiter().GetResult();
        var removed = 0;
        var errors = new List<string>();
        string? backupDirectory = null;
        var backupIndex = 0;
        foreach (var item in candidates.Where(item => selected.Contains(item.Id)))
        {
            try
            {
                if (item.Id.StartsWith("folder:", StringComparison.Ordinal))
                {
                    var root = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
                    var target = Path.GetFullPath(item.Path);
                    if (!IsChildPath(root, target)) throw new InvalidOperationException("Путь данных пакета вышел за пределы папки Packages.");
                    if (Directory.Exists(target))
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                            target,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                else if (item.Id.StartsWith("registry:", StringComparison.Ordinal))
                {
                    var parts = item.Id.Split(new[] { ':' }, 4, StringSplitOptions.None);
                    if (parts.Length < 3 || !Enum.TryParse<RegistryHive>(parts[1], out var hive))
                        throw new InvalidOperationException("Некорректный идентификатор ключа реестра.");
                    var view = RegistryView.Registry64;
                    string subKey;
                    if (parts.Length == 4)
                    {
                        if (!Enum.TryParse(parts[2], out view))
                            throw new InvalidOperationException("Некорректное представление реестра.");
                        subKey = parts[3];
                    }
                    else
                    {
                        subKey = parts[2];
                    }
                    var allowed = new[] { package.Name, package.PackageFamilyName }
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .SelectMany(name => new[] { $@"Software\{name}", $@"Software\Classes\{name}" });
                    if (!allowed.Contains(subKey, StringComparer.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Ключ реестра не совпадает с точным именем выбранного пакета.");

                    backupDirectory ??= Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "HeroTweaker", "UwpCleanupBackups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    Directory.CreateDirectory(backupDirectory);
                    var backupFile = Path.Combine(backupDirectory, $"registry-{++backupIndex:D3}.reg");
                    var exportArgs = new List<string> { "export", $"{hive}\\{subKey}", backupFile, "/y" };
                    if (view == RegistryView.Registry32) exportArgs.Add("/reg:32");
                    var (regExitCode, regError) = RunReg(exportArgs);
                    if (regExitCode != 0)
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(regError)
                            ? $"reg.exe export завершился с кодом {regExitCode}."
                            : regError.Trim());

                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    baseKey.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
                }
                else if (item.Id.StartsWith("service:", StringComparison.Ordinal))
                {
                    var serviceName = item.Id["service:".Length..];
                    using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                    var imagePath = Expand(key?.GetValue("ImagePath")?.ToString());
                    var serviceDll = Expand(key?.OpenSubKey("Parameters")?.GetValue("ServiceDll")?.ToString());
                    if (string.IsNullOrWhiteSpace(package.InstallLocation) || (!IsInside(package.InstallLocation, imagePath) && !IsInside(package.InstallLocation, serviceDll)))
                        throw new InvalidOperationException("Служба больше не указывает на каталог выбранного пакета, поэтому удаление отменено.");
                    using (var controller = new ServiceController(serviceName))
                    {
                        try { if (controller.Status != ServiceControllerStatus.Stopped) { controller.Stop(); controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5)); } } catch { }
                    }
                    using var process = new Process { StartInfo = new ProcessStartInfo { FileName = "sc.exe", UseShellExecute = false, CreateNoWindow = true } };
                    process.StartInfo.ArgumentList.Add("delete");
                    process.StartInfo.ArgumentList.Add(serviceName);
                    if (!process.Start()) throw new InvalidOperationException("Не удалось запустить удаление службы.");
                    process.WaitForExit();
                    if (process.ExitCode != 0) throw new InvalidOperationException($"Не удалось удалить службу {serviceName} (код {process.ExitCode}).");
                }
                else
                {
                    continue;
                }
                removed++;
            }
            catch (Exception ex)
            {
                errors.Add($"{item.Kind} «{item.Path}»: {ex.Message}");
            }
        }
        return new ResidualCleanupResult(removed, errors, backupDirectory);
    });

    private static string Expand(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
        return path;
    }

    private static bool IsInside(string root, string candidate)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(candidate)) return false;
        var raw = candidate.Trim();
        string pathPart;
        if (raw.StartsWith('"'))
        {
            var closingQuote = raw.IndexOf('"', 1);
            pathPart = closingQuote > 1 ? raw[1..closingQuote] : raw.Trim('"');
        }
        else
        {
            var exeIndex = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            var dllIndex = raw.IndexOf(".dll", StringComparison.OrdinalIgnoreCase);
            var cut = -1;
            if (exeIndex >= 0) cut = exeIndex + 4;
            if (dllIndex >= 0 && (cut < 0 || dllIndex + 4 < cut)) cut = dllIndex + 4;
            pathPart = cut > 0 ? raw[..cut] : raw;
        }
        pathPart = Environment.ExpandEnvironmentVariables(pathPart.Trim());
        if (pathPart.StartsWith(@"\??\", StringComparison.Ordinal)) pathPart = pathPart[4..];
        if (pathPart.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            pathPart = Path.Combine(windows, pathPart[@"\SystemRoot\".Length..]);
        }
        try
        {
            var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(pathPart).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static (int ExitCode, string Error) RunReg(IEnumerable<string> arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "reg.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) return (-1, "Не удалось запустить reg.exe.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        return (process.ExitCode, string.IsNullOrWhiteSpace(stderr.Result) ? stdout.Result : stderr.Result);
    }

    private static bool IsChildPath(string root, string child)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(child).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    public static Task<IReadOnlyList<StoreCandidate>> SearchMicrosoftStoreAsync(string query) => Task.Run(() =>
    {
        if (string.IsNullOrWhiteSpace(query)) return (IReadOnlyList<StoreCandidate>)Array.Empty<StoreCandidate>();
        using var process = new Process { StartInfo = new ProcessStartInfo { FileName = "winget", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in new[] { "search", "--source", "msstore", "--query", query, "--count", "10", "--accept-source-agreements", "--disable-interactivity" })
            process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить WinGet. Установите или восстановите App Installer из Microsoft Store.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr.Result) ? $"Поиск Microsoft Store завершился с кодом {process.ExitCode}." : stderr.Result.Trim());

        var results = new List<StoreCandidate>();
        foreach (var line in stdout.Result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(line, @"^\s*(?<name>.+?)\s{2,}(?<id>[A-Z0-9]{8,})\s{2,}(?<version>\S+)(?:\s{2,}\S+)?\s*$", RegexOptions.IgnoreCase);
            if (!match.Success) continue;
            var candidate = new StoreCandidate(match.Groups["name"].Value.Trim(), match.Groups["id"].Value.Trim(), match.Groups["version"].Value.Trim());
            if (!results.Any(item => string.Equals(item.Id, candidate.Id, StringComparison.OrdinalIgnoreCase))) results.Add(candidate);
        }
        return (IReadOnlyList<StoreCandidate>)results.Take(10).ToArray();
    });

    public static Task InstallFromMicrosoftStoreAsync(string productId) => Task.Run(() =>
    {
        if (string.IsNullOrWhiteSpace(productId) || !Regex.IsMatch(productId, "^[A-Z0-9]{8,}$", RegexOptions.IgnoreCase))
            throw new ArgumentException("Идентификатор Microsoft Store выглядит некорректно.", nameof(productId));
        using var process = new Process { StartInfo = new ProcessStartInfo { FileName = "winget", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in new[] { "install", "--id", productId, "--exact", "--source", "msstore", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity" })
            process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить WinGet для установки из Microsoft Store.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr.Result) ? $"Установка из Microsoft Store завершилась с кодом {process.ExitCode}." : stderr.Result.Trim());
    });

    private static string RunPowerShell(string script)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("-NoLogo");
        process.StartInfo.ArgumentList.Add("-NoProfile");
        process.StartInfo.ArgumentList.Add("-NonInteractive");
        process.StartInfo.ArgumentList.Add("-Command");
        process.StartInfo.ArgumentList.Add(script);
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить PowerShell для управления UWP.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr.Result) ? $"PowerShell завершился с кодом {process.ExitCode}." : stderr.Result.Trim());
        return stdout.Result.Trim();
    }

    private static string Read(JsonElement item, string property) => item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    private static bool ReadBool(JsonElement item, string property) => item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
    private static string Escape(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
