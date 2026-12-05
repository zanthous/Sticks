#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Sticks.Difficulty;

namespace osu.Game.Rulesets.Sticks.Profiles
{
    /// <summary>
    /// Automatically recalculates locally stored profile scores from older <see cref="SticksDifficultyCalculator.Version"/>
    /// releases against installed beatmaps using the exact judgement channels persisted in <c>scores.bin</c>.
    /// Missing or deleted beatmaps are skipped safely without losing their older records.
    /// </summary>
    internal static class SticksProfileRecalculator
    {
        private static readonly ConcurrentDictionary<string, object> locks = new ConcurrentDictionary<string, object>();

        public sealed record Result(int RecalculatedScores, int RecalculatedMaps, int SkippedMissingMaps);

        public static Result RecalculateMissing(Storage storage, BeatmapManager? beatmaps, int userId, ISet<int> whitelistedSets,
                                                CancellationToken cancellationToken = default)
        {
            if (beatmaps == null) return new Result(0, 0, 0);

            var rulesetInfo = new SticksRuleset().RulesetInfo;
            return RecalculateMissing(storage, md5 =>
            {
                BeatmapInfo? map = beatmaps.QueryBeatmap(b => b.MD5Hash == md5);
                if (map == null || map.BeatmapSet?.DeletePending == true || !SticksProfilePolicy.IsSupportedBeatmapRuleset(map.Ruleset))
                    return null;

                WorkingBeatmap working = beatmaps.GetWorkingBeatmap(map);
                var calculator = new SticksDifficultyCalculator(rulesetInfo, working);
                return calculator.Calculate(Array.Empty<Mod>(), cancellationToken) as SticksDifficultyAttributes;
            }, userId, whitelistedSets, cancellationToken);
        }

        internal static Result RecalculateMissing(Storage storage, Func<string, SticksDifficultyAttributes?> resolveAttributes,
                                                  int userId, ISet<int> whitelistedSets,
                                                  CancellationToken cancellationToken = default)
        {
            string lockKey = storage.GetFullPath("ruleset-data/sticks/profile");
            lock (locks.GetOrAdd(lockKey, _ => new object()))
            {
                return recalculateLocked(storage, resolveAttributes, userId, whitelistedSets, cancellationToken);
            }
        }

        private static Result recalculateLocked(Storage storage, Func<string, SticksDifficultyAttributes?> resolveAttributes,
                                                int userId, ISet<int> whitelistedSets,
                                                CancellationToken cancellationToken)
        {
            int targetVersion = SticksDifficultyCalculator.CurrentVersion;
            var store = new SticksProfileStore(storage);
            var pending = SticksProfilePolicy.RecordsNeedingRecalculation(store.Read(), userId, whitelistedSets, targetVersion);
            if (pending.Length == 0) return new Result(0, 0, 0);

            var performanceCalculator = new SticksPerformanceCalculator();
            var starCache = new SticksStarCache(storage);
            int recalculatedScores = 0;
            int recalculatedMaps = 0;
            int skippedMissingMaps = 0;

            foreach (var group in pending.GroupBy(s => (s.BeatmapId, SourceMd5: s.SourceMd5.ToLowerInvariant())))
            {
                cancellationToken.ThrowIfCancellationRequested();

                string md5 = group.Key.SourceMd5;
                SticksDifficultyAttributes attributes;
                try
                {
                    if (resolveAttributes(md5) is not SticksDifficultyAttributes sticks
                        || sticks.AccuracyObjectCount <= 0
                        || !double.IsFinite(sticks.StarRating))
                    {
                        skippedMissingMaps++;
                        continue;
                    }

                    attributes = sticks;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Logger.Log($"Skipped recalculating Sticks profile beatmap {group.Key.BeatmapId}: {e.Message}");
                    skippedMissingMaps++;
                    continue;
                }

                // Persist the map's star rating before appending its upgraded scores so an interruption
                // mid-batch can never leave upgraded records without cached stars.
                starCache.Set(targetVersion, group.Key.BeatmapId, md5, attributes.StarRating);
                recalculatedMaps++;

                foreach (var score in group)
                {
                    double newPp = performanceCalculator.Calculate(score, attributes).Total;
                    if (!double.IsFinite(newPp) || newPp < 0) continue;

                    var updated = score with
                    {
                        DifficultyVersion = targetVersion,
                        PP = newPp,
                    };

                    if (store.Append(updated))
                        recalculatedScores++;
                }
            }

            return new Result(recalculatedScores, recalculatedMaps, skippedMissingMaps);
        }
    }
}
