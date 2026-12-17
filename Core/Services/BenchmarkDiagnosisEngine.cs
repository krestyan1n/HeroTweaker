using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public sealed class BenchmarkDiagnosisResult
{
    public string PrimaryDiagnosis { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public string Confidence { get; init; } = "низкая";
    public IReadOnlyList<string> Evidence { get; init; } = Array.Empty<string>();
    public IReadOnlyList<BenchmarkRecommendation> Recommendations { get; init; } = Array.Empty<BenchmarkRecommendation>();
}

/// <summary>Correlates slow frame-time seconds with telemetry and produces an actionable diagnosis.</summary>
public static class BenchmarkDiagnosisEngine
{
    public static BenchmarkDiagnosisResult Analyze(
        IReadOnlyList<double> frameTimes,
        IReadOnlyList<BenchmarkTelemetrySample> telemetry,
        double medianFrameTime)
    {
        return Analyze(frameTimes.Select(value => new BenchmarkFrameSample(value)).ToList(), telemetry, medianFrameTime, null);
    }

    public static BenchmarkDiagnosisResult Analyze(
        IReadOnlyList<BenchmarkFrameSample> frames,
        IReadOnlyList<BenchmarkTelemetrySample> telemetry,
        double medianFrameTime,
        DateTime? captureStartLocal,
        double presentMonDelaySeconds = 5)
    {
        if (telemetry.Count == 0 || frames.Count == 0 || medianFrameTime <= 0)
        {
            return new BenchmarkDiagnosisResult
            {
                PrimaryDiagnosis = "Недостаточно данных для поиска причины",
                Category = "недостаточно данных",
                Explanation = "В захвате нет системной телеметрии или кадров, поэтому связать просадки с CPU, GPU или памятью невозможно. Кадры PresentMon без телеметрии показывают только факт просадки.",
                Confidence = "низкая",
                Recommendations = new[]
                {
                    new BenchmarkRecommendation
                    {
                        Title = "Повторите замер с телеметрией",
                        Details = "Запустите HeroTweaker от администратора и выполните полный захват: в нём должны собираться CPU, GPU, память и датчики видеокарты."
                    }
                }
            };
        }

        double threshold = Math.Max(medianFrameTime * 2.0, 1.0);
        var counts = new int[telemetry.Count];
        var sums = new double[telemetry.Count];
        var maxes = new double[telemetry.Count];
        BucketFrames(frames, telemetry, captureStartLocal, presentMonDelaySeconds, counts, sums, maxes);

        var slowSeconds = new List<(int Index, int Frames, double AverageMs, double MaxMs)>();
        for (int i = 0; i < telemetry.Count; i++)
        {
            if (counts[i] == 0) continue;
            double average = sums[i] / counts[i];
            if (maxes[i] >= threshold || (counts[i] >= 5 && average >= medianFrameTime * 1.5))
                slowSeconds.Add((i, counts[i], average, maxes[i]));
        }

        if (slowSeconds.Count == 0)
        {
            return new BenchmarkDiagnosisResult
            {
                PrimaryDiagnosis = "Выраженных просадок не обнаружено",
                Category = "просадок не обнаружено",
                Explanation = $"Захват не содержит секунд с кадрами выше {threshold:F1} мс или средним кадром выше {medianFrameTime * 1.5:F1} мс при медиане {medianFrameTime:F1} мс. Отдельные редкие всплески могли не попасть в порог, поэтому при жалобах на фризы повторите более длинный замер и сравните 1% low и график кадров.",
                Confidence = "средняя",
                Recommendations = new[]
                {
                    new BenchmarkRecommendation
                    {
                        Title = "Проверьте 1% low и длительность теста",
                        Details = "Если фризы всё же заметны, увеличьте длительность до 180–300 секунд и повторите замер в той же сцене, где вы их замечаете."
                    }
                }
            };
        }

        double? avgGameCpu = Average(telemetry.Select(s => s.GameCpuPercent));        double? avgSystemCpu = Average(telemetry.Select(s => s.SystemCpuPercent));
        double? avgGameGpu = Average(telemetry.Select(s => s.GameGpuEnginePercent));
        double? avgSystemGpu = Average(telemetry.Select(s => s.SystemGpuBusyPercent));
        double? avgGpuClock = Average(telemetry.Select(s => s.GpuClockMhz));
        double? avgGpuPower = Average(telemetry.Select(s => s.GpuPowerWatts));

        var entries = new List<DiagnosticEntry>();
        foreach (var slow in slowSeconds)
        {
            var sample = telemetry[slow.Index];
            double gameCpu = sample.GameCpuPercent ?? 0;
            double systemCpu = sample.SystemCpuPercent ?? 0;
            double gameGpu = sample.GameGpuEnginePercent ?? 0;
            double systemGpu = sample.SystemGpuBusyPercent ?? 0;
            double gpuLoad = sample.GpuLoadPercent ?? 0;
            double gpuTemperature = sample.GpuTemperatureC ?? 0;
            double hotspot = sample.GpuHotspotTemperatureC ?? 0;
            double gpuClock = sample.GpuClockMhz ?? 0;
            double gpuPower = sample.GpuPowerWatts ?? 0;
            double systemMemory = sample.SystemMemoryPercent ?? 0;

            bool gpuHot = gpuTemperature >= 88 || hotspot >= 102;
            bool clockDrop = avgGpuClock.HasValue && gpuClock > 0 && gpuClock < avgGpuClock.Value * 0.88
                && (gpuHot || (avgGpuPower.HasValue && gpuPower > 0 && gpuPower < avgGpuPower.Value * 0.85));
            bool gpuHigh = gameGpu >= 90 || systemGpu >= 90 || gpuLoad >= 90
                || (avgGameGpu.HasValue && gameGpu >= avgGameGpu.Value + 12 && gameGpu >= 60)
                || (avgSystemGpu.HasValue && systemGpu >= avgSystemGpu.Value + 12 && systemGpu >= 60);
            bool cpuHigh = systemCpu >= 85
                || (avgSystemCpu.HasValue && systemCpu >= avgSystemCpu.Value + 15 && systemCpu >= 50)
                || (gameCpu >= 20 && avgGameCpu.HasValue && gameCpu >= avgGameCpu.Value * 1.25 + 3)
                || gameCpu >= 75;
            bool memoryHigh = systemMemory >= 90;

            string category;
            bool strong;
            if (clockDrop || gpuHot) { category = "нагрев или снижение частоты GPU"; strong = hotspot >= 102 || clockDrop; }
            else if (gpuHigh) { category = "загрузка GPU"; strong = gameGpu >= 95 || systemGpu >= 95 || gpuLoad >= 95; }
            else if (cpuHigh) { category = "загрузка CPU или фоновый процесс"; strong = systemCpu >= 90 || gameCpu >= 80; }
            else if (memoryHigh) { category = "давление на ОЗУ"; strong = systemMemory >= 94; }
            else { category = "неопределённо"; strong = false; }

            var evidence = new List<string>();
            if (gameGpu > 0) evidence.Add($"GPU игры {gameGpu:F0}%");
            if (systemGpu > 0 && Math.Abs(systemGpu - gameGpu) > 0.5) evidence.Add($"GPU системы {systemGpu:F0}%");
            if (gpuTemperature > 0) evidence.Add($"температура GPU {gpuTemperature:F0} °C");
            if (hotspot > 0) evidence.Add($"hotspot {hotspot:F0} °C");
            if (gpuClock > 0) evidence.Add($"частота {gpuClock:F0} МГц");
            if (gameCpu > 0) evidence.Add($"CPU игры {gameCpu:F0}%");
            if (systemCpu > 0) evidence.Add($"CPU системы {systemCpu:F0}%");
            if (systemMemory > 0) evidence.Add($"ОЗУ {systemMemory:F0}%");
            if (evidence.Count == 0) evidence.Add("явного скачка доступных счётчиков нет");
            entries.Add(new DiagnosticEntry(category, string.Join(", ", evidence), slow.MaxMs, slow.Index + 1, strong));
        }

        var topEvidence = entries.OrderByDescending(e => e.MaxMs).Take(3)
            .Select(e => $"Просадка около {e.Second} с: кадр {e.MaxMs:F1} мс при медиане {medianFrameTime:F1} мс; {e.Evidence}.")
            .ToList();

        var dominantGroup = entries.Where(e => e.Category != "неопределённо")
            .GroupBy(e => e.Category)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Max(e => e.MaxMs))
            .FirstOrDefault();

        if (dominantGroup == null)
        {
            return new BenchmarkDiagnosisResult
            {
                PrimaryDiagnosis = "Явная причина по секундным счётчикам не определена",
                Category = "причина не определена",
                Explanation = $"Найдено медленных секунд: {entries.Count}. Ни в одной из них доступные средние счётчики CPU, GPU, температуры и ОЗУ не показали выраженного отклонения. Это может быть ограничение одного ядра CPU, компиляция шейдеров, обращение к диску/сети, фоновая задача или особенность самой игры.",
                Confidence = "низкая",
                Evidence = topEvidence,
                Recommendations = new[]
                {
                    new BenchmarkRecommendation { Title = "Проверьте отдельные ядра CPU", Details = "Средняя загрузка CPU скрывает перегруз одного ядра. Посмотрите графики по ядрам в HWiNFO или диспетчере задач во время просадки." },
                    new BenchmarkRecommendation { Title = "Исключите диск, сеть и фоновые задачи", Details = "Закройте загрузки, синхронизацию, запись экрана и браузер; проверьте очереди диска и сетевой трафик в момент фриза." },
                    new BenchmarkRecommendation { Title = "Повторите на той же сцене", Details = "Запустите 3 прогона по 60–120 секунд в одинаковой сцене: если причина повторяется в той же секунде, это особенность сцены или игры." }
                }
            };
        }

        var count = dominantGroup.Count();
        double share = (double)count / entries.Count;
        bool hasStrong = dominantGroup.Any(e => e.Strong);
        string confidence = (share >= 0.67 && (count >= 2 || hasStrong)) ? "высокая" : (share >= 0.5 || hasStrong) ? "средняя" : "низкая";
        string categoryKey = dominantGroup.Key;
        string explanation = BuildExplanation(categoryKey, count, entries.Count, medianFrameTime);
        return new BenchmarkDiagnosisResult
        {
            PrimaryDiagnosis = $"{categoryKey} — совпало с {count} из {entries.Count} медленных секунд",
            Category = categoryKey,
            Explanation = explanation,
            Confidence = confidence,
            Evidence = topEvidence,
            Recommendations = BuildRecommendations(categoryKey)
        };
    }

    private static string BuildExplanation(string category, int matched, int total, double median)
    {
        return category switch
        {
            "нагрев или снижение частоты GPU" =>
                $"В {matched} из {total} медленных секунд одновременно фиксировались высокая температура GPU/hotspot или падение частоты и мощности. Это похоже на тепловой или power-лимит: видеокарта сбрасывает частоты, и кадр начинает ждать GPU. Медиана кадра в этом замере — {median:F1} мс.",
            "загрузка GPU" =>
                $"В {matched} из {total} медленных секунд графический процессор игры или системы был близок к пределу (или заметно выше обычной загрузки). Скорее всего просадки связаны с ограничением GPU в этой сцене, а не с CPU или ОЗУ. Медиана кадра — {median:F1} мс.",
            "загрузка CPU или фоновый процесс" =>
                $"В {matched} из {total} медленных секунд была повышена загрузка CPU игры или системы. Это может быть ограничение CPU, фоновый процесс или нехватка одного быстрого ядра; средние счётчики не показывают загрузку каждого ядра. Медиана кадра — {median:F1} мс.",
            "давление на ОЗУ" =>
                $"В {matched} из {total} медленных секунд занятость оперативной памяти была высокой. Недостаток свободной памяти может вызывать подкачку и фризы при подгрузке ресурсов. Медиана кадра — {median:F1} мс.",
            _ => $"Найдено медленных секунд: {total}; преобладающий сигнал — {category} ({matched} совпадений). Медиана кадра — {median:F1} мс."
        };
    }

    private static IReadOnlyList<BenchmarkRecommendation> BuildRecommendations(string category)
    {
        return category switch
        {
            "нагрев или снижение частоты GPU" => new[]
            {
                new BenchmarkRecommendation { Title = "Проверьте охлаждение GPU", Details = "Очистите радиатор от пыли, проверьте обороты вентиляторов и температуру hotspot. Для ноутбука проверьте подставку и режим производительности." },
                new BenchmarkRecommendation { Title = "Ограничьте нагрев или энергопотребление", Details = "Снизьте power limit/андервольт через штатный софт вендора, ограничьте FPS или качество эффектов и проверьте, что температура не упирается в предел." }
            },
            "загрузка GPU" => new[]
            {
                new BenchmarkRecommendation { Title = "Снизьте нагрузку на GPU", Details = "Уменьшите разрешение или качество теней/эффектов, включите DLSS/FSR/XeSS и ограничьте FPS под герцовку монитора." },
                new BenchmarkRecommendation { Title = "Проверьте драйвер и фон", Details = "Обновите драйвер GPU, закройте фоновые GPU-приложения и оверлеи, проверьте нагрев и энергоплан." }
            },
            "загрузка CPU или фоновый процесс" => new[]
            {
                new BenchmarkRecommendation { Title = "Закройте фоновые процессы", Details = "Браузер, запись экрана, загрузки, антивирусное сканирование и лаунчеры могут создавать всплески CPU. Закройте лишнее перед повторным замером." },
                new BenchmarkRecommendation { Title = "Проверьте отдельные ядра и энергоплан", Details = "Посмотрите загрузку каждого ядра и Temperatures/частоты CPU. Включите план «Высокая производительность» и убедитесь, что игра использует все ядра." }
            },
            "давление на ОЗУ" => new[]
            {
                new BenchmarkRecommendation { Title = "Освободите оперативную память", Details = "Закройте лишние вкладки и приложения, проверьте фоновые процессы с большой памятью. Убедитесь, что файл подкачки не отключён принудительно." },
                new BenchmarkRecommendation { Title = "Проверьте объём ОЗУ", Details = "Если занятость стабильно выше 90%, увеличьте объём памяти или снизьте качество текстур/дальность прорисовки." }
            },
            _ => Array.Empty<BenchmarkRecommendation>()
        };
    }

    private static void BucketFrames(
        IReadOnlyList<BenchmarkFrameSample> frames,
        IReadOnlyList<BenchmarkTelemetrySample> telemetry,
        DateTime? captureStartLocal,
        double presentMonDelaySeconds,
        int[] counts,
        double[] sums,
        double[] maxes)
    {
        bool mappedByTime = false;
        if (captureStartLocal.HasValue && telemetry.Count > 0
            && frames.Any(frame => frame.TimeInSeconds.HasValue)
            && telemetry.Any(sample => sample.TimestampLocal != default))
        {
            var firstWithTime = frames.First(frame => frame.TimeInSeconds.HasValue);
            double firstTime = firstWithTime.TimeInSeconds!.Value;
            // TimeInSeconds в PresentMon может отсчитываться от старта процесса (тогда первые кадры
            // идут после задержки ~5 с) либо от начала захвата кадров (тогда значения начинаются с ~0).
            double anchorOffset = firstTime >= 2.0 ? 0d : presentMonDelaySeconds;
            double accumulatedSeconds = anchorOffset + firstTime;
            int pointer = 0;
            foreach (var frame in frames)
            {
                double frameSeconds;
                if (frame.TimeInSeconds.HasValue)
                {
                    frameSeconds = anchorOffset + frame.TimeInSeconds.Value;
                    accumulatedSeconds = frameSeconds;
                }
                else
                {
                    accumulatedSeconds += frame.FrameTimeMs / 1000d;
                    frameSeconds = accumulatedSeconds;
                }

                var frameTimeLocal = captureStartLocal.Value.AddSeconds(frameSeconds);
                while (pointer + 1 < telemetry.Count && telemetry[pointer + 1].TimestampLocal < frameTimeLocal)
                    pointer++;

                int best = pointer;
                if (pointer > 0)
                {
                    double thisDiff = Math.Abs((telemetry[pointer].TimestampLocal - frameTimeLocal).TotalSeconds);
                    double prevDiff = Math.Abs((telemetry[pointer - 1].TimestampLocal - frameTimeLocal).TotalSeconds);
                    if (prevDiff < thisDiff) best = pointer - 1;
                }

                double diff = Math.Abs((telemetry[best].TimestampLocal - frameTimeLocal).TotalSeconds);
                if (diff > 2.5) continue;

                counts[best]++;
                sums[best] += frame.FrameTimeMs;
                if (frame.FrameTimeMs > maxes[best]) maxes[best] = frame.FrameTimeMs;
                mappedByTime = true;
            }
        }

        if (mappedByTime) return;

        // Запасной путь для CSV без столбца времени: сопоставление по накопленным секундам.
        double elapsedSeconds = 0;
        foreach (var frame in frames)
        {
            int bucket = (int)Math.Floor(elapsedSeconds);
            elapsedSeconds += frame.FrameTimeMs / 1000d;
            if (bucket < 0 || bucket >= telemetry.Count) continue;
            counts[bucket]++;
            sums[bucket] += frame.FrameTimeMs;
            if (frame.FrameTimeMs > maxes[bucket]) maxes[bucket] = frame.FrameTimeMs;
        }
    }

    private static double? Average(IEnumerable<double?> values)
    {
        var available = values.Where(v => v.HasValue && double.IsFinite(v.Value)).Select(v => v!.Value).ToArray();
        return available.Length == 0 ? null : available.Average();
    }

    private sealed record DiagnosticEntry(string Category, string Evidence, double MaxMs, int Second, bool Strong);
}
