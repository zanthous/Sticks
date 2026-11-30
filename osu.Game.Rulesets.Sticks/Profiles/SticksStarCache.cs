#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using osu.Framework.Platform;

namespace osu.Game.Rulesets.Sticks.Profiles
{
    /// <summary>
    /// Atomic local cache mapping <c>difficultyVersion:beatmapId:sourceMd5</c> to the computed No Mod Sticks star rating.
    /// Keeps <c>scores.bin</c> v1 binary format unchanged while making Sticks star difficulty available offline and during sync.
    /// </summary>
    internal sealed class SticksStarCache
    {
        private const string filename = "stars.json";
        private const int max_entries = 5000;
        private const long max_file_bytes = 2 * 1024 * 1024;
        private static readonly object fileLock = new object();
        private static readonly JsonSerializerOptions json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private readonly Storage storage;

        public SticksStarCache(Storage root)
        {
            storage = root.GetStorageForDirectory("ruleset-data/sticks/profile");
        }

        public static string MakeKey(int difficultyVersion, int beatmapId, string sourceMd5) =>
            $"{difficultyVersion}:{beatmapId}:{sourceMd5.ToLowerInvariant()}";

        public double? TryGet(int difficultyVersion, int beatmapId, string sourceMd5)
        {
            if (difficultyVersion <= 0 || beatmapId <= 0 || string.IsNullOrEmpty(sourceMd5)) return null;
            var entries = ReadAll();
            return entries.TryGetValue(MakeKey(difficultyVersion, beatmapId, sourceMd5), out double sr) ? sr : null;
        }

        public Dictionary<string, double> ReadAll()
        {
            lock (fileLock) return readUnsafe();
        }

        public void Set(int difficultyVersion, int beatmapId, string sourceMd5, double starRating)
        {
            SetRange(new[] { (difficultyVersion, beatmapId, sourceMd5, starRating) });
        }

        public void SetRange(IEnumerable<(int DifficultyVersion, int BeatmapId, string SourceMd5, double StarRating)> updates)
        {
            var valid = updates.Where(u => u.DifficultyVersion > 0 && u.BeatmapId > 0 && !string.IsNullOrEmpty(u.SourceMd5)
                                           && double.IsFinite(u.StarRating) && u.StarRating >= 0 && u.StarRating <= 100)
                               .ToArray();
            if (valid.Length == 0) return;

            lock (fileLock)
            {
                var entries = readUnsafe();
                bool changed = false;

                foreach (var (ver, beatmapId, md5, sr) in valid)
                {
                    string key = MakeKey(ver, beatmapId, md5);
                    if (!entries.TryGetValue(key, out double existing) || Math.Abs(existing - sr) > 1e-6)
                    {
                        entries[key] = sr;
                        changed = true;
                    }
                }

                if (!changed) return;

                if (entries.Count > max_entries)
                {
                    // Prefer keeping newer difficulty versions when trimming an overgrown cache.
                    entries = entries.OrderByDescending(kvp => parseVersion(kvp.Key))
                                     .Take(max_entries)
                                     .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                }

                try
                {
                    const string temporary = filename + ".tmp";
                    using (var stream = storage.GetStream(temporary, FileAccess.Write, FileMode.Create))
                        JsonSerializer.Serialize(stream, entries, json);
                    File.Move(storage.GetFullPath(temporary), storage.GetFullPath(filename), true);
                }
                catch (IOException)
                {
                    // Cache write failures must never break recording, recalculation or profile display.
                }
            }
        }

        private Dictionary<string, double> readUnsafe()
        {
            if (!storage.Exists(filename)) return new Dictionary<string, double>(StringComparer.Ordinal);
            try
            {
                using var stream = storage.GetStream(filename, FileAccess.Read);
                if (stream.Length > max_file_bytes) return new Dictionary<string, double>(StringComparer.Ordinal);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, double>>(stream, json);
                if (loaded == null) return new Dictionary<string, double>(StringComparer.Ordinal);

                var clean = new Dictionary<string, double>(loaded.Count, StringComparer.Ordinal);
                foreach (var (k, v) in loaded)
                {
                    if (double.IsFinite(v) && v >= 0 && v <= 100)
                        clean[k] = v;
                }
                return clean;
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return new Dictionary<string, double>(StringComparer.Ordinal);
            }
        }

        private static int parseVersion(string key)
        {
            int colon = key.IndexOf(':');
            return colon > 0 && int.TryParse(key.AsSpan(0, colon), out int v) ? v : 0;
        }
    }
}
