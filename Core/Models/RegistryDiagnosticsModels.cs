using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Models;

public sealed class RegistryEvidence
{
    public string Source { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
    public string EventId { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}

public sealed class RegistryFinding
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Group { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string IssueType { get; set; } = string.Empty;
    public string Risk { get; set; } = "Safe";
    public string Confidence { get; set; } = "Средняя";
    public string Hive { get; set; } = string.Empty;
    public string KeyPath { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
    public string SuggestedAction { get; set; } = string.Empty;
    public string ActionLabel { get; set; } = string.Empty;
    public bool AutoFixAllowed { get; set; }
    public bool IsSelected { get; set; }
    public bool IsResolved { get; set; }
    public string TargetFilter { get; set; } = string.Empty;
    public bool Is32BitView { get; set; }
    public List<RegistryEvidence> Evidence { get; set; } = new();
}

public sealed class RegistryDiagnosticReport
{
    public DateTime ScannedAtLocal { get; set; } = DateTime.Now;
    public int Days { get; set; } = 90;
    public string Summary { get; set; } = string.Empty;
    public int EventsAnalyzed { get; set; }
    public int WerReportsAnalyzed { get; set; }
    public string LastBackupDirectory { get; set; } = string.Empty;
    public List<string> Notes { get; set; } = new();
    public List<RegistryFinding> Findings { get; set; } = new();
}

public sealed class RegistryCleanupResult
{
    public string BackupDirectory { get; set; } = string.Empty;
    public int RemovedCount { get; set; }
    public int FailedCount { get; set; }
    public string Summary { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}
