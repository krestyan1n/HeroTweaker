using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Interfaces;

namespace HeroTweaker.Core.Models;

public sealed class PauseUpdatesTweak : ITweak
{
    public const string RegistrySubKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    public const int PauseDurationDays = 35;

    public static readonly string[] RegistryValueNames =
    {
        "PauseQualityUpdatesStartTime",
        "PauseFeatureUpdatesStartTime"
    };

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }

    public PauseUpdatesTweak(string id, string name, string description, string category)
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
            using var key = baseKey.OpenSubKey(RegistrySubKey);
            if (key == null) return false;

            var today = DateTime.Today;
            bool hasValues = false;
            foreach (var valueName in RegistryValueNames)
            {
                if (key.GetValue(valueName) is not string raw || string.IsNullOrWhiteSpace(raw)) return false;
                if (!DateTime.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
                    return false;
                if (start.Date > today || today > start.Date.AddDays(PauseDurationDays)) return false;
                hasValues = true;
            }
            return hasValues;
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyAsync() => Task.Run(() =>
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(RegistrySubKey);
        if (key == null) return;
        foreach (var valueName in RegistryValueNames)
            key.SetValue(valueName, today, RegistryValueKind.String);
    });

    public Task RollbackAsync() => Task.Run(() =>
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RegistrySubKey, writable: true);
            if (key == null) return;
            foreach (var valueName in RegistryValueNames)
                key.DeleteValue(valueName, throwOnMissingValue: false);
        }
        catch { }
    });
}
