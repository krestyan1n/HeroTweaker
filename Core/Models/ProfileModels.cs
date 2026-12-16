using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Models;

public sealed class CustomTweakProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public List<string> TweakIds { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class DriftSessionRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public int FoundCount { get; set; }
    public int RestoredCount { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<string> TweakNames { get; set; } = new();
}

public sealed class DriftState
{
    public List<string> ExpectedTweakIds { get; set; } = new();
    public List<DriftSessionRecord> Sessions { get; set; } = new();
    public DateTime? LastCheck { get; set; }
}

public sealed class ExportedTweakEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class ExportedSettingsFile
{
    public int FormatVersion { get; set; } = 1;
    public string AppVersion { get; set; } = string.Empty;
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public List<ExportedTweakEntry> Tweaks { get; set; } = new();
}

public sealed record BuiltInPresetInfo(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> TweakIds,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> TweakNames);

public sealed record DriftedTweakInfo(string Id, string Name, string Category);
