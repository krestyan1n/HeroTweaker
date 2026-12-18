using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public static class BitLockerService
{
    private static string RemovalCompletionFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HeroTweaker", "bitlocker-removal.completed");

    public static bool IsRemovalCompleted()
    {
        try { return File.Exists(RemovalCompletionFile); }
        catch { return false; }
    }

    public static void ClearRemovalCompletion()
    {
        try { if (File.Exists(RemovalCompletionFile)) File.Delete(RemovalCompletionFile); }
        catch { }
    }

    public static Task<BitLockerStatusModel> GetOsVolumeStatusAsync() => Task.Run(() =>
    {
        const string script = """
$ErrorActionPreference = 'Stop'
$featureState = ''
try {
  $feature = Get-WindowsOptionalFeature -Online -FeatureName BitLocker -ErrorAction Stop
  if ($feature) { $featureState = [string]$feature.State }
} catch {}
$module = Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue
if (-not $module) {
  $message = ''
  if ($featureState -and $featureState -notin @('DisabledWithPayloadRemoved', 'RemovePending', 'Disabled')) {
    $message = 'Модуль управления BitLocker недоступен в этой редакции Windows.'
  }
  [pscustomobject]@{
    ModuleAvailable = $false
    FeatureState = $featureState
    Error = $message
    MountPoint = ''
    VolumeStatus = ''
    ProtectionStatus = ''
    EncryptionMethod = ''
    EncryptionPercentage = 0
    IsEncrypted = $false
    IsProtectionOn = $false
    IsDecryptionInProgress = $false
    Volumes = @()
  } | ConvertTo-Json -Depth 5 -Compress
  exit 0
}
$volumes = @(Get-BitLockerVolume -ErrorAction Stop | ForEach-Object {
  $percentage = [int]$_.EncryptionPercentage
  $volumeStatus = [string]$_.VolumeStatus
  $protection = [string]$_.ProtectionStatus
  [pscustomobject]@{
    MountPoint = [string]$_.MountPoint
    VolumeType = [string]$_.VolumeType
    VolumeStatus = $volumeStatus
    ProtectionStatus = $protection
    EncryptionMethod = [string]$_.EncryptionMethod
    EncryptionPercentage = $percentage
    IsEncrypted = ($percentage -gt 0 -or $volumeStatus -ne 'FullyDecrypted')
    IsProtectionOn = ($protection -eq 'On')
    IsDecryptionInProgress = ($volumeStatus -eq 'DecryptionInProgress')
  }
})
$os = $volumes | Where-Object { [string]$_.VolumeType -eq 'OperatingSystem' -or [string]$_.MountPoint -eq $env:SystemDrive } | Select-Object -First 1
if (-not $os) { $os = $volumes | Select-Object -First 1 }
$mountPoint = ''; $volumeStatus = ''; $protectionStatus = ''; $encryptionMethod = ''; $encryptionPercentage = 0
$isEncrypted = $false; $isProtectionOn = $false; $isDecryptionInProgress = $false
if ($os) {
  $mountPoint = [string]$os.MountPoint
  $volumeStatus = [string]$os.VolumeStatus
  $protectionStatus = [string]$os.ProtectionStatus
  $encryptionMethod = [string]$os.EncryptionMethod
  $encryptionPercentage = [int]$os.EncryptionPercentage
  $isEncrypted = [bool]$os.IsEncrypted
  $isProtectionOn = [bool]$os.IsProtectionOn
  $isDecryptionInProgress = [bool]$os.IsDecryptionInProgress
}
[pscustomobject]@{
  ModuleAvailable = $true
  FeatureState = $featureState
  Error = ''
  MountPoint = $mountPoint
  VolumeStatus = $volumeStatus
  ProtectionStatus = $protectionStatus
  EncryptionMethod = $encryptionMethod
  EncryptionPercentage = $encryptionPercentage
  IsEncrypted = $isEncrypted
  IsProtectionOn = $isProtectionOn
  IsDecryptionInProgress = $isDecryptionInProgress
  Volumes = @($volumes)
} | ConvertTo-Json -Depth 5 -Compress
""";
        var json = RunPowerShell(script);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var volumes = new List<BitLockerVolumeStatusModel>();
        if (root.TryGetProperty("Volumes", out var volumesElement))
        {
            if (volumesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in volumesElement.EnumerateArray())
                    volumes.Add(ParseVolume(item));
            }
            else if (volumesElement.ValueKind == JsonValueKind.Object)
            {
                volumes.Add(ParseVolume(volumesElement));
            }
        }

        return new BitLockerStatusModel
        {
            ModuleAvailable = ReadBool(root, "ModuleAvailable"),
            FeatureState = ReadString(root, "FeatureState"),
            Error = ReadString(root, "Error"),
            MountPoint = ReadString(root, "MountPoint"),
            VolumeStatus = ReadString(root, "VolumeStatus"),
            ProtectionStatus = ReadString(root, "ProtectionStatus"),
            EncryptionMethod = ReadString(root, "EncryptionMethod"),
            EncryptionPercentage = ReadInt(root, "EncryptionPercentage"),
            IsEncrypted = ReadBool(root, "IsEncrypted"),
            IsProtectionOn = ReadBool(root, "IsProtectionOn"),
            IsDecryptionInProgress = ReadBool(root, "IsDecryptionInProgress"),
            Volumes = volumes,
        };
    });

    public static async Task LaunchFullRemovalConsoleAsync()
    {
        var status = await GetOsVolumeStatusAsync();
        if (!string.IsNullOrWhiteSpace(status.Error))
            throw new InvalidOperationException(status.Error);
        if (status.IsFeatureRemoved)
            throw new InvalidOperationException("Компонент BitLocker уже удалён из Windows.");
        if (status.IsRemovalPending)
            throw new InvalidOperationException("Удаление компонента BitLocker уже запланировано. Перезагрузите Windows для завершения.");
        if (!status.ModuleAvailable)
            throw new InvalidOperationException("Модуль управления BitLocker недоступен в этой редакции Windows.");
        if (status.HasUnsupportedProtectedVolumes)
        {
            var blocked = status.Volumes
                .Where(volume => !volume.IsFixedVolume && volume.HasProtectionOrEncryption)
                .Select(volume => $"{volume.MountPoint} ({volume.VolumeType})");
            throw new InvalidOperationException(
                "Обнаружены зашифрованные или защищённые тома других типов: " + string.Join(", ", blocked) +
                ". Расшифруйте их вручную и отключите съёмные диски. Удаление BitLocker остановлено, чтобы не потерять доступ к данным.");
        }

        ClearRemovalCompletion();
        const string scriptTemplate = """
$ErrorActionPreference = 'Stop'
$completionFile = '__COMPLETION_FILE__'
$Host.UI.RawUI.WindowTitle = 'HeroTweaker | Полное удаление BitLocker'
Write-Host 'HeroTweaker — полное удаление BitLocker из Windows' -ForegroundColor Cyan
Write-Host 'Сначала будут расшифрованы все фиксированные тома, затем удалён компонент Windows.'
Write-Host 'TPM, загрузчик и пользовательские файлы не изменяются. Не выключайте питание.' -ForegroundColor Yellow
Write-Host ''
function Invoke-HeroBitLockerRemoval {
  $fixedTypes = @('OperatingSystem', 'Data', 'FixedData')
  $feature = Get-WindowsOptionalFeature -Online -FeatureName BitLocker -ErrorAction Stop
  if ($feature.State -eq 'DisabledWithPayloadRemoved') {
    Write-Host 'Компонент BitLocker уже полностью удалён.' -ForegroundColor Green
    return
  }
  if ($feature.State -in @('RemovePending', 'DisablePending')) {
    Write-Host 'Удаление компонента BitLocker уже запланировано. Перезагрузите Windows.' -ForegroundColor Yellow
    return
  }
  $module = Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue
  if (-not $module) { throw 'Модуль управления BitLocker недоступен в этой редакции Windows.' }
  $volumes = @(Get-BitLockerVolume -ErrorAction Stop)
  $blocked = @($volumes | Where-Object {
    $fixedTypes -notcontains [string]$_.VolumeType -and (
      ([int]$_.EncryptionPercentage -gt 0) -or
      ([string]$_.VolumeStatus -ne 'FullyDecrypted') -or
      ([string]$_.ProtectionStatus -eq 'On') -or
      ([string]$_.VolumeStatus -eq 'DecryptionInProgress')
    )
  })
  if ($blocked.Count -gt 0) {
    $names = ($blocked | ForEach-Object { [string]$_.MountPoint + ' (' + [string]$_.VolumeType + ')' }) -join ', '
    throw ('Обнаружены зашифрованные или защищённые тома других типов: ' + $names + '. Расшифруйте их вручную и отключите съёмные диски. Удаление компонента остановлено.')
  }
  $fixed = @($volumes | Where-Object { $fixedTypes -contains [string]$_.VolumeType })
  foreach ($v in $fixed) {
    $mountPoint = [string]$v.MountPoint
    if ([string]::IsNullOrWhiteSpace($mountPoint)) { throw 'У фиксированного тома не определена буква; удаление остановлено.' }
    $volumeStatus = [string]$v.VolumeStatus
    $percentage = [int]$v.EncryptionPercentage
    $protection = [string]$v.ProtectionStatus
    if ($volumeStatus -eq 'FullyDecrypted' -and $percentage -eq 0 -and $protection -ne 'On') {
      Write-Host ('  ' + $mountPoint + ': уже расшифрован') -ForegroundColor DarkGray
      continue
    }
    if ($volumeStatus -eq 'DecryptionInProgress') {
      Write-Host ('  ' + $mountPoint + ': расшифровка уже идёт (' + $percentage + '% зашифровано)') -ForegroundColor Yellow
      continue
    }
    Write-Host ('  ' + $mountPoint + ': запускаю расшифровку...') -ForegroundColor Cyan
    Disable-BitLocker -MountPoint $mountPoint -Confirm:$false -ErrorAction Stop | Out-Null
  }
  while ($true) {
    Start-Sleep -Seconds 3
    $current = @(Get-BitLockerVolume -ErrorAction Stop)
    $pending = @($current | Where-Object {
      $fixedTypes -contains [string]$_.VolumeType -and (
        ([int]$_.EncryptionPercentage -gt 0) -or
        ([string]$_.VolumeStatus -ne 'FullyDecrypted') -or
        ([string]$_.ProtectionStatus -eq 'On')
      )
    })
    if ($pending.Count -eq 0) { break }
    $summary = ($pending | ForEach-Object { [string]$_.MountPoint + ': ' + [string]$_.VolumeStatus + ' (' + [int]$_.EncryptionPercentage + '% зашифровано)' }) -join ' | '
    $average = ($pending | ForEach-Object { [int]$_.EncryptionPercentage } | Measure-Object -Average).Average
    $done = [Math]::Max(0, [Math]::Min(100, [int](100 - $average)))
    Write-Progress -Activity 'Расшифровка BitLocker' -Status $summary -PercentComplete $done
  }
  Write-Progress -Activity 'Расшифровка BitLocker' -Completed
  $current = @(Get-BitLockerVolume -ErrorAction Stop)
  $remaining = @($current | Where-Object {
    $fixedTypes -contains [string]$_.VolumeType -and (
      ([int]$_.EncryptionPercentage -gt 0) -or
      ([string]$_.VolumeStatus -ne 'FullyDecrypted') -or
      ([string]$_.ProtectionStatus -eq 'On')
    )
  })
  if ($remaining.Count -gt 0) { throw 'Не все фиксированные тома расшифрованы полностью. Компонент BitLocker не удалён.' }
  $otherProtected = @($current | Where-Object {
    $fixedTypes -notcontains [string]$_.VolumeType -and (
      ([int]$_.EncryptionPercentage -gt 0) -or
      ([string]$_.VolumeStatus -ne 'FullyDecrypted') -or
      ([string]$_.ProtectionStatus -eq 'On') -or
      ([string]$_.VolumeStatus -eq 'DecryptionInProgress')
    )
  })
  if ($otherProtected.Count -gt 0) { throw 'Обнаружены защищённые тома других типов. Компонент BitLocker не удалён.' }
  Write-Host 'Все фиксированные тома полностью расшифрованы. Пробую удалить компонент BitLocker из Windows...' -ForegroundColor Cyan
  try {
    $result = Disable-WindowsOptionalFeature -Online -FeatureName BitLocker -Remove -NoRestart -ErrorAction Stop
    if ($result.RestartNeeded) {
      Write-Host 'Компонент BitLocker удалён. Перезагрузите Windows, чтобы завершить удаление.' -ForegroundColor Yellow
    } else {
      Write-Host 'Компонент BitLocker полностью удалён. Перезагрузка не требуется.' -ForegroundColor Green
    }
    Write-Host 'TPM, загрузчик и пользовательские файлы не изменялись.' -ForegroundColor Green
  } catch {
    $removalMessage = [string]$_.Exception.Message
    $removalHResult = ''
    try { $removalHResult = ('0x{0:X8}' -f $_.Exception.HResult) } catch {}
    if ($removalMessage -match '0x800f0813|CBS_E_INVALID_INSTALL_STATE|not selectable|недоступно для изменения' -or $removalHResult -eq '0x800F0813') {
      Write-Host 'ВНИМАНИЕ: компонент BitLocker нельзя удалить на этой сборке Windows.' -ForegroundColor Yellow
      Write-Host 'Windows считает его защищённым системным компонентом (CBS 0x800f0813: Update BitLocker is not selectable).' -ForegroundColor Yellow
      Write-Host 'Все фиксированные тома уже расшифрованы, защита BitLocker снята. Компонент Windows остаётся установленным; TPM, загрузчик и пользовательские файлы не изменялись.' -ForegroundColor Green
      return
    }
    throw
  }
}
try {
  Invoke-HeroBitLockerRemoval
} catch {
  Write-Host ('ОШИБКА: ' + $_.Exception.Message) -ForegroundColor Red
  Write-Host 'Компонент BitLocker не был удалён; уже расшифрованные тома остаются расшифрованными, система продолжит работать как прежде.' -ForegroundColor Yellow
} finally {
  try {
    $completionDir = Split-Path -Parent $completionFile
    if ($completionDir -and -not (Test-Path -LiteralPath $completionDir)) {
      New-Item -ItemType Directory -Force -Path $completionDir | Out-Null
    }
    Set-Content -LiteralPath $completionFile -Value 'completed' -Encoding UTF8
  } catch {}
}
Write-Host ''
Read-Host 'Нажмите Enter, чтобы закрыть окно'
""";
        var script = scriptTemplate.Replace("__COMPLETION_FILE__", RemovalCompletionFile.Replace("'", "''"));
        var executable = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = true,
                CreateNoWindow = false,
                WindowStyle = ProcessWindowStyle.Normal,
            }
        };
        var encodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        process.StartInfo.Arguments = $"-NoLogo -NoProfile -EncodedCommand {encodedScript}";
        if (!process.Start()) throw new InvalidOperationException("Не удалось открыть окно PowerShell для полного удаления BitLocker.");
    }

    private static BitLockerVolumeStatusModel ParseVolume(JsonElement root)
    {
        return new BitLockerVolumeStatusModel
        {
            MountPoint = ReadString(root, "MountPoint"),
            VolumeType = ReadString(root, "VolumeType"),
            VolumeStatus = ReadString(root, "VolumeStatus"),
            ProtectionStatus = ReadString(root, "ProtectionStatus"),
            EncryptionMethod = ReadString(root, "EncryptionMethod"),
            EncryptionPercentage = ReadInt(root, "EncryptionPercentage"),
            IsEncrypted = ReadBool(root, "IsEncrypted"),
            IsProtectionOn = ReadBool(root, "IsProtectionOn"),
            IsDecryptionInProgress = ReadBool(root, "IsDecryptionInProgress"),
        };
    }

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
                RedirectStandardError = true,
            }
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script })
            process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить PowerShell для управления BitLocker.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(output, error);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error.Result) ? $"Команда BitLocker завершилась с кодом {process.ExitCode}." : error.Result.Trim());
        return output.Result.Trim();
    }

    private static string ReadString(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    private static int ReadInt(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
    private static bool ReadBool(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
