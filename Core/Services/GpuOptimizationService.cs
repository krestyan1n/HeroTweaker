using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

/// <summary>
/// Безопасные переключатели GPU-уровня Windows: MPO, PCIe ASPM и мягкое отключение
/// задач телеметрии NVIDIA / AMD с сохранением исходного состояния для отката.
/// </summary>
public static class GpuOptimizationService
{
    private const string DwmKeyPath = @"SOFTWARE\Microsoft\Windows\Dwm";
    private const string MpoValueName = "OverlayTestMode";
    private const string NvTelemetryServiceName = "NvTelemetryContainer";
    private const string PcieSubGroup = "501a4d13-42af-4429-9fd1-a8218c268e20";
    private const string PcieSetting = "ee12f906-d277-404b-b6da-e5fa1a576df5";

    private static string StatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HeroTweaker", "gpu-tweaks.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static Task<GpuTweaksStateModel> GetStateAsync() => Task.Run(GetState);
    public static Task<(bool Success, string Message)> SetMpoAsync(bool disabled) => Task.Run(() => SetMpo(disabled));
    public static Task<(bool Success, string Message)> SetPcieAspmAsync(bool disabled) => Task.Run(() => SetPcieAspm(disabled));
    public static Task<(bool Success, string Message)> SetTelemetryAsync(string vendor, bool disabled) => Task.Run(() => SetTelemetry(vendor, disabled));

    private static GpuTweaksStateModel GetState()
    {
        var persisted = LoadState();
        var mpo = ReadMpoState();
        var (ac, dc) = ReadPcieAspmIndices();
        var inventory = ReadTelemetryInventory();

        var nvidiaItems = new List<GpuTelemetryItemModel>();
        foreach (var task in inventory.NvidiaTasks)
        {
            nvidiaItems.Add(new GpuTelemetryItemModel
            {
                Kind = "task",
                Path = task.Path,
                Name = task.Name,
                Active = task.Enabled,
                StateText = task.Enabled ? "задача включена" : "задача отключена"
            });
        }
        if (inventory.NvidiaService is { } svc)
        {
            nvidiaItems.Add(new GpuTelemetryItemModel
            {
                Kind = "service",
                Name = svc.Name,
                Active = svc.Running || svc.Start != 4,
                StateText = svc.Start == 4 ? "служба отключена" : svc.Running ? "служба работает" : "служба остановлена"
            });
        }

        var amdItems = inventory.AmdTasks.Select(task => new GpuTelemetryItemModel
        {
            Kind = "task",
            Path = task.Path,
            Name = task.Name,
            Active = task.Enabled,
            StateText = task.Enabled ? "задача включена" : "задача отключена"
        }).ToList();

        return new GpuTweaksStateModel
        {
            MpoDisabled = mpo.Exists && mpo.Value == 5,
            PcieAspmDisabled = ac == 0 && dc == 0,
            PcieAspmSummary = ac.HasValue && dc.HasValue
                ? $"Текущая схема питания: AC — {AspmLabel(ac.Value)}, DC — {AspmLabel(dc.Value)}"
                : "Не удалось прочитать параметр PCI Express текущей схемы питания.",
            HasNvidiaTelemetry = nvidiaItems.Count > 0,
            NvidiaTelemetryDisabled = persisted.NvidiaTelemetryDisabled,
            NvidiaTelemetryItems = nvidiaItems,
            HasAmdTelemetry = amdItems.Count > 0,
            AmdTelemetryDisabled = persisted.AmdTelemetryDisabled,
            AmdTelemetryItems = amdItems
        };
    }

    private static (bool Success, string Message) SetMpo(bool disabled)
    {
        var state = LoadState();
        using var key = Registry.LocalMachine.CreateSubKey(DwmKeyPath, writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть раздел реестра DWM.");

        if (disabled)
        {
            var current = ReadMpoState();
            if (!(current.Exists && current.Value == 5))
            {
                state.MpoOriginalExists = current.Exists;
                state.MpoOriginalValue = current.Value;
            }
            key.SetValue(MpoValueName, 5, RegistryValueKind.DWord);
            state.MpoDisabled = true;
            SaveState(state);
            return (true, "MPO отключён. Перезапустите Проводник или перезагрузите Windows для применения.");
        }

        if (state.MpoOriginalExists == true && state.MpoOriginalValue.HasValue)
            key.SetValue(MpoValueName, state.MpoOriginalValue.Value, RegistryValueKind.DWord);
        else
            key.DeleteValue(MpoValueName, throwOnMissingValue: false);

        state.MpoDisabled = false;
        state.MpoOriginalExists = null;
        state.MpoOriginalValue = null;
        SaveState(state);
        return (true, "MPO возвращён в исходное состояние. Перезапустите Проводник или перезагрузите Windows.");
    }

    private static (bool Success, string Message) SetPcieAspm(bool disabled)
    {
        var state = LoadState();
        var (ac, dc) = ReadPcieAspmIndices();

        if (disabled)
        {
            if (ac.HasValue && dc.HasValue && !(ac == 0 && dc == 0))
            {
                state.PcieOriginalAc = ac;
                state.PcieOriginalDc = dc;
            }
            ApplyPcieAspm(0, 0);
            state.PcieAspmDisabled = true;
            SaveState(state);
            return (true, "PCIe ASPM отключён для текущей схемы питания. Изменение применяется сразу, может потребоваться перезагрузка.");
        }

        int restoreAc = state.PcieOriginalAc ?? 1;
        int restoreDc = state.PcieOriginalDc ?? 1;
        ApplyPcieAspm(restoreAc, restoreDc);
        state.PcieAspmDisabled = false;
        state.PcieOriginalAc = null;
        state.PcieOriginalDc = null;
        SaveState(state);
        return (true, "PCIe ASPM восстановлен для текущей схемы питания.");
    }

    private static (bool Success, string Message) SetTelemetry(string vendor, bool disabled)
    {
        bool isNvidia = string.Equals(vendor, "nvidia", StringComparison.OrdinalIgnoreCase);
        bool isAmd = string.Equals(vendor, "amd", StringComparison.OrdinalIgnoreCase);
        if (!isNvidia && !isAmd) return (false, "Неизвестный производитель GPU.");

        var persisted = LoadState();
        var inventory = ReadTelemetryInventory();
        var vendorName = isNvidia ? "NVIDIA" : "AMD";

        if (disabled)
        {
            var storedTasks = new List<PersistedTask>();
            var tasksToDisable = isNvidia
                ? inventory.NvidiaTasks.Where(task => task.Enabled).ToList()
                : inventory.AmdTasks.Where(task => task.Enabled).ToList();
            foreach (var task in tasksToDisable)
            {
                if (ChangeScheduledTask(task, disable: true))
                    storedTasks.Add(new PersistedTask { Path = task.Path, Name = task.Name });
            }

            PersistedService? storedService = null;
            if (isNvidia && inventory.NvidiaService is { } svc)
            {
                storedService = new PersistedService
                {
                    Name = svc.Name,
                    OriginalStart = svc.Start,
                    WasRunning = svc.Running
                };
                DisableNvidiaTelemetryService(svc.Name);
            }

            if (storedTasks.Count == 0 && storedService == null)
                return (false, $"Активные компоненты телеметрии {vendorName} не найдены — возможно, они уже отключены.");

            if (isNvidia)
            {
                persisted.NvidiaTelemetryDisabled = true;
                persisted.NvidiaTasks = storedTasks;
                persisted.NvidiaService = storedService;
            }
            else
            {
                persisted.AmdTelemetryDisabled = true;
                persisted.AmdTasks = storedTasks;
            }
            SaveState(persisted);
            int count = storedTasks.Count + (storedService != null ? 1 : 0);
            return (true, $"Телеметрия {vendorName} мягко отключена (компонентов: {count}). Исходное состояние сохранено для отката.");
        }

        var tasksToRestore = isNvidia ? persisted.NvidiaTasks : persisted.AmdTasks;
        foreach (var task in tasksToRestore)
            ChangeScheduledTask(new TelemetryTaskInfo(task.Path, task.Name, false, "Disabled"), disable: false);

        if (isNvidia && persisted.NvidiaService is { } serviceState)
            RestoreNvidiaTelemetryService(serviceState);

        if (isNvidia)
        {
            persisted.NvidiaTelemetryDisabled = false;
            persisted.NvidiaTasks = new List<PersistedTask>();
            persisted.NvidiaService = null;
        }
        else
        {
            persisted.AmdTelemetryDisabled = false;
            persisted.AmdTasks = new List<PersistedTask>();
        }
        SaveState(persisted);
        return (true, $"Телеметрия {vendorName} возвращена в исходное состояние.");
    }

    private static (bool Exists, int Value) ReadMpoState()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(DwmKeyPath);
            if (key?.GetValue(MpoValueName) is int value) return (true, value);
        }
        catch { }
        return (false, 0);
    }

    private static (int? Ac, int? Dc) ReadPcieAspmIndices()
    {
        try
        {
            var (exitCode, output, _) = RunProcess("powercfg.exe",
                "/q", "SCHEME_CURRENT", PcieSubGroup, PcieSetting);
            if (exitCode != 0) return (null, null);
            var matches = Regex.Matches(output, "0x([0-9a-fA-F]{1,8})");
            if (matches.Count < 2) return (null, null);
            int ac = Convert.ToInt32(matches[^2].Groups[1].Value, 16);
            int dc = Convert.ToInt32(matches[^1].Groups[1].Value, 16);
            return (ac, dc);
        }
        catch { return (null, null); }
    }

    private static void ApplyPcieAspm(int ac, int dc)
    {
        var acResult = RunProcess("powercfg.exe", "/setacvalueindex", "SCHEME_CURRENT", PcieSubGroup, PcieSetting, ac.ToString());
        if (acResult.ExitCode != 0) throw new InvalidOperationException("Не удалось изменить PCIe ASPM для питания от сети: " + acResult.Error.Trim());
        var dcResult = RunProcess("powercfg.exe", "/setdcvalueindex", "SCHEME_CURRENT", PcieSubGroup, PcieSetting, dc.ToString());
        if (dcResult.ExitCode != 0) throw new InvalidOperationException("Не удалось изменить PCIe ASPM для питания от батареи: " + dcResult.Error.Trim());
        var activeResult = RunProcess("powercfg.exe", "/setactive", "SCHEME_CURRENT");
        if (activeResult.ExitCode != 0) throw new InvalidOperationException("Не удалось применить схему питания: " + activeResult.Error.Trim());
    }

    private static string AspmLabel(int value) => value switch
    {
        0 => "выключено",
        1 => "умеренное энергосбережение",
        2 => "максимальное энергосбережение",
        _ => $"значение {value}"
    };

    private static TelemetryInventory ReadTelemetryInventory()
    {
        const string script = """
$ErrorActionPreference = 'SilentlyContinue'
$tasks = @(Get-ScheduledTask | Where-Object {
  $n = [string]$_.TaskName
  $p = [string]$_.TaskPath
  ($n -match '^(NvTmMon|NvTmRep|NvTmRepOnLogon)$') -or ($n -like 'NvTelemetry*') -or
  (($n -match 'AMD') -and ($n -match 'User Experience|AUEP|Telemetry')) -or
  (($p -match 'AMD') -and ($n -match 'User Experience|AUEP|Telemetry'))
} | ForEach-Object {
  $state = [string]$_.State
  [pscustomobject]@{ path = [string]$_.TaskPath; name = [string]$_.TaskName; enabled = ($state -ne 'Disabled'); state = $state }
})
$svc = Get-Service -Name 'NvTelemetryContainer' -ErrorAction SilentlyContinue
$svcInfo = $null
if ($svc) {
  $start = 4
  try { $start = [int](Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\NvTelemetryContainer' -ErrorAction Stop).Start } catch {}
  $svcInfo = [pscustomobject]@{ name = 'NvTelemetryContainer'; running = ([string]$svc.Status -eq 'Running'); start = $start }
}
[pscustomobject]@{ tasks = @($tasks); nvidiaService = $svcInfo } | ConvertTo-Json -Depth 5 -Compress
""";
        var json = RunPowerShell(script);
        var nvidia = new List<TelemetryTaskInfo>();
        var amd = new List<TelemetryTaskInfo>();
        TelemetryServiceInfo? nvidiaService = null;
        if (string.IsNullOrWhiteSpace(json)) return new TelemetryInventory(nvidia, amd, null);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("tasks", out var tasksElement) && tasksElement.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
        {
            IEnumerable<JsonElement> items = tasksElement.ValueKind == JsonValueKind.Array
                ? tasksElement.EnumerateArray()
                : new[] { tasksElement };
            foreach (var item in items)
            {
                string path = JsonString(item, "path");
                string name = JsonString(item, "name");
                bool enabled = item.TryGetProperty("enabled", out var enabledElement) && enabledElement.ValueKind == JsonValueKind.True;
                string state = JsonString(item, "state");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var info = new TelemetryTaskInfo(path, name, enabled, state);
                if (name.StartsWith("NvTm", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("NvTelemetry", StringComparison.OrdinalIgnoreCase))
                {
                    nvidia.Add(info);
                }
                else if ((name.Contains("User Experience", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("AUEP", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("Telemetry", StringComparison.OrdinalIgnoreCase)) &&
                         (path.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("AMD", StringComparison.OrdinalIgnoreCase)))
                {
                    amd.Add(info);
                }
            }
        }

        if (root.TryGetProperty("nvidiaService", out var svcElement) && svcElement.ValueKind == JsonValueKind.Object)
        {
            string name = JsonString(svcElement, "name");
            bool running = svcElement.TryGetProperty("running", out var runningElement) && runningElement.ValueKind == JsonValueKind.True;
            int start = svcElement.TryGetProperty("start", out var startElement) && startElement.TryGetInt32(out var parsedStart) ? parsedStart : 4;
            if (!string.IsNullOrWhiteSpace(name))
                nvidiaService = new TelemetryServiceInfo(name, running, start);
        }

        return new TelemetryInventory(
            nvidia.OrderBy(task => task.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            amd.OrderBy(task => task.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            nvidiaService);
    }

    private static bool ChangeScheduledTask(TelemetryTaskInfo task, bool disable)
    {
        string fullName = string.IsNullOrWhiteSpace(task.Path)
            ? "\\" + task.Name
            : task.Path.TrimEnd('\\') + "\\" + task.Name;
        var result = RunProcess("schtasks.exe", "/Change", "/TN", fullName, disable ? "/DISABLE" : "/ENABLE");
        return result.ExitCode == 0;
    }

    private static void DisableNvidiaTelemetryService(string serviceName)
    {
        try { using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName, writable: true); key?.SetValue("Start", 4, RegistryValueKind.DWord); } catch { }
        RunProcess("sc.exe", "stop", serviceName);
    }

    private static void RestoreNvidiaTelemetryService(PersistedService service)
    {
        try { using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service.Name, writable: true); key?.SetValue("Start", service.OriginalStart, RegistryValueKind.DWord); } catch { }
        if (service.WasRunning) RunProcess("sc.exe", "start", service.Name);
    }

    private static PersistedState LoadState()
    {
        try
        {
            if (!File.Exists(StatePath)) return new PersistedState();
            var json = File.ReadAllText(StatePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<PersistedState>(json, JsonOptions) ?? new PersistedState();
        }
        catch { return new PersistedState(); }
    }

    private static void SaveState(PersistedState state)
    {
        try
        {
            string directory = Path.GetDirectoryName(StatePath)!;
            Directory.CreateDirectory(directory);
            string tempPath = StatePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false));
            if (File.Exists(StatePath)) File.Replace(tempPath, StatePath, null, ignoreMetadataErrors: true);
            else File.Move(tempPath, StatePath);
        }
        catch { }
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
                RedirectStandardError = true
            }
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script })
            process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new InvalidOperationException("Не удалось запустить PowerShell.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(output, error);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error.Result) ? $"PowerShell завершился с кодом {process.ExitCode}." : error.Result.Trim());
        return output.Result.Trim();
    }

    private static (int ExitCode, string Output, string Error) RunProcess(string fileName, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) return (-1, string.Empty, $"Не удалось запустить {fileName}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(output, error);
        return (process.ExitCode, output.Result, error.Result);
    }

    private static string JsonString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private sealed record TelemetryInventory(List<TelemetryTaskInfo> NvidiaTasks, List<TelemetryTaskInfo> AmdTasks, TelemetryServiceInfo? NvidiaService);
    private sealed record TelemetryTaskInfo(string Path, string Name, bool Enabled, string State);
    private sealed record TelemetryServiceInfo(string Name, bool Running, int Start);

    private sealed class PersistedState
    {
        public bool MpoDisabled { get; set; }
        public bool? MpoOriginalExists { get; set; }
        public int? MpoOriginalValue { get; set; }
        public bool PcieAspmDisabled { get; set; }
        public int? PcieOriginalAc { get; set; }
        public int? PcieOriginalDc { get; set; }
        public bool NvidiaTelemetryDisabled { get; set; }
        public List<PersistedTask> NvidiaTasks { get; set; } = new();
        public PersistedService? NvidiaService { get; set; }
        public bool AmdTelemetryDisabled { get; set; }
        public List<PersistedTask> AmdTasks { get; set; } = new();
    }

    private sealed class PersistedTask
    {
        public string Path { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    private sealed class PersistedService
    {
        public string Name { get; set; } = string.Empty;
        public int OriginalStart { get; set; } = 4;
        public bool WasRunning { get; set; }
    }
}
