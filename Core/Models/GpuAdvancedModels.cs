using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Models;

public sealed class GpuTelemetryItemModel
{
    public string Kind { get; init; } = "task";
    public string Path { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool Active { get; init; }
    public string StateText { get; init; } = string.Empty;
}

public sealed class GpuTweaksStateModel
{
    public bool MpoDisabled { get; init; }
    public bool PcieAspmDisabled { get; init; }
    public string PcieAspmSummary { get; init; } = string.Empty;
    public bool HasNvidiaTelemetry { get; init; }
    public bool NvidiaTelemetryDisabled { get; init; }
    public IReadOnlyList<GpuTelemetryItemModel> NvidiaTelemetryItems { get; init; } = Array.Empty<GpuTelemetryItemModel>();
    public bool HasAmdTelemetry { get; init; }
    public bool AmdTelemetryDisabled { get; init; }
    public IReadOnlyList<GpuTelemetryItemModel> AmdTelemetryItems { get; init; } = Array.Empty<GpuTelemetryItemModel>();
}
