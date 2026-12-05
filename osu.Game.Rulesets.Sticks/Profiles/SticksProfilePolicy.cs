#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Sticks.Profiles
{
    internal static class SticksProfilePolicy
    {
        public static bool IsSupportedBeatmapRuleset(IRulesetInfo? ruleset) =>
            ruleset != null && (ruleset.OnlineID == 0
                                || (ruleset.OnlineID < 0 && string.Equals(ruleset.ShortName, "sticks", StringComparison.Ordinal)));

        public static bool TryEncodeMods(IEnumerable<Mod> mods, out uint mask)
        {
            mask = 0;
            return !mods.Any();
        }

        public static bool IsEligible(SticksProfileScore score, ISet<int> whitelistedSets) =>
            score.IsValid && score.Generation == SticksProfileScore.CurrentGeneration && score.MatchesPublishedMap
            && (score.Ranked || whitelistedSets.Contains(score.BeatmapSetId));

        public static SticksProfileScore[] TopPlays(IEnumerable<SticksProfileScore> scores, int userId, ISet<int> whitelistedSets)
        {
            var records = scores.ToArray();
            // A newly played published revision supersedes old checksums, even if its pp is lower.
            // Local edits are never allowed to invalidate a legitimate published revision.
            var currentHashes = currentPublishedHashes(records);
            var eligible = records.Where(s => s.UserId == userId && IsEligible(s, whitelistedSets)
                                              && currentHashes.TryGetValue(s.BeatmapId, out string? hash) && hash == s.SourceMd5)
                                  .ToArray();
            if (eligible.Length == 0) return Array.Empty<SticksProfileScore>();

            // Match the leaderboard service: only the player's latest eligible difficulty version contributes to totals,
            // so deleted maps stuck on an older PP formula cannot mix into recalculated rankings.
            int latestVersion = eligible.Max(s => s.DifficultyVersion);
            return eligible.Where(s => s.DifficultyVersion == latestVersion)
                           .GroupBy(s => s.BeatmapId)
                           .Select(group => group.OrderByDescending(s => s.PP).ThenBy(s => s.PlayedAt).ThenBy(s => s.ScoreId).First())
                           .OrderByDescending(s => s.PP).ThenBy(s => s.PlayedAt).ThenBy(s => s.ScoreId).ToArray();
        }

        /// <summary>
        /// Returns all eligible passes on each beatmap's current published checksum whose <see cref="SticksProfileScore.DifficultyVersion"/>
        /// is older than <paramref name="targetDifficultyVersion"/> so they can be recalculated offline without re-playing.
        /// </summary>
        public static SticksProfileScore[] RecordsNeedingRecalculation(IEnumerable<SticksProfileScore> scores, int userId,
                                                                       ISet<int> whitelistedSets, int targetDifficultyVersion)
        {
            var records = scores.ToArray();
            var currentHashes = currentPublishedHashes(records);
            return records.Where(s => s.UserId == userId && IsEligible(s, whitelistedSets)
                                      && s.DifficultyVersion < targetDifficultyVersion
                                      && currentHashes.TryGetValue(s.BeatmapId, out string? hash) && hash == s.SourceMd5)
                          .ToArray();
        }

        private static Dictionary<int, string> currentPublishedHashes(IEnumerable<SticksProfileScore> records) =>
            records.Where(s => s.IsValid && s.Generation == SticksProfileScore.CurrentGeneration && s.MatchesPublishedMap)
                   .GroupBy(s => s.BeatmapId)
                   .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.PlayedAt).First().SourceMd5);

        // Your profile across computers: this computer's top plays with the ones the leaderboard has from your others.
        // As in TopPlays, the most recently played revision of a map supersedes older ones, then the newest PP version and best pp count.
        public static SticksProfileScore[] Merge(IEnumerable<SticksProfileScore> local, IEnumerable<SticksProfileScore> shared)
        {
            var combined = local.Concat(shared).ToArray();
            if (combined.Length == 0) return Array.Empty<SticksProfileScore>();

            int maxVersion = combined.Max(s => s.DifficultyVersion);
            // Ignore unversioned mock payloads (0) when checking for outdated versions, while preventing real old-version scores
            // from another device from mixing into a newer difficulty version total.
            var aligned = maxVersion > 0
                ? combined.Where(s => s.DifficultyVersion == 0 || s.DifficultyVersion == maxVersion)
                : combined;

            return aligned.GroupBy(s => s.BeatmapId)
                          .Select(group =>
                          {
                              string current = group.OrderByDescending(s => s.PlayedAt).First().SourceMd5;
                              // The sort is stable, so a play the service also has keeps this computer's copy.
                              return group.Where(s => string.Equals(s.SourceMd5, current, StringComparison.OrdinalIgnoreCase))
                                          .OrderByDescending(s => s.PP).ThenBy(s => s.PlayedAt).ThenBy(s => s.ScoreId).First();
                          })
                          .OrderByDescending(s => s.PP).ThenBy(s => s.PlayedAt).ThenBy(s => s.ScoreId).ToArray();
        }

        // The complete local list is retained; only the best 100 contribute to the shared total.
        public static double TotalPP(IEnumerable<SticksProfileScore> topPlays) =>
            topPlays.Take(100).Select((score, index) => score.PP * Math.Pow(0.95, index)).Sum();
    }
}
