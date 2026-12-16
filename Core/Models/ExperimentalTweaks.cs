using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Interfaces;

namespace HeroTweaker.Core.Models;

public sealed class HpetPlatformClockTweak : ITweak
{
    public const string BcdElement = "useplatformclock";

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }

    public HpetPlatformClockTweak(string id, string name, string description, string category)
    {
        Id = id;
        Name = name;
        Description = description;
        Category = category;
    }

    public bool IsApplied()
    {
        try
        {
            var output = RunBcd("/enum", "{current}");
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(BcdElement, StringComparison.OrdinalIgnoreCase)) continue;
                if (trimmed.Length == BcdElement.Length) continue;
                if (!char.IsWhiteSpace(trimmed[BcdElement.Length])) continue;
                var value = trimmed[BcdElement.Length..].Trim();
                return value.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("True", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("Да", StringComparison.OrdinalIgnoreCase)
                    || value == "1";
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyAsync() => Task.Run(() => RunBcd("/set", "{current}", BcdElement, "true"));

    public Task RollbackAsync() => Task.Run(() =>
    {
        if (!IsApplied()) return;
        RunBcd("/deletevalue", "{current}", BcdElement);
    });

    private static string RunBcd(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "bcdedit.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить bcdedit.exe.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(10000);
        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("bcdedit.exe не завершился за отведённое время.");
        }
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(error) ? output : error;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(details)
                ? $"bcdedit.exe завершился с кодом {process.ExitCode}."
                : details.Trim());
        }
        return output.Trim();
    }
}

public sealed class TcpAllInterfacesLowLatencyTweak : ITweak
{
    public const string InterfacesPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    public static readonly string[] ValueNames = { "TcpAckFrequency", "TCPNoDelay", "TcpDelAckTicks" };
    public static readonly int[] TargetValues = { 1, 1, 0 };

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }

    public TcpAllInterfacesLowLatencyTweak(string id, string name, string description, string category)
    {
        Id = id;
        Name = name;
        Description = description;
        Category = category;
    }

    public bool IsApplied()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var root = baseKey.OpenSubKey(InterfacesPath);
            if (root == null) return false;
            var subKeyNames = root.GetSubKeyNames();
            if (subKeyNames.Length == 0) return false;

            foreach (var subKeyName in subKeyNames)
            {
                using var subKey = root.OpenSubKey(subKeyName);
                if (subKey == null) return false;
                for (var i = 0; i < ValueNames.Length; i++)
                {
                    if (subKey.GetValue(ValueNames[i]) is not int value || value != TargetValues[i])
                        return false;
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyAsync() => Task.Run(() =>
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var root = baseKey.OpenSubKey(InterfacesPath, writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть раздел сетевых интерфейсов TCP/IP.");
        var subKeyNames = root.GetSubKeyNames();
        if (subKeyNames.Length == 0)
            throw new InvalidOperationException("Сетевые интерфейсы TCP/IP не найдены.");

        foreach (var subKeyName in subKeyNames)
        {
            using var subKey = root.OpenSubKey(subKeyName, writable: true);
            if (subKey == null) continue;
            for (var i = 0; i < ValueNames.Length; i++)
                subKey.SetValue(ValueNames[i], TargetValues[i], RegistryValueKind.DWord);
        }
    });

    public Task RollbackAsync() => Task.Run(() =>
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var root = baseKey.OpenSubKey(InterfacesPath, writable: true);
            if (root == null) return;
            foreach (var subKeyName in root.GetSubKeyNames())
            {
                using var subKey = root.OpenSubKey(subKeyName, writable: true);
                if (subKey == null) continue;
                foreach (var valueName in ValueNames)
                    subKey.DeleteValue(valueName, throwOnMissingValue: false);
            }
        }
        catch { }
    });
}

public sealed class CoreParkingTweak : ITweak
{
    public const string ActiveSchemeSubKey = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    public const string ProcessorSubGroupGuid = "54533251-82be-4824-96c1-47b60b740d00";
    public const string CoreParkingSettingGuid = "0cc5b647-c1df-4637-891a-dec35c318583";
    private const int UnparkedCoresPercent = 100;

    private sealed class OriginalState
    {
        public string SchemeGuid { get; set; } = string.Empty;
        public int? AcSettingIndex { get; set; }
        public int? DcSettingIndex { get; set; }
    }

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }

    public CoreParkingTweak(string id, string name, string description, string category)
    {
        Id = id;
        Name = name;
        Description = description;
        Category = category;
    }

    private static string OriginalsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HeroTweaker",
        "experimental-originals.json");

    public static string? GetActiveSchemeGuid()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(ActiveSchemeSubKey);
            if (key?.GetValue("ActivePowerScheme") is string scheme && Guid.TryParse(scheme, out var parsed))
                return parsed.ToString();
        }
        catch { }

        try
        {
            var output = RunPowerCfg("/getactivescheme");
            var match = Regex.Match(output, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            if (match.Success) return match.Value.ToLowerInvariant();
        }
        catch { }

        return null;
    }

    public static string? GetActiveSchemeSettingSubKey(string? schemeGuid = null)
    {
        var scheme = string.IsNullOrWhiteSpace(schemeGuid) ? GetActiveSchemeGuid() : schemeGuid;
        return string.IsNullOrWhiteSpace(scheme)
            ? null
            : $@"{ActiveSchemeSubKey}\{scheme}\{ProcessorSubGroupGuid}\{CoreParkingSettingGuid}";
    }

    public bool IsApplied()
    {
        try
        {
            var subKeyPath = GetActiveSchemeSettingSubKey();
            if (string.IsNullOrWhiteSpace(subKeyPath)) return false;
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath);
            return key?.GetValue("ACSettingIndex") is int ac && ac == UnparkedCoresPercent
                && key.GetValue("DCSettingIndex") is int dc && dc == UnparkedCoresPercent;
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyAsync() => Task.Run(() =>
    {
        var scheme = GetActiveSchemeGuid()
            ?? throw new InvalidOperationException("Не удалось определить активную схему питания.");
        var subKeyPath = GetActiveSchemeSettingSubKey(scheme)!;
        var original = new OriginalState
        {
            SchemeGuid = scheme,
            AcSettingIndex = ReadSetting(subKeyPath, "ACSettingIndex"),
            DcSettingIndex = ReadSetting(subKeyPath, "DCSettingIndex")
        };
        SaveOriginalState(original);

        RunPowerCfg("/setacvalueindex", scheme, "SUB_PROCESSOR", CoreParkingSettingGuid, UnparkedCoresPercent.ToString(CultureInfo.InvariantCulture));
        RunPowerCfg("/setdcvalueindex", scheme, "SUB_PROCESSOR", CoreParkingSettingGuid, UnparkedCoresPercent.ToString(CultureInfo.InvariantCulture));
        RunPowerCfg("/setactive", scheme);
    });

    public Task RollbackAsync() => Task.Run(() =>
    {
        var original = LoadOriginalState();
        var scheme = original?.SchemeGuid;
        if (string.IsNullOrWhiteSpace(scheme)) scheme = GetActiveSchemeGuid();
        if (string.IsNullOrWhiteSpace(scheme)) return;

        var subKeyPath = GetActiveSchemeSettingSubKey(scheme)!;
        if (original?.AcSettingIndex is int ac)
            RunPowerCfg("/setacvalueindex", scheme, "SUB_PROCESSOR", CoreParkingSettingGuid, ac.ToString(CultureInfo.InvariantCulture));
        else
            DeleteSettingValue(subKeyPath, "ACSettingIndex");

        if (original?.DcSettingIndex is int dc)
            RunPowerCfg("/setdcvalueindex", scheme, "SUB_PROCESSOR", CoreParkingSettingGuid, dc.ToString(CultureInfo.InvariantCulture));
        else
            DeleteSettingValue(subKeyPath, "DCSettingIndex");

        RunPowerCfg("/setactive", scheme);
        ClearOriginalState();
    });

    private static int? ReadSetting(string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath);
            return key?.GetValue(valueName) is int value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteSettingValue(string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath, writable: true);
            key?.DeleteValue(valueName, throwOnMissingValue: false);
        }
        catch { }
    }

    private static Dictionary<string, OriginalState> LoadOriginals()
    {
        try
        {
            if (!File.Exists(OriginalsPath)) return new Dictionary<string, OriginalState>(StringComparer.OrdinalIgnoreCase);
            var json = File.ReadAllText(OriginalsPath);
            return JsonSerializer.Deserialize<Dictionary<string, OriginalState>>(json)
                ?? new Dictionary<string, OriginalState>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, OriginalState>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private OriginalState? LoadOriginalState()
    {
        var originals = LoadOriginals();
        return originals.TryGetValue(Id, out var state) ? state : null;
    }

    private void SaveOriginalState(OriginalState state)
    {
        var originals = LoadOriginals();
        originals[Id] = state;
        Directory.CreateDirectory(Path.GetDirectoryName(OriginalsPath)!);
        File.WriteAllText(OriginalsPath, JsonSerializer.Serialize(originals, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void ClearOriginalState()
    {
        var originals = LoadOriginals();
        if (!originals.Remove(Id)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OriginalsPath)!);
            File.WriteAllText(OriginalsPath, JsonSerializer.Serialize(originals, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private static string RunPowerCfg(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powercfg.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить powercfg.exe.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(10000);
        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("powercfg.exe не завершился за отведённое время.");
        }
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(error) ? output : error;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(details)
                ? $"powercfg.exe завершился с кодом {process.ExitCode}."
                : details.Trim());
        }
        return output.Trim();
    }
}
