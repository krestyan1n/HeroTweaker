using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public static class ProfileStorageService
{
    private static string DataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker");

    private static string ProfilesPath => Path.Combine(DataRoot, "profiles.json");
    private static string DriftStatePath => Path.Combine(DataRoot, "drift-state.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static List<CustomTweakProfile> LoadCustomProfiles()
    {
        try
        {
            if (!File.Exists(ProfilesPath)) return new List<CustomTweakProfile>();
            var json = File.ReadAllText(ProfilesPath);
            var profiles = JsonSerializer.Deserialize<List<CustomTweakProfile>>(json, JsonOptions) ?? new List<CustomTweakProfile>();
            foreach (var profile in profiles)
            {
                profile.TweakIds ??= new List<string>();
                if (string.IsNullOrWhiteSpace(profile.Id)) profile.Id = Guid.NewGuid().ToString("N");
            }
            return profiles;
        }
        catch
        {
            return new List<CustomTweakProfile>();
        }
    }

    public static void SaveCustomProfiles(IEnumerable<CustomTweakProfile> profiles)
    {
        try
        {
            Directory.CreateDirectory(DataRoot);
            var json = JsonSerializer.Serialize(profiles.ToList(), JsonOptions);
            WriteFileAtomic(ProfilesPath, json);
        }
        catch { }
    }

    public static DriftState? LoadDriftState()
    {
        try
        {
            if (!File.Exists(DriftStatePath)) return null;
            var json = File.ReadAllText(DriftStatePath);
            var state = JsonSerializer.Deserialize<DriftState>(json, JsonOptions) ?? new DriftState();
            state.ExpectedTweakIds ??= new List<string>();
            state.Sessions ??= new List<DriftSessionRecord>();
            foreach (var session in state.Sessions)
            {
                session.TweakNames ??= new List<string>();
                if (string.IsNullOrWhiteSpace(session.Id)) session.Id = Guid.NewGuid().ToString("N");
            }
            return state;
        }
        catch
        {
            return new DriftState();
        }
    }

    public static void SaveDriftState(DriftState state)
    {
        try
        {
            Directory.CreateDirectory(DataRoot);
            var json = JsonSerializer.Serialize(state, JsonOptions);
            WriteFileAtomic(DriftStatePath, json);
        }
        catch { }
    }

    /// <summary>Записывает файл атомарно: через временный файл и переименование, чтобы не оставить половинную запись.</summary>
    private static void WriteFileAtomic(string path, string content)
    {
        string dir = Path.GetDirectoryName(path) ?? DataRoot;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, Path.GetFileName(path) + ".tmp");
        File.WriteAllText(tempPath, content, new System.Text.UTF8Encoding(false));
        if (File.Exists(path))
        {
            File.Replace(tempPath, path, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, path);
        }
    }
}
