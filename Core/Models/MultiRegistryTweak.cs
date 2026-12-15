using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Interfaces;

namespace HeroTweaker.Core.Models;

public sealed class MultiRegistryValue
{
    public RegistryHive Hive { get; }
    public string SubKey { get; }
    public string ValueName { get; }
    public object TargetValue { get; }
    public object OriginalValue { get; }
    public bool DeleteValueOnRollback { get; }

    public MultiRegistryValue(
        RegistryHive hive,
        string subKey,
        string valueName,
        object targetValue,
        object originalValue,
        bool deleteValueOnRollback = false)
    {
        Hive = hive;
        SubKey = subKey;
        ValueName = valueName;
        TargetValue = targetValue;
        OriginalValue = originalValue;
        DeleteValueOnRollback = deleteValueOnRollback;
    }
}

public sealed class MultiRegistryTweak : ITweak
{
    private readonly IReadOnlyList<MultiRegistryValue> _values;

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }

    public MultiRegistryTweak(
        string id,
        string name,
        string description,
        string category,
        IReadOnlyList<MultiRegistryValue> values)
    {
        Id = id;
        Name = name;
        Description = description;
        Category = category;
        _values = values ?? Array.Empty<MultiRegistryValue>();
    }

    public bool IsApplied()
    {
        try
        {
            foreach (MultiRegistryValue item in _values)
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(item.Hive, RegistryView.Registry64);
                using RegistryKey? key = baseKey.OpenSubKey(item.SubKey);
                if (key == null) return false;

                object? current = key.GetValue(item.ValueName);
                if (current == null) return false;
                if (!string.Equals(current.ToString(), item.TargetValue.ToString(), StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return _values.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyAsync()
    {
        return Task.Run(() =>
        {
            foreach (MultiRegistryValue item in _values)
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(item.Hive, RegistryView.Registry64);
                using RegistryKey key = baseKey.CreateSubKey(item.SubKey);
                if (key == null)
                    throw new InvalidOperationException($"Не удалось открыть ключ реестра {item.SubKey}.");
                SetValue(key, item.ValueName, item.TargetValue);
            }
        });
    }

    public Task RollbackAsync()
    {
        return Task.Run(() =>
        {
            foreach (MultiRegistryValue item in _values)
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(item.Hive, RegistryView.Registry64);
                if (item.DeleteValueOnRollback)
                {
                    try
                    {
                        using RegistryKey? key = baseKey.OpenSubKey(item.SubKey, writable: true);
                        key?.DeleteValue(item.ValueName, throwOnMissingValue: false);
                    }
                    catch { }
                    continue;
                }

                using RegistryKey restoreKey = baseKey.CreateSubKey(item.SubKey);
                if (restoreKey == null) continue;
                SetValue(restoreKey, item.ValueName, item.OriginalValue);
            }
        });
    }

    private static void SetValue(RegistryKey key, string valueName, object value)
    {
        if (value is int intValue)
            key.SetValue(valueName, intValue, RegistryValueKind.DWord);
        else if (value is long longValue)
            key.SetValue(valueName, longValue, RegistryValueKind.QWord);
        else if (value is string stringValue)
            key.SetValue(valueName, stringValue, RegistryValueKind.String);
        else
            key.SetValue(valueName, value);
    }
}
