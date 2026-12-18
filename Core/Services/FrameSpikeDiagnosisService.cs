using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

/// <summary>
/// Detects frame-time spike episodes across one or more benchmark series and attributes the
/// most likely cause using cross-series comparison and aligned telemetry evidence.
/// </summary>
public sealed class FrameSpikeDiagnosisService
{
    private static readonly string[] GpuLoadKeys = Array.Empty<string>();

    public FrameSpikeDiagnosis Analyze(IReadOnlyList<FrameSpikeSeries> series, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var diagnosis = new FrameSpikeDiagnosis { GeneratedAtLocal = DateTime.Now, SeriesCount = series?.Count ?? 0 };
        if (series == null || series.Count == 0)
        {
            diagnosis.PrimaryCause = "Нет данных для анализа";
            diagnosis.Category = "Недостаточно данных";
            diagnosis.Confidence = "низкая";
            diagnosis.Summary = "Не удалось найти серии замера для анализа скачков.";
            return diagnosis;
        }

        var seriesStats = new List<SeriesAnalysis>();
        for (int index = 0; index < series.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = series[index];
            progress?.Report($"Серия {index + 1} из {series.Count}: ищу скачки времени кадра…");
            var times = current.Frames.Where(frame => frame.FrameTimeMs > 0 && double.IsFinite(frame.FrameTimeMs))
                .Select(frame => frame.FrameTimeMs).OrderBy(value => value).ToArray();
            if (times.Length < 10) continue;
            double median = Percentile(times, 0.5);
            var deviations = times.Select(value => Math.Abs(value - median)).OrderBy(value => value).ToArray();
            double mad = Percentile(deviations, 0.5);
            double threshold = Math.Max(median * 2.5, median + 4 * mad);
            threshold = Math.Max(threshold, Math.Min(25, median * 3.0));
            var episodes = DetectEpisodes(current, index, threshold, cancellationToken);
            diagnosis.Episodes.AddRange(episodes.Take(40));
            diagnosis.SpikeCount += episodes.Count;
            seriesStats.Add(new SeriesAnalysis(current, index, episodes, median, TelemetryBaseline(current.Telemetry)));
        }

        if (diagnosis.Episodes.Count == 0)
        {
            diagnosis.PrimaryCause = "Скачков времени кадра не обнаружено";
            diagnosis.Category = "Стабильно";
            diagnosis.Confidence = series.Any(item => item.Telemetry.Count > 0) ? "высокая" : "средняя";
            diagnosis.Summary = seriesStats.Count == 0
                ? "В захвате недостаточно кадров для анализа скачков."
                : $"Захвачено серий: {seriesStats.Count}, кадров: {series.Count}. Существенных эпизодов выше адаптивного порога не найдено.";
            diagnosis.Recommendations.Add(new BenchmarkRecommendation
            {
                Title = "Повторите замер на той же сцене",
                Details = "Стабильный результат полезно подтвердить ещё одним замером, особенно если фоновая нагрузка на ПК менялась."
            });
            return diagnosis;
        }

        var evidenceByCategory = new Dictionary<string, List<FrameSpikeEvidence>>(StringComparer.OrdinalIgnoreCase);
        void AddEvidence(string category, FrameSpikeEvidence evidence)
        {
            if (!evidenceByCategory.TryGetValue(category, out var list))
                evidenceByCategory[category] = list = new List<FrameSpikeEvidence>();
            if (list.Count < 5) list.Add(evidence);
        }

        bool heroOverheadLikely = false;
        var normalSeries = seriesStats.FirstOrDefault(item => item.Series.Label.Contains("обычн", StringComparison.OrdinalIgnoreCase) || item.Series.Label.Contains("normal", StringComparison.OrdinalIgnoreCase));
        var minimizedSeries = seriesStats.FirstOrDefault(item => item.Series.Label.Contains("свёрнут", StringComparison.OrdinalIgnoreCase) || item.Series.Label.Contains("minimized", StringComparison.OrdinalIgnoreCase));
        var presentMonSeries = seriesStats.FirstOrDefault(item => item.Series.Label.Contains("presentmon", StringComparison.OrdinalIgnoreCase) || item.Series.Label.Contains("только presentmon", StringComparison.OrdinalIgnoreCase));
        if (normalSeries != null && presentMonSeries != null && normalSeries.Episodes.Count > presentMonSeries.Episodes.Count && normalSeries.Episodes.Count > 0)
        {
            heroOverheadLikely = true;
            AddEvidence("HeroTweaker", new FrameSpikeEvidence
            {
                Source = "Сравнение серий",
                Metric = "Количество скачков",
                Summary = $"Обычный захват: {normalSeries.Episodes.Count} скачков, только PresentMon: {presentMonSeries.Episodes.Count}",
                BaselineValue = presentMonSeries.Episodes.Count,
                SpikeValue = normalSeries.Episodes.Count,
                Reliability = "высокая"
            });
        }
        if (minimizedSeries != null && presentMonSeries != null && minimizedSeries.Episodes.Count > presentMonSeries.Episodes.Count && minimizedSeries.Episodes.Count > 0)
        {
            AddEvidence("HeroTweaker", new FrameSpikeEvidence
            {
                Source = "Сравнение серий",
                Metric = "Скачки в свёрнутом окне",
                Summary = $"Свёрнутое окно: {minimizedSeries.Episodes.Count}, только PresentMon: {presentMonSeries.Episodes.Count}",
                BaselineValue = presentMonSeries.Episodes.Count,
                SpikeValue = minimizedSeries.Episodes.Count,
                Reliability = "средняя"
            });
        }

        progress?.Report("Сопоставляю скачки с телеметрией…");
        foreach (var stats in seriesStats)
        {
            if (stats.Series.Telemetry.Count == 0 || stats.Episodes.Count == 0) continue;
            foreach (var episode in stats.Episodes.Take(12))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sample = NearestTelemetry(stats.Series.Telemetry, episode.StartSeconds);
                if (sample == null) continue;
                string where = $"серия «{stats.Series.Label}», {episode.StartSeconds:F1} с, скачок {episode.PeakFrameTimeMs:F0} мс";

                double? baselineTemp = stats.Baseline.GetValueOrDefault("gpuTemp");
                double? baselineGpuClock = stats.Baseline.GetValueOrDefault("gpuClock");
                double? baselineCpu = stats.Baseline.GetValueOrDefault("gameCpu");
                double? baselineSystemCpu = stats.Baseline.GetValueOrDefault("systemCpu");
                double? baselineMemory = stats.Baseline.GetValueOrDefault("systemMemory");
                double? baselineGpuLoad = stats.Baseline.GetValueOrDefault("gpuLoad");

                if ((sample.GpuTemperatureC ?? 0) >= 88 || (sample.GpuHotspotTemperatureC ?? 0) >= 102
                    || ((baselineGpuClock ?? 0) > 0 && (sample.GpuClockMhz ?? 0) < baselineGpuClock * 0.88 && (sample.GpuTemperatureC ?? 0) >= 75))
                {
                    AddEvidence("Тепловой / Power Limit", new FrameSpikeEvidence
                    {
                        Source = "Телеметрия GPU",
                        Metric = "Температура / частота GPU",
                        Summary = $"{where}: GPU {sample.GpuTemperatureC:F0}°C, hotspot {sample.GpuHotspotTemperatureC:F0}°C, частота {sample.GpuClockMhz:F0} МГц",
                        BaselineValue = baselineGpuClock,
                        SpikeValue = sample.GpuClockMhz,
                        Reliability = "средняя"
                    });
                }

                if ((sample.SystemMemoryPercent ?? 0) >= 90 || (sample.GameSharedGpuMemoryMb ?? 0) > 512)
                {
                    AddEvidence("Память / VRAM", new FrameSpikeEvidence
                    {
                        Source = "Телеметрия памяти",
                        Metric = "Занятая RAM / общая VRAM",
                        Summary = $"{where}: RAM системы {sample.SystemMemoryPercent:F0}%, общая VRAM игры {sample.GameSharedGpuMemoryMb:F0} МБ",
                        BaselineValue = baselineMemory,
                        SpikeValue = sample.SystemMemoryPercent,
                        Reliability = "средняя"
                    });
                }

                double gameCpuDelta = baselineCpu.HasValue && sample.GameCpuPercent.HasValue ? sample.GameCpuPercent.Value - baselineCpu.Value : 0;
                double systemCpuDelta = baselineSystemCpu.HasValue && sample.SystemCpuPercent.HasValue ? sample.SystemCpuPercent.Value - baselineSystemCpu.Value : 0;
                if ((sample.SystemCpuPercent ?? 0) >= 90 || (sample.GameCpuPercent ?? 0) >= 90 || gameCpuDelta >= 25 || systemCpuDelta >= 25)
                {
                    bool background = (sample.SystemCpuPercent ?? 0) - (sample.GameCpuPercent ?? 0) >= 25;
                    AddEvidence(background ? "Фоновая нагрузка CPU" : "CPU игры", new FrameSpikeEvidence
                    {
                        Source = "Телеметрия CPU",
                        Metric = background ? "CPU системы против CPU игры" : "Загрузка CPU игры",
                        Summary = $"{where}: CPU игры {sample.GameCpuPercent:F1}%, CPU системы {sample.SystemCpuPercent:F1}%",
                        BaselineValue = background ? baselineSystemCpu : baselineCpu,
                        SpikeValue = background ? sample.SystemCpuPercent : sample.GameCpuPercent,
                        Reliability = "средняя"
                    });
                }

                if ((sample.GameGpuEnginePercent ?? 0) >= 95 || (sample.SystemGpuBusyPercent ?? 0) >= 95 || (sample.GpuLoadPercent ?? 0) >= 95)
                {
                    AddEvidence("GPU-ограничение", new FrameSpikeEvidence
                    {
                        Source = "Телеметрия GPU",
                        Metric = "Загрузка GPU",
                        Summary = $"{where}: GPU игры {sample.GameGpuEnginePercent:F0}%, GPU системы {sample.SystemGpuBusyPercent:F0}%, load {sample.GpuLoadPercent:F0}%",
                        BaselineValue = baselineGpuLoad,
                        SpikeValue = sample.GpuLoadPercent,
                        Reliability = "средняя"
                    });
                }
            }
        }

        bool repeatedAcrossSeries = HasRepeatedSpikes(seriesStats);
        if (repeatedAcrossSeries)
        {
            AddEvidence("Игра / сцена", new FrameSpikeEvidence
            {
                Source = "Сравнение серий",
                Metric = "Повторяемость скачков",
                Summary = "Похожие по времени скачки встречаются минимум в двух сериях — вероятна привязка к сцене, загрузке или шейдерам.",
                Reliability = "средняя"
            });
        }

        string primaryCategory = heroOverheadLikely
            ? "HeroTweaker"
            : ChoosePrimaryCategory(evidenceByCategory, repeatedAcrossSeries);
        (diagnosis.PrimaryCause, diagnosis.Recommendations) = Describe(primaryCategory);
        diagnosis.Category = primaryCategory;
        diagnosis.AlternativeCauses = evidenceByCategory.Keys.Where(key => !string.Equals(key, primaryCategory, StringComparison.OrdinalIgnoreCase)).ToList();
        diagnosis.Evidence = evidenceByCategory.Values.SelectMany(list => list).Take(12).ToList();
        if (diagnosis.Evidence.Count == 0)
        {
            diagnosis.Evidence.Add(new FrameSpikeEvidence
            {
                Source = "Анализ кадров",
                Metric = "Эпизоды скачков",
                Summary = $"Найдено эпизодов: {diagnosis.SpikeCount} в {seriesStats.Count} сериях; выраженной связи с телеметрией нет.",
                Reliability = "низкая"
            });
        }
        bool hasTelemetry = seriesStats.Any(item => item.Series.Telemetry.Count > 0);
        if (heroOverheadLikely) diagnosis.Confidence = "высокая";
        else if (evidenceByCategory.Count >= 2 && hasTelemetry) diagnosis.Confidence = "высокая";
        else if (hasTelemetry || repeatedAcrossSeries) diagnosis.Confidence = "средняя";
        else diagnosis.Confidence = "низкая";

        var affectedSeries = seriesStats.Where(item => item.Episodes.Count > 0).Select(item => $"{item.Series.Label}: {item.Episodes.Count}").ToArray();
        diagnosis.Summary = $"Найдено эпизодов: {diagnosis.SpikeCount} ({string.Join(", ", affectedSeries)}). Вероятная причина: {diagnosis.PrimaryCause.ToLowerInvariant()}. Уверенность: {diagnosis.Confidence}.";
        return diagnosis;
    }

    private static List<FrameSpikeEpisode> DetectEpisodes(FrameSpikeSeries series, int seriesIndex, double threshold, CancellationToken cancellationToken)
    {
        var episodes = new List<FrameSpikeEpisode>();
        double elapsed = 0;
        FrameSpikeEpisode? current = null;
        foreach (var frame in series.Frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double start = elapsed;
            elapsed += frame.FrameTimeMs / 1000d;
            if (frame.FrameTimeMs >= threshold)
            {
                if (current == null)
                {
                    current = new FrameSpikeEpisode
                    {
                        SeriesIndex = seriesIndex,
                        SeriesLabel = series.Label,
                        StartSeconds = start,
                        ThresholdMs = threshold
                    };
                }
                current.SlowFrames++;
                current.PeakFrameTimeMs = Math.Max(current.PeakFrameTimeMs, frame.FrameTimeMs);
                current.DurationSeconds = elapsed - current.StartSeconds;
            }
            else if (current != null)
            {
                current.DurationSeconds = Math.Max(current.DurationSeconds, elapsed - current.StartSeconds);
                episodes.Add(current);
                current = null;
            }
        }
        if (current != null)
        {
            current.DurationSeconds = Math.Max(current.DurationSeconds, elapsed - current.StartSeconds);
            episodes.Add(current);
        }
        return episodes;
    }

    private static bool HasRepeatedSpikes(IReadOnlyList<SeriesAnalysis> seriesStats)
    {
        if (seriesStats.Count < 2) return false;
        for (int left = 0; left < seriesStats.Count; left++)
        {
            for (int right = left + 1; right < seriesStats.Count; right++)
            {
                foreach (var a in seriesStats[left].Episodes)
                {
                    foreach (var b in seriesStats[right].Episodes)
                    {
                        if (Math.Abs(a.StartSeconds - b.StartSeconds) <= 3.0) return true;
                    }
                }
            }
        }
        return false;
    }

    private static string ChoosePrimaryCategory(Dictionary<string, List<FrameSpikeEvidence>> evidence, bool repeated)
    {
        string[] priority =
        {
            "Тепловой / Power Limit", "Память / VRAM", "Фоновая нагрузка CPU", "CPU игры",
            "GPU-ограничение", "Игра / сцена"
        };
        foreach (var category in priority)
            if (evidence.TryGetValue(category, out var list) && list.Count > 0) return category;
        return repeated ? "Игра / сцена" : "Недостаточно данных";
    }

    private static (string Cause, List<BenchmarkRecommendation> Recommendations) Describe(string category) => category switch
    {
        "HeroTweaker" => ("Собственная нагрузка HeroTweaker",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Используйте PresentMon-only или свёрнутое окно", Details = "На время замера сворачивайте HeroTweaker или запускайте серию без фонового опроса — это уменьшит собственный вклад приложения." },
                new() { Title = "Сравните серии ещё раз", Details = "Если в обычном захвате скачков больше, чем в PresentMon-only, проблема в фоновой нагрузке HeroTweaker, а не в игре." }
            }),
        "Тепловой / Power Limit" => ("Тепловой или энергетический троттлинг GPU",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Проверьте охлаждение и профиль питания", Details = "Рост температуры и падение частоты перед скачками указывают на перегрев или ограничение мощности. Очистите систему охлаждения, проверьте вентиляторы и профиль питания." },
                new() { Title = "Сравните несколько серий подряд", Details = "Если скачки усиливаются к третьей серии вместе с температурой, проблема накопительная и связана с нагревом." }
            }),
        "Память / VRAM" => ("Давление на оперативную память или VRAM",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Закройте фоновые приложения", Details = "Высокая занятость RAM или общая VRAM указывают на нехватку памяти. Закройте браузер, лишние приложения и снизьте качество текстур, затем повторите замер." },
                new() { Title = "Проверьте файл подкачки", Details = "Не отключайте файл подкачки полностью; при нехватке памяти это может усиливать скачки." }
            }),
        "Фоновая нагрузка CPU" => ("Фоновая нагрузка на CPU",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Проверьте фоновые процессы", Details = "CPU системы росла сильнее CPU игры — закройте браузер, синхронизацию, антивирусную проверку или другие фоновые задачи и повторите замер." }
            }),
        "CPU игры" => ("Ограничение CPU игры (одно ядро или игровая логика)",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Снизьте нагрузку на CPU в игре", Details = "Высокая загрузка CPU игры перед скачком может указывать на ограничение процессора, физику или подгрузку данных. Проверьте настройки и повторите замер на той же сцене." }
            }),
        "GPU-ограничение" => ("GPU близок к полной загрузке",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Проверьте качество графики и лимит FPS", Details = "GPU был загружен почти на 100%. Ограничьте FPS или снизьте тяжёлые графические настройки и сравните результат." }
            }),
        "Игра / сцена" => ("Скачки привязаны к сцене или загрузке игры",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Дайте шейдерам и сцене прогреться", Details = "Повторяющиеся в одном месте скачки часто связаны с компиляцией шейдеров, подгрузкой текстур или загрузкой. Повторите замер после прогрева и сравните." },
                new() { Title = "Не применяйте системные твики вслепую", Details = "Если скачки повторяются в одной и той же точке, сначала проверьте игру и драйвер, а не отключайте службы Windows." }
            }),
        _ => ("Причина не определена по доступным данным",
            new List<BenchmarkRecommendation>
            {
                new() { Title = "Повторите замер с телеметрией", Details = "Для уверенного вывода нужны синхронные кадры PresentMon и телеметрия CPU/GPU/памяти; без них причина может быть в игре, драйвере или фоне." }
            })
    };

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0) return 0;
        double index = (sorted.Count - 1) * percentile;
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        return lower == upper ? sorted[lower] : sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
    }

    private static Dictionary<string, double?> TelemetryBaseline(IReadOnlyList<BenchmarkTelemetrySample> telemetry)
    {
        double? Avg(Func<BenchmarkTelemetrySample, double?> selector)
        {
            var values = telemetry.Select(selector).Where(value => value.HasValue && double.IsFinite(value.Value)).Select(value => value!.Value).ToArray();
            return values.Length == 0 ? null : values.Average();
        }
        return new Dictionary<string, double?>
        {
            ["gpuTemp"] = Avg(sample => sample.GpuTemperatureC),
            ["gpuClock"] = Avg(sample => sample.GpuClockMhz),
            ["gpuLoad"] = Avg(sample => sample.GpuLoadPercent),
            ["gameCpu"] = Avg(sample => sample.GameCpuPercent),
            ["systemCpu"] = Avg(sample => sample.SystemCpuPercent),
            ["systemMemory"] = Avg(sample => sample.SystemMemoryPercent)
        };
    }

    private static BenchmarkTelemetrySample? NearestTelemetry(IReadOnlyList<BenchmarkTelemetrySample> telemetry, double startSeconds)
    {
        if (telemetry.Count == 0) return null;
        DateTime first = telemetry[0].TimestampLocal;
        return telemetry.OrderBy(sample => Math.Abs((sample.TimestampLocal - first).TotalSeconds - startSeconds)).FirstOrDefault();
    }

    private sealed record SeriesAnalysis(
        FrameSpikeSeries Series,
        int Index,
        List<FrameSpikeEpisode> Episodes,
        double MedianMs,
        Dictionary<string, double?> Baseline);
}
