using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models.Transactions;

namespace HeroTweaker.Core.Services;

public static class TransactionManager
{
    private static readonly string StorageDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HeroTweaker");

    private static readonly string HistoryFile = Path.Combine(StorageDir, "transactions.json");
    private static readonly string LegacyHistoryFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HeroEngineering", "HeroTweaker", "Audit", "history.json");
    private static readonly string LegacyImportMarker = Path.Combine(StorageDir, "legacy-history-imported.txt");
    private static readonly List<TransactionRecord> _history = new();
    private static readonly object _lock = new();
    private static readonly object _saveLock = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    static TransactionManager()
    {
        LoadHistory();
        ImportLegacyHistoryIfNeeded();
    }

    public static IReadOnlyList<TransactionRecord> GetHistory()
    {
        lock (_lock)
        {
            return _history.OrderByDescending(t => t.Timestamp).ToList();
        }
    }

    public static RegistrySnapshot? CreateRegistrySnapshot(RegistryHive hive, string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath);

            if (key == null)
            {
                return new RegistrySnapshot
                {
                    Hive = hive,
                    SubKeyPath = subKeyPath,
                    ValueName = valueName,
                    KeyExisted = false
                };
            }

            var kind = key.GetValueKind(valueName);
            var val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

            return new RegistrySnapshot
            {
                Hive = hive,
                SubKeyPath = subKeyPath,
                ValueName = valueName,
                OriginalValue = val,
                ValueKind = kind,
                KeyExisted = true
            };
        }
        catch
        {
            return new RegistrySnapshot
            {
                Hive = hive,
                SubKeyPath = subKeyPath,
                ValueName = valueName,
                KeyExisted = false
            };
        }
    }

    public static ServiceSnapshot? CreateServiceSnapshot(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            if (key == null) return null;

            int startMode = Convert.ToInt32(key.GetValue("Start", 3));
            ServiceControllerStatus status = ServiceControllerStatus.Stopped;

            try
            {
                using var sc = new ServiceController(serviceName);
                status = sc.Status;
            }
            catch { }

            return new ServiceSnapshot
            {
                ServiceName = serviceName,
                OriginalStartType = (ServiceStartMode)startMode,
                OriginalStatus = status
            };
        }
        catch
        {
            return null;
        }
    }

    public static BcdSnapshot? CreateBcdSnapshot(string element)
    {
        try
        {
            var output = RunBcdEdit("/enum", "{current}");
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(element, StringComparison.OrdinalIgnoreCase)) continue;
                if (trimmed.Length == element.Length || !char.IsWhiteSpace(trimmed[element.Length])) continue;
                var value = trimmed[element.Length..].Trim();
                if (value.Length == 0) continue;
                return new BcdSnapshot
                {
                    Element = element,
                    ValueExisted = true,
                    OriginalValue = value
                };
            }

            return new BcdSnapshot
            {
                Element = element,
                ValueExisted = false,
                OriginalValue = null
            };
        }
        catch
        {
            return null;
        }
    }

    public static async Task CommitTransactionAsync(TransactionRecord record)
    {
        if (record == null) return;

        lock (_lock)
        {
            _history.Insert(0, record);
        }

        await SaveHistoryAsync();
    }

    public static async Task<(bool Success, string Message)> RollbackTransactionAsync(Guid transactionId)
    {
        TransactionRecord? record;
        lock (_lock)
        {
            record = _history.FirstOrDefault(t => t.Id == transactionId);
        }

        if (record == null)
            return (false, "Транзакция не найдена в истории.");

        if (record.TweakId == "disk_clean" || record.Snapshots.Count == 0)
            return (false, "Данная операция очистки не подлежит откату.");

        try
        {
            foreach (var snapshot in record.Snapshots)
            {
                if (snapshot is RegistrySnapshot regSnap)
                {
                    RestoreRegistrySnapshot(regSnap);
                }
                else if (snapshot is ServiceSnapshot srvSnap)
                {
                    RestoreServiceSnapshot(srvSnap);
                }
                else if (snapshot is BcdSnapshot bcdSnap)
                {
                    RestoreBcdSnapshot(bcdSnap);
                }
            }

            lock (_lock)
            {
                _history.Remove(record);
            }

            await SaveHistoryAsync();
            return (true, $"Откат твика «{record.TweakName}» успешно выполнен.");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка отката: {ex.Message}");
        }
    }

    private static void RestoreRegistrySnapshot(RegistrySnapshot snap)
    {
        using var baseKey = RegistryKey.OpenBaseKey(snap.Hive, RegistryView.Registry64);

        if (!snap.KeyExisted)
        {
            try
            {
                using var key = baseKey.OpenSubKey(snap.SubKeyPath, writable: true);
                key?.DeleteValue(snap.ValueName, throwOnMissingValue: false);
            }
            catch { }
            return;
        }

        using var subKey = baseKey.CreateSubKey(snap.SubKeyPath, writable: true);
        if (subKey == null) return;

        if (snap.OriginalValue == null)
        {
            subKey.DeleteValue(snap.ValueName, throwOnMissingValue: false);
            return;
        }

        object valueToSet = snap.OriginalValue;

        if (snap.OriginalValue is JsonElement jsonElement)
        {
            valueToSet = snap.ValueKind switch
            {
                RegistryValueKind.DWord => jsonElement.ValueKind == JsonValueKind.Number ? jsonElement.GetInt32() : Convert.ToInt32(jsonElement.GetString()),
                RegistryValueKind.QWord => jsonElement.ValueKind == JsonValueKind.Number ? jsonElement.GetInt64() : Convert.ToInt64(jsonElement.GetString()),
                RegistryValueKind.String or RegistryValueKind.ExpandString => jsonElement.GetString() ?? string.Empty,
                _ => jsonElement.ToString()
            };
        }
        else
        {
            valueToSet = snap.ValueKind switch
            {
                RegistryValueKind.DWord => Convert.ToInt32(snap.OriginalValue),
                RegistryValueKind.QWord => Convert.ToInt64(snap.OriginalValue),
                RegistryValueKind.String or RegistryValueKind.ExpandString => snap.OriginalValue.ToString() ?? string.Empty,
                _ => snap.OriginalValue
            };
        }

        subKey.SetValue(snap.ValueName, valueToSet, snap.ValueKind);
    }

    private static void RestoreServiceSnapshot(ServiceSnapshot snap)
    {
        string path = $@"SYSTEM\CurrentControlSet\Services\{snap.ServiceName}";
        using var key = Registry.LocalMachine.CreateSubKey(path, writable: true);
        if (key != null)
        {
            int modeVal = (int)snap.OriginalStartType;
            key.SetValue("Start", modeVal, RegistryValueKind.DWord);
        }

        try
        {
            using var sc = new ServiceController(snap.ServiceName);
            if (snap.OriginalStatus == ServiceControllerStatus.Running && sc.Status != ServiceControllerStatus.Running)
            {
                sc.Start();
            }
            else if (snap.OriginalStatus == ServiceControllerStatus.Stopped && sc.Status == ServiceControllerStatus.Running)
            {
                sc.Stop();
            }
        }
        catch { }
    }

    private static void RestoreBcdSnapshot(BcdSnapshot snap)
    {
        if (string.IsNullOrWhiteSpace(snap.Element)) return;

        if (!snap.ValueExisted || string.IsNullOrWhiteSpace(snap.OriginalValue))
        {
            try { RunBcdEdit("/deletevalue", "{current}", snap.Element); }
            catch { }
            return;
        }

        RunBcdEdit("/set", "{current}", snap.Element, snap.OriginalValue);
    }

    private static string RunBcdEdit(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = System.IO.Path.Combine(Environment.SystemDirectory, "bcdedit.exe"),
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

    private static void LoadHistory()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(HistoryFile))
                {
                    var list = ParseHistoryFile(HistoryFile);
                    _history.Clear();
                    _history.AddRange(list.OrderByDescending(item => item.Timestamp));
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(HistoryFile))
                        File.Copy(HistoryFile, HistoryFile + ".unreadable.bak", overwrite: true);
                }
                catch { }
            }
        }
    }

    private static void ImportLegacyHistoryIfNeeded()
    {
        try
        {
            if (!File.Exists(LegacyHistoryFile) || File.Exists(LegacyImportMarker)) return;
            var legacyRecords = ParseHistoryFile(LegacyHistoryFile);
            if (legacyRecords.Count == 0) return;

            bool changed = false;
            lock (_lock)
            {
                var knownIds = new HashSet<Guid>(_history.Select(item => item.Id));
                foreach (var record in legacyRecords)
                {
                    if (knownIds.Add(record.Id))
                    {
                        _history.Add(record);
                        changed = true;
                    }
                }
                if (changed)
                {
                    _history.Sort((left, right) => right.Timestamp.CompareTo(left.Timestamp));
                }
            }

            if (changed && !SaveHistorySync()) return;
            Directory.CreateDirectory(StorageDir);
            File.WriteAllText(
                LegacyImportMarker,
                $"Imported {legacyRecords.Count} legacy entries from {LegacyHistoryFile} at {DateTime.UtcNow:O}",
                new UTF8Encoding(false));
        }
        catch { }
    }

    private static List<TransactionRecord> ParseHistoryFile(string path)
    {
        var records = new List<TransactionRecord>();
        string json = File.ReadAllText(path, Encoding.UTF8);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return records;

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;
            TransactionRecord? record = null;
            try
            {
                record = JsonSerializer.Deserialize<TransactionRecord>(element.GetRawText(), JsonOptions);
            }
            catch { }

            if (record == null)
            {
                try { record = ParseLegacyRecord(element); }
                catch { }
            }

            if (record != null && record.Id != Guid.Empty)
                records.Add(record);
        }
        return records;
    }

    private static TransactionRecord ParseLegacyRecord(JsonElement element)
    {
        var record = new TransactionRecord
        {
            Id = ReadGuid(element, "Id") ?? Guid.NewGuid(),
            Timestamp = ReadDateTime(element, "Timestamp") ?? DateTime.UtcNow,
            TweakId = ReadString(element, "TweakId"),
            TweakName = ReadString(element, "TweakName"),
            Category = ReadString(element, "Category"),
            IsApplied = ReadBool(element, "IsApplied") ?? false,
            IsRolledBack = ReadBool(element, "IsRolledBack") ?? false,
            Details = ReadString(element, "Details")
        };

        if (element.TryGetProperty("Snapshots", out var snapshots) && snapshots.ValueKind == JsonValueKind.Array)
        {
            foreach (var snapshotElement in snapshots.EnumerateArray())
            {
                if (snapshotElement.ValueKind != JsonValueKind.Object) continue;
                try
                {
                    StateSnapshot? snapshot = null;
                    if (snapshotElement.TryGetProperty("$type", out _))
                    {
                        snapshot = JsonSerializer.Deserialize<StateSnapshot>(snapshotElement.GetRawText(), JsonOptions);
                    }
                    snapshot ??= ParseLegacySnapshot(snapshotElement);
                    if (snapshot != null) record.Snapshots.Add(snapshot);
                }
                catch { }
            }
        }
        return record;
    }

    private static StateSnapshot? ParseLegacySnapshot(JsonElement element)
    {
        SnapshotType type = SnapshotType.Registry;
        if (element.TryGetProperty("Type", out var typeElement))
        {
            if (typeElement.ValueKind == JsonValueKind.Number && typeElement.TryGetInt32(out var numericType))
                type = (SnapshotType)numericType;
            else if (typeElement.ValueKind == JsonValueKind.String &&
                     Enum.TryParse(typeElement.GetString(), ignoreCase: true, out SnapshotType parsedType))
                type = parsedType;
        }

        if (type == SnapshotType.Service)
        {
            string serviceName = ReadString(element, "ServiceName");
            if (string.IsNullOrWhiteSpace(serviceName)) return null;

            ServiceStartMode startType = ServiceStartMode.Manual;
            string startTypeText = ReadString(element, "OriginalStartType");
            if (!string.IsNullOrWhiteSpace(startTypeText))
                Enum.TryParse(startTypeText, ignoreCase: true, out startType);
            else if (element.TryGetProperty("OriginalStartMode", out var modeElement) && modeElement.TryGetInt32(out var mode))
                startType = (ServiceStartMode)mode;

            ServiceControllerStatus status = ServiceControllerStatus.Stopped;
            string statusText = ReadString(element, "OriginalServiceStatus");
            if (string.IsNullOrWhiteSpace(statusText)) statusText = ReadString(element, "OriginalStatus");
            if (!string.IsNullOrWhiteSpace(statusText))
                Enum.TryParse(statusText, ignoreCase: true, out status);

            return new ServiceSnapshot
            {
                ServiceName = serviceName,
                OriginalStartType = startType,
                OriginalStatus = status
            };
        }

        if (type == SnapshotType.Registry)
        {
            string subKey = ReadString(element, "SubKeyPath");
            if (string.IsNullOrWhiteSpace(subKey)) subKey = ReadString(element, "KeyPath");
            RegistryHive hive = RegistryHive.LocalMachine;
            string hiveText = ReadString(element, "Hive");
            if (!string.IsNullOrWhiteSpace(hiveText)) Enum.TryParse(hiveText, ignoreCase: true, out hive);

            RegistryValueKind kind = RegistryValueKind.String;
            string kindText = ReadString(element, "ValueKind");
            if (!string.IsNullOrWhiteSpace(kindText))
                Enum.TryParse(kindText, ignoreCase: true, out kind);

            object? originalValue = null;
            if (element.TryGetProperty("OriginalValue", out var valueElement) &&
                valueElement.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                originalValue = valueElement.Clone();
            }

            return new RegistrySnapshot
            {
                Hive = hive,
                SubKeyPath = subKey,
                ValueName = ReadString(element, "ValueName"),
                OriginalValue = originalValue,
                ValueKind = kind,
                KeyExisted = ReadBool(element, "KeyExisted") ?? ReadBool(element, "ExistedBefore") ?? false
            };
        }

        return null;
    }

    private static string ReadString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return string.Empty;
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? string.Empty;
        if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined) return string.Empty;
        return value.ToString();
    }

    private static bool? ReadBool(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return null;
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        return null;
    }

    private static Guid? ReadGuid(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String) return null;
        return Guid.TryParse(value.GetString(), out var parsed) ? parsed : null;
    }

    private static DateTime? ReadDateTime(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String) return null;
        return value.TryGetDateTime(out var parsed) ? parsed : null;
    }

    private static bool SaveHistorySync()
    {
        lock (_saveLock)
        {
            try
            {
                Directory.CreateDirectory(StorageDir);
                string json;
                lock (_lock)
                {
                    json = JsonSerializer.Serialize(_history, JsonOptions);
                }
                string tempPath = HistoryFile + ".tmp";
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                File.Move(tempPath, HistoryFile, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static Task SaveHistoryAsync()
    {
        SaveHistorySync();
        return Task.CompletedTask;
    }
}