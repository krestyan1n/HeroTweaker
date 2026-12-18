using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Services;

public static class TweakIdMigrator
{
    private static readonly Dictionary<string, string> RenamedTweakIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["game_mode_off"] = "game_mode_on"
    };

    public static List<string> Normalize(IEnumerable<string>? ids)
    {
        var result = new List<string>();
        if (ids == null) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ids)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var id = raw.Trim();
            if (RenamedTweakIds.TryGetValue(id, out var replacement)) id = replacement;
            if (seen.Add(id)) result.Add(id);
        }
        return result;
    }
}
