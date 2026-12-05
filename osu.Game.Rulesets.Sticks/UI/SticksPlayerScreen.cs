#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Game.Beatmaps;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Overlays;
using osu.Game.Overlays.Profile.Sections;
using osu.Game.Resources.Localisation.Web;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.UI.Profile;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Play;

namespace osu.Game.Rulesets.Sticks.UI
{
    /// <summary>
    /// A player's shared Sticks top plays as the community leaderboard has them, with their uploaded replays.
    /// </summary>
    internal partial class SticksPlayerScreen : OsuScreen
    {
        // Title is not overridden: osu! changed its type after 2026.1117.0, and one source has to build against both.
        public override bool HideOverlaysOnEnter => true;
        public override float BackgroundParallaxAmount => 0;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        [Resolved] private Storage storage { get; set; } = null!;
        [Resolved] private IAPIProvider api { get; set; } = null!;
        [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
        [Resolved(CanBeNull = true)] private OsuGame? game { get; set; }

        private readonly SticksLeaderboardClient.Player player;
        private readonly Func<Storage, SticksLeaderboardClient> createClient;
        private readonly string initialRuleset;
        private readonly Func<double, ScoreRank> rankFor = SticksProfileSummary.CreateRankLookup();
        private readonly Container userHeader;
        private readonly SticksProfileStatistics statistics;
        private readonly SticksProfileSection plays;
        private readonly SticksRulesetSelector rulesetSelector;
        private readonly SticksSharedReplayPlayer replays;
        private IReadOnlyList<SticksLeaderboardClient.RulesetSummary> availableRulesets;
        private string activeRuleset;
        private int loadVersion;
        private bool disposed;

        public SticksPlayerScreen(SticksLeaderboardClient.Player player, Func<Storage, SticksLeaderboardClient> createClient)
            : this(player, createClient, "sticks", null)
        {
        }

        public SticksPlayerScreen(SticksLeaderboardClient.Player player, Func<Storage, SticksLeaderboardClient> createClient,
                                  string initialRuleset, IReadOnlyList<SticksLeaderboardClient.RulesetSummary>? availableRulesets = null)
        {
            this.player = player;
            this.createClient = createClient;
            this.initialRuleset = string.IsNullOrWhiteSpace(initialRuleset) ? "sticks" : initialRuleset;
            activeRuleset = this.initialRuleset;
            this.availableRulesets = availableRulesets ?? Array.Empty<SticksLeaderboardClient.RulesetSummary>();

            InternalChildren = new Drawable[]
            {
                replays = new SticksSharedReplayPlayer(createClient, startReplay),
                new Box { RelativeSizeAxes = Axes.Both, Colour = colourProvider.Background5 },
                new OsuScrollContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
                        // Leaves room for the global back button.
                        Padding = new MarginPadding { Bottom = 80 },
                        Children = new Drawable[]
                        {
                            new SticksProfileTitleHeader(),
                            userHeader = new Container { RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y },
                            statistics = new SticksProfileStatistics(),
                            new SticksProfileCard
                            {
                                Child = plays = new SticksProfileSection(UsersStrings.ShowExtraTopRanksBestTitle, CounterVisibilityState.AlwaysVisible,
                                    "Shared on the community leaderboard · No Mod")
                                {
                                    HeaderExtra = rulesetSelector = new SticksRulesetSelector
                                    {
                                        SelectionChanged = selectRuleset,
                                    },
                                    ColumnHeader = new SticksProfilePlayRow.ColumnHeader(),
                                },
                            },
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            showUser(new APIUser { Id = player.UserId, Username = player.Username });
            updateRankHeader();
            rulesetSelector.SetRulesets(availableRulesets, activeRuleset);

            // The leaderboard only knows the name; lazer's API adds the cover and country when signed in.
            if (api.IsLoggedIn)
            {
                var request = new GetUserRequest(player.UserId);
                request.Success += user => Schedule(() =>
                {
                    if (!disposed) showUser(user);
                });
                api.Queue(request);
            }

            if (availableRulesets.Count == 0)
                discoverRulesets();

            loadPlays();
        }

        private async void discoverRulesets()
        {
            try
            {
                var discovered = await createClient(storage).GetRulesets().ConfigureAwait(false);
                Schedule(() =>
                {
                    if (disposed) return;
                    availableRulesets = discovered;
                    rulesetSelector.SetRulesets(discovered, activeRuleset);
                });
            }
            catch
            {
                // Single-mode fallback if discovery is unavailable.
            }
        }

        private void selectRuleset(string rulesetId)
        {
            if (string.Equals(activeRuleset, rulesetId, StringComparison.Ordinal)) return;
            activeRuleset = rulesetId;
            updateRankHeader();
            loadPlays();
        }

        private string rulesetDisplayName(string rulesetId) =>
            availableRulesets.FirstOrDefault(r => string.Equals(r.Id, rulesetId, StringComparison.Ordinal))?.Name
            ?? (rulesetId.Length > 0 ? char.ToUpperInvariant(rulesetId[0]) + rulesetId[1..] : rulesetId);

        private void updateRankHeader()
        {
            if (string.Equals(activeRuleset, initialRuleset, StringComparison.Ordinal))
            {
                string label = player.IsCurrent
                    ? $"{player.PP:N0}pp on the community leaderboard"
                    : $"{player.PP:N0}pp on the previous PP leaderboard";
                statistics.SetGlobalRank(player.Rank, label);
            }
            else
                statistics.SetGlobalRank(null, $"Viewing {rulesetDisplayName(activeRuleset)} top plays");
        }

        private void showUser(APIUser user) => userHeader.Child = new SticksProfileUserHeader(user, new RoundedButton
        {
            Width = 130, Height = 32, Text = "osu! profile", BackgroundColour = colourProvider.Background2,
            Action = () => game?.ShowUser(user),
        });

        private async void loadPlays()
        {
            int version = ++loadVersion;
            string ruleset = activeRuleset;
            bool isSticks = string.Equals(ruleset, "sticks", StringComparison.Ordinal);
            string displayName = rulesetDisplayName(ruleset);

            plays.ClearItems();
            plays.Count = 0;
            plays.ShowLoading();
            try
            {
                var page = await createClient(storage).FindTopPlays(ruleset, player.UserId).ConfigureAwait(false);
                if (page == null)
                {
                    Schedule(() =>
                    {
                        if (disposed || version != loadVersion) return;
                        statistics.SetSummary(SticksProfileSummary.From(Array.Empty<SticksProfileScore>(), rankFor));
                        plays.Count = 0;
                        plays.Note = $"{displayName} · No Mod";
                        plays.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Trophy, "No shared plays",
                            $"{player.Username} hasn't shared any {displayName} top plays yet."));
                    });
                    return;
                }

                string modeName = string.IsNullOrWhiteSpace(page.Name) ? displayName : page.Name;
                var described = await Task.Run(() => describe(page.Entries, ruleset, modeName)).ConfigureAwait(false);
                var summary = SticksProfileSummary.From(described.Select(d => d.Play.Score).ToArray(), rankFor);
                // The service's own total, rather than one recomputed from the plays it returned.
                if (page.Player.PP is double total) summary = summary with { PP = total };
                var customHeaderColumns = page.Entries.FirstOrDefault(e => e.DisplayStats is { Length: > 0 })?.DisplayStats;

                Schedule(() =>
                {
                    if (disposed || version != loadVersion) return;
                    statistics.SetSummary(summary);
                    plays.Count = page.Total;
                    plays.Note = formatSectionNote(modeName, page);
                    plays.ColumnHeader = new SticksProfilePlayRow.ColumnHeader(customHeaderColumns, useDefaultSticksColumns: isSticks);
                    plays.ClearItems();
                    plays.ClearNotice();
                    foreach (var (play, remote) in described)
                    {
                        Action? watch = isSticks
                            ? () => replays.Watch(remote, new APIUser { Id = player.UserId, Username = player.Username })
                            : null;
                        plays.AddItem(new SticksProfilePlayRow(play, watch));
                    }
                    if (described.Length == 0)
                        plays.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Trophy, "No shared plays",
                            $"{player.Username} hasn't shared any {modeName} top plays yet."));
                });
            }
            catch (Exception e)
            {
                Logger.Log($"Could not load {ruleset} top plays for player {player.UserId}: {e}");
                Schedule(() =>
                {
                    if (disposed || version != loadVersion) return;
                    plays.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.ExclamationTriangle, "Couldn't load top plays",
                        e is InvalidOperationException ? e.Message : "Check your connection and try again.", "Retry", loadPlays));
                });
            }
        }

        private static string formatSectionNote(string modeName, SticksLeaderboardClient.TopPlays page)
        {
            if (!page.Player.IsCurrent)
                return $"{modeName} · Previous PP version · No Mod";

            if (page.PPVersion > 0)
                return $"{modeName} · PP v{page.PPVersion} · No Mod";

            return $"{modeName} · Shared on the community leaderboard · No Mod";
        }

        private (SticksProfilePlay Play, SticksLeaderboardClient.RemotePlay Remote)[] describe(
            IEnumerable<SticksLeaderboardClient.RemotePlay> entries, string ruleset, string modeName)
        {
            bool isSticks = string.Equals(ruleset, "sticks", StringComparison.Ordinal);
            var local = isSticks ? new SticksReplayStore(storage) : null;
            var downloads = isSticks ? SticksReplayStore.Downloads(storage) : null;
            var cachedStars = isSticks ? new SticksStarCache(storage).ReadAll() : null;

            return entries.Select((entry, i) =>
            {
                var score = entry.ToScore(player.UserId);
                Guid scoreId = score.ScoreId;
                int beatmapId = entry.BeatmapId;
                bool needsMap = entry.Title == null || (entry.StarRating == null && entry.StandardStarRating == null);
                BeatmapInfo? map = needsMap ? beatmaps.QueryBeatmap(b => b.OnlineID == beatmapId) : null;
                if (map?.BeatmapSet?.DeletePending == true) map = null;
                string fallback = $"Beatmap {beatmapId}";
                var title = entry.Title != null ? new RomanisableString(entry.Title, entry.Title)
                    : map != null ? new RomanisableString(map.Metadata.TitleUnicode, map.Metadata.Title) : new RomanisableString(fallback, fallback);
                RomanisableString? artist = entry.Artist != null ? new RomanisableString(entry.Artist, entry.Artist)
                    : map != null ? new RomanisableString(map.Metadata.ArtistUnicode, map.Metadata.Artist) : null;

                double? starRating = null;
                bool isStandardFallback = false;
                if (entry.StarRating is double rulesetSr && double.IsFinite(rulesetSr) && rulesetSr > 0)
                    starRating = rulesetSr;
                else if (cachedStars != null && entry.DifficultyVersion > 0
                         && cachedStars.TryGetValue(SticksStarCache.MakeKey(entry.DifficultyVersion, beatmapId, entry.SourceMd5), out double cached)
                         && cached > 0)
                    starRating = cached;
                else if (entry.StandardStarRating is double stdSr && double.IsFinite(stdSr) && stdSr > 0)
                {
                    starRating = stdSr;
                    isStandardFallback = true;
                }
                else if (map != null && map.Ruleset.OnlineID == 0 && double.IsFinite(map.StarRating) && map.StarRating > 0)
                {
                    starRating = map.StarRating;
                    isStandardFallback = true;
                }

                bool hasReplay = isSticks && (entry.Replay?.Available == true || local!.Contains(scoreId) || downloads!.Contains(scoreId));
                return (new SticksProfilePlay(score, (entry.Rank ?? i + 1) - 1, title, artist, entry.Difficulty ?? map?.DifficultyName,
                    rankFor(entry.Accuracy), hasReplay, starRating, isStandardFallback, modeName, entry.DisplayStats, entry.MissCount), entry);
            }).ToArray();
        }

        private void startReplay(Score score, BeatmapInfo map)
        {
            if (disposed || !this.IsCurrentScreen()) return;
            Beatmap.Value = beatmaps.GetWorkingBeatmap(map);
            this.Push(new ReplayPlayerLoader(score));
        }

        protected override void Dispose(bool isDisposing)
        {
            disposed = true;
            base.Dispose(isDisposing);
        }
    }
}
