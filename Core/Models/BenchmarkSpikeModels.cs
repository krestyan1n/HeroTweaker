using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Models;

public sealed class FrameSpikeEpisode
{
    public int SeriesIndex { get; set; }
    public string SeriesLabel { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public double PeakFrameTimeMs { get; set; }
    public double ThresholdMs { get; set; }
    public int SlowFrames { get; set; }
}

public sealed class FrameSpikeEvidence
{
    public string Source { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public double? BaselineValue { get; set; }
    public double? SpikeValue { get; set; }
    public string Reliability { get; set; } = "средняя";
}

public sealed class FrameSpikeDiagnosis
{
    public string PrimaryCause { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Confidence { get; set; } = "низкая";
    public string Summary { get; set; } = string.Empty;
    public int SeriesCount { get; set; }
    public int SpikeCount { get; set; }
    public DateTime GeneratedAtLocal { get; set; } = DateTime.Now;
    public List<FrameSpikeEpisode> Episodes { get; set; } = new();
    public List<FrameSpikeEvidence> Evidence { get; set; } = new();
    public List<BenchmarkRecommendation> Recommendations { get; set; } = new();
    public List<string> AlternativeCauses { get; set; } = new();
}

public sealed class FrameSpikeSeries
{
    public string Label { get; set; } = string.Empty;
    public bool IsControlSeries { get; set; }
    public List<BenchmarkFrameSample> Frames { get; set; } = new();
    public List<BenchmarkTelemetrySample> Telemetry { get; set; } = new();
}
