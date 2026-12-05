#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Overlays;
using osu.Game.Overlays.Notifications;
using osu.Game.Overlays.Profile.Sections;
using osu.Game.Resources.Localisation.Web;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.UI.Profile;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Play;
using osuTK;

namespace osu.Game.Rulesets.Sticks.UI
{
    internal partial class SticksProfileScreen : OsuScreen
    {
        private const int page_size = 50;
        private static readonly IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> no_shared_plays = new Dictionary<Guid, SticksLeaderboardClient.RemotePlay>();

        // Title is not overridden: osu! changed its type after 2026.1117.0, and one source has to build against both.
        public override bool HideOverlaysOnEnter => true;
        public override float BackgroundParallaxAmount => 0;

        // Purple matches the overlap colour used where both sticks meet.
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        [Resolved] private Storage storage { get; set; } = null!;
        [Resolved] private IAPIProvider api { get; set; } = null!;
        [Resolved] private ScoreManager scores { get; set; } = null!;
        [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
        [Resolved(CanBeNull = true)] private RealmAccess? realm { get; set; }
        [Resolved] private GameHost host { get; set; } = null!;
        [Resolved(CanBeNull = true)] private INotificationOverlay? notifications { get; set; }

        private readonly Func<Storage, SticksLeaderboardClient> createClient;
        private readonly Func<double, ScoreRank> rankFor;
        private readonly Bindable<SticksProfileTab> tab = new Bindable<SticksProfileTab>();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private IBindable<APIUser> localUser = null!;

        private readonly Container userHeader;
        private readonly SticksProfileStatistics statistics;
        private readonly SticksProfileSection topPlaysSection;
        private readonly SticksProfileSection leaderboardSection;
        private readonly SticksRulesetSelector leaderboardRulesetSelector;
        private readonly SticksPPVersionStepper leaderboardVersionStepper;
        private readonly SticksSharedReplayPlayer sharedReplays;
        private SticksScoreSharingPanel sharing = null!;

        private SticksProfileScore[] topPlays = Array.Empty<SticksProfileScore>();
        // Your plays as the leaderboard has them, including ones set on your other computers.
        private IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> sharedPlays = no_shared_plays;
        private SticksLeaderboardClient.RulesetSummary[]? availableRulesets;
        private string selectedLeaderboardRuleset = "sticks";
        private int? selectedLeaderboardDifficultyVersion;
        private int? shownUserId;
        private int profileVersion;
        private int showSerial;
        private int leaderboardVersion;
        private int leaderboardOffset;
        private bool leaderboardRequested;
        private CancellationTokenSource? accountOperation;
        private bool disposed;

        public SticksProfileScreen()
            : this(storage => new SticksLeaderboardClient(storage))
        {
        }

        internal SticksProfileScreen(Func<Storage, SticksLeaderboardClient> createClient)
        {
            this.createClient = createClient;

            rankFor = SticksProfileSummary.CreateRankLookup();

            InternalChildren = new Drawable[]
            {
                sharedReplays = new SticksSharedReplayPlayer(createClient, startReplay),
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
                            new TabBar { Current = tab },
                            new SticksProfileCard
                            {
                                Children = new Drawable[]
                                {
                                    topPlaysSection = new SticksProfileSection(UsersStrings.ShowExtraTopRanksBestTitle, CounterVisibilityState.AlwaysVisible,
                                        "Each play is weighted by its position · the best 100 count toward your pp")
                                    {
                                        MoreAction = showMorePlays,
                                        ColumnHeader = new SticksProfilePlayRow.ColumnHeader(),
                                    },
                                    leaderboardSection = new SticksProfileSection("Community Leaderboard", CounterVisibilityState.AlwaysHidden,
                                        "Opt-in · select a player to see their top plays")
                                    {
                                        HeaderExtra = new Container
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Children = new Drawable[]
                                            {
                                                leaderboardRulesetSelector = new SticksRulesetSelector
                                                {
                                                    Anchor = Anchor.CentreLeft,
                                                    Origin = Anchor.CentreLeft,
                                                    SelectionChanged = selectLeaderboardRuleset,
                                                },
                                                leaderboardVersionStepper = new SticksPPVersionStepper
                                                {
                                                    Anchor = Anchor.CentreRight,
                                                    Origin = Anchor.CentreRight,
                                                    SelectionChanged = selectLeaderboardVersion,
                                                },
                                            },
                                        },
                                        MoreAction = () => loadLeaderboard(),
                                    },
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
            tab.BindValueChanged(t => showTab(t.NewValue), true);
            localUser = api.LocalUser.GetBoundCopy();
            localUser.BindValueChanged(_ => Schedule(onUserChanged));
            onUserChanged();
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);
            refresh();
        }

        private int userId => Math.Max(0, api.LocalUser.Value.Id);

        private void onUserChanged()
        {
            // The API also replaces the user object when refreshing its details; only a different account matters here.
            if (shownUserId == userId) return;
            shownUserId = userId;

            cancelAccountOperation();
            userHeader.Child = new SticksProfileUserHeader(userId > 0 ? api.LocalUser.Value : null, sharing = new SticksScoreSharingPanel
            {
                Connect = connect,
                Disconnect = disconnect,
                Cancel = cancelAccountOperation,
            });
            updateSharingState();
            refresh();
            // Retries any plays whose upload failed earlier, e.g. while offline.
            if (sharing.State == SticksSharingState.On) sync();
            resetLeaderboard();
        }

        private void showTab(SticksProfileTab value)
        {
            var (shown, hidden) = value == SticksProfileTab.TopPlays ? (topPlaysSection, leaderboardSection) : (leaderboardSection, topPlaysSection);
            hidden.Hide();
            shown.FadeInFromZero(300, Easing.OutQuint);
            if (value == SticksProfileTab.Leaderboard && !leaderboardRequested) loadLeaderboard();
        }

        #region Top plays

        private async void refresh()
        {
            if (disposed) return;
            int version = ++profileVersion;
            int user = userId;
            // Plays from your other computers come from the leaderboard, which is only contacted once you've opted in here.
            bool includeShared = user > 0 && sharingEnabled;
            if (topPlays.Length == 0) topPlaysSection.ShowLoading();

            SticksProfileScore[] local;
            SticksProfilePlay[] localDescribed;
            SticksProfileRecalculator.Result recalc;
            try
            {
                (local, recalc) = await Task.Run(async () =>
                {
                    await SticksProfileTracker.WaitForPending().ConfigureAwait(false);
                    var whitelist = createClient(storage).WhitelistedSets;
                    var store = new SticksProfileStore(storage);
                    var all = store.Read();
                    var result = new SticksProfileRecalculator.Result(0, 0, 0);
                    if (SticksProfilePolicy.RecordsNeedingRecalculation(all, user, whitelist, SticksDifficultyCalculator.CurrentVersion).Length > 0)
                    {
                        result = SticksProfileRecalculator.RecalculateMissing(storage, beatmaps, user, whitelist, lifetime.Token);
                        // Read again even when this call upgraded nothing: a sync may have done the upgrading
                        // while this call waited for it, and the list read above would then be half upgraded.
                        all = store.Read();
                    }
                    return (SticksProfilePolicy.TopPlays(all, user, whitelist), result);
                }).ConfigureAwait(false);
                localDescribed = await show(version, local, no_shared_plays, includeShared).ConfigureAwait(false);
                if (recalc.RecalculatedScores > 0 && includeShared)
                {
                    Schedule(() =>
                    {
                        if (!disposed && sharing.State == SticksSharingState.On) sync();
                    });
                }
            }
            catch (Exception e)
            {
                showError(version, e);
                return;
            }

            if (!includeShared) return;

            var merged = local;
            var shared = no_shared_plays;
            try
            {
                var page = await createClient(storage).FindTopPlays(user).ConfigureAwait(false);
                if (page != null && page.Player.UserId == user)
                {
                    var plays = page.Entries.Where(p => p.Generation == SticksProfileScore.CurrentGeneration)
                                    .Select(p => (Play: p, Score: p.ToScore(user))).Where(p => p.Score.ScoreId != Guid.Empty).ToArray();
                    merged = SticksProfilePolicy.Merge(local, plays.Select(p => p.Score));
                    shared = plays.GroupBy(p => p.Score.ScoreId).ToDictionary(g => g.Key, g => g.First().Play);
                }
            }
            catch (Exception e)
            {
                // This computer's plays are shown either way.
                Logger.Log($"Could not load Sticks plays shared from your other computers: {e}");
            }

            try
            {
                bool samePlays = local.Length > 0 && merged.Select(s => s.ScoreId).SequenceEqual(local.Select(s => s.ScoreId));
                if (samePlays && !sharedImprovesVisiblePlays(localDescribed, shared))
                {
                    Schedule(() =>
                    {
                        if (!disposed && version == profileVersion) sharedPlays = shared;
                    });
                }
                else
                    await show(version, merged, shared, false).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                showError(version, e);
            }
        }

        private bool sharedImprovesVisiblePlays(SticksProfilePlay[] displayed, IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> shared)
        {
            SticksReplayStore? downloads = null;

            foreach (var play in displayed)
            {
                if (!shared.TryGetValue(play.Score.ScoreId, out var remote)) continue;
                if ((play.StarRating == null || play.IsStandardStarFallback) && remote.StarRating > 0) return true;
                if (play.StarRating == null && remote.StandardStarRating > 0) return true;
                if (play.Difficulty == null && (!string.IsNullOrEmpty(remote.Title) || !string.IsNullOrEmpty(remote.Difficulty))) return true;

                // The same two ways describe() finds a replay for a play the leaderboard has.
                if (!play.HasReplay
                    && (remote.Replay?.Available == true || (downloads ??= SticksReplayStore.Downloads(storage)).Contains(play.Score.ScoreId)))
                    return true;
            }

            return false;
        }

        private async Task<SticksProfilePlay[]> show(int version, SticksProfileScore[] top, IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> shared, bool sharedPending)
        {
            var plays = await Task.Run(() => describe(top, shared, 0)).ConfigureAwait(false);
            var summary = SticksProfileSummary.From(top, rankFor);

            Schedule(() =>
            {
                if (disposed || version != profileVersion) return;
                int serial = ++showSerial;
                topPlays = top;
                sharedPlays = shared;
                statistics.SetSummary(summary);
                topPlaysSection.Count = top.Length;

                if (plays.Length == 0)
                {
                    topPlaysSection.ClearItems();
                    topPlaysSection.SetMoreAvailable(false);
                    // Plays from your other computers may still arrive.
                    if (sharedPending)
                        topPlaysSection.ShowLoading();
                    else
                    {
                        topPlaysSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Trophy, "No top plays yet",
                            "New No Mod passes on ranked osu! beatmaps and approved sets are tracked here. Plays from before tracking began aren't included."
                            + (sharing.State == SticksSharingState.Off ? " Turn on score sharing to include plays from your other computers." : "")));
                    }
                    return;
                }

                var rows = plays.Select(play => new SticksProfilePlayRow(play, () => watch(play.Score.ScoreId))).ToArray();
                LoadComponentsAsync(rows, loaded =>
                {
                    if (disposed || version != profileVersion || serial != showSerial)
                    {
                        foreach (var row in loaded)
                            row.Dispose();
                        return;
                    }
                    topPlaysSection.ClearItems();
                    topPlaysSection.ClearNotice();
                    foreach (var row in loaded)
                        topPlaysSection.AddItem(row);
                    topPlaysSection.SetMoreAvailable(top.Length > topPlaysSection.ItemCount);
                    // "Show more" pressed while these rows were loading counted the rows they replace. Its page
                    // would land in the wrong place, so it is dropped, and the button is there to press again.
                    showSerial++;
                }, lifetime.Token);
            });

            return plays;
        }

        private void showError(int version, Exception e)
        {
            Logger.Error(e, "Could not open the Sticks profile.");
            Schedule(() =>
            {
                if (disposed || version != profileVersion) return;
                topPlaysSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.ExclamationTriangle, "Couldn't load your top plays",
                    e is InvalidOperationException ? e.Message : "See the runtime log for details. Your saved scores are unaffected.", "Retry", refresh));
            });
        }

        private async void showMorePlays()
        {
            int version = profileVersion;
            int serial = showSerial;
            var top = topPlays;
            var shared = sharedPlays;
            int start = topPlaysSection.ItemCount;
            try
            {
                var plays = await Task.Run(() => describe(top, shared, start)).ConfigureAwait(false);
                Schedule(() =>
                {
                    if (disposed || version != profileVersion || serial != showSerial) return;
                    var rows = plays.Select(play => new SticksProfilePlayRow(play, () => watch(play.Score.ScoreId))).ToArray();
                    LoadComponentsAsync(rows, loaded =>
                    {
                        if (disposed || version != profileVersion || serial != showSerial)
                        {
                            foreach (var row in loaded)
                                row.Dispose();
                            return;
                        }
                        foreach (var row in loaded)
                            topPlaysSection.AddItem(row);
                        topPlaysSection.SetMoreAvailable(top.Length > topPlaysSection.ItemCount);
                    }, lifetime.Token);
                });
            }
            catch (Exception e)
            {
                Logger.Error(e, "Could not load more Sticks top plays.");
                Schedule(() => topPlaysSection.SetMoreAvailable(true));
            }
        }

        private readonly record struct LocalPlayMetadata(
            bool HasScoreBeatmap,
            bool HasBeatmap,
            string? Title,
            string? TitleUnicode,
            string? Artist,
            string? ArtistUnicode,
            string? DifficultyName,
            double StandardStarRating,
            BeatmapInfo? DetachedForStarCalculation);

        private SticksProfilePlay[] describe(IReadOnlyList<SticksProfileScore> top, IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> shared, int start)
        {
            var slice = top.Skip(start).Take(page_size).ToArray();
            if (slice.Length == 0) return Array.Empty<SticksProfilePlay>();

            var downloads = SticksReplayStore.Downloads(storage);
            var starCache = new SticksStarCache(storage);
            var cachedStars = starCache.ReadAll();
            var computedStars = new List<(int DifficultyVersion, int BeatmapId, string SourceMd5, double StarRating)>();
            RulesetInfo? rulesetInfo = null;

            LocalPlayMetadata[] metadata = lookupLocalMetadata(slice, shared, cachedStars);
            var described = new SticksProfilePlay[slice.Length];

            for (int i = 0; i < slice.Length; i++)
            {
                SticksProfileScore entry = slice[i];
                LocalPlayMetadata local = metadata[i];
                Guid scoreId = entry.ScoreId;
                int beatmapId = entry.BeatmapId;
                shared.TryGetValue(scoreId, out var remote);

                string fallback = $"Beatmap {beatmapId}";
                // Plays from your other computers may be on maps that aren't installed here; the leaderboard knows most titles.
                var title = local.HasBeatmap ? new RomanisableString(local.TitleUnicode, local.Title)
                    : remote?.Title != null ? new RomanisableString(remote.Title, remote.Title) : new RomanisableString(fallback, fallback);
                RomanisableString? artist = local.HasBeatmap ? new RomanisableString(local.ArtistUnicode, local.Artist)
                    : remote?.Artist != null ? new RomanisableString(remote.Artist, remote.Artist) : null;
                bool hasReplay = (local.HasScoreBeatmap && storage.Exists($"ruleset-data/sticks/replays/{scoreId:N}.stkr"))
                                 || (remote != null && (remote.Replay?.Available == true || downloads.Contains(scoreId)));
                var (starRating, isStandardFallback) = resolveStarRating(entry, remote, local, cachedStars, computedStars, ref rulesetInfo);
                described[i] = new SticksProfilePlay(entry, start + i, title, artist, local.DifficultyName ?? remote?.Difficulty,
                    rankFor(entry.Accuracy), hasReplay, starRating, isStandardFallback);
            }

            if (computedStars.Count > 0)
                starCache.SetRange(computedStars);

            return described;
        }

        private LocalPlayMetadata[] lookupLocalMetadata(
            SticksProfileScore[] slice,
            IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> shared,
            Dictionary<string, double> cachedStars)
        {
            var results = new LocalPlayMetadata[slice.Length];
            bool foundAny = false;

            if (realm != null)
            {
                // One read transaction without detaching BeatmapSetInfo graphs for cached plays.
                realm.Run(r =>
                {
                    for (int i = 0; i < slice.Length; i++)
                    {
                        var entry = slice[i];
                        ScoreInfo? score = r.Find<ScoreInfo>(entry.ScoreId);
                        BeatmapInfo? map = score != null && !score.DeletePending ? score.BeatmapInfo : null;
                        bool hasScoreBeatmap = map != null;
                        map ??= r.All<BeatmapInfo>().FirstOrDefault(b => b.OnlineID == entry.BeatmapId);
                        if (map?.BeatmapSet?.DeletePending == true) map = null;
                        results[i] = extractMetadata(entry, hasScoreBeatmap, map, shared, cachedStars, detachIfStarNeeded: true);
                        foundAny |= results[i].HasBeatmap || hasScoreBeatmap;
                    }
                });
            }

            // This database knows some of the plays, so it is the game's own, and what it did not find is a map
            // that is not installed here. Asking the managers about those again would only repeat the misses.
            if (foundAny) return results;

            // Fall back to ScoreManager/BeatmapManager when nothing was found in the resolved Realm
            // (for example, when tests inject a ScoreManager backed by an isolated RealmAccess).
            for (int i = 0; i < slice.Length; i++)
            {
                if (results[i].HasBeatmap) continue;

                var entry = slice[i];
                ScoreInfo? info = scores.Query(s => s.ID == entry.ScoreId && !s.DeletePending);
                BeatmapInfo? map = info?.BeatmapInfo ?? beatmaps.QueryBeatmap(b => b.OnlineID == entry.BeatmapId);
                if (map?.BeatmapSet?.DeletePending == true) map = null;
                if (map != null || info?.BeatmapInfo != null)
                    results[i] = extractMetadata(entry, info?.BeatmapInfo != null, map, shared, cachedStars, detachIfStarNeeded: false);
            }

            return results;
        }

        private static LocalPlayMetadata extractMetadata(
            SticksProfileScore entry,
            bool hasScoreBeatmap,
            BeatmapInfo? map,
            IReadOnlyDictionary<Guid, SticksLeaderboardClient.RemotePlay> shared,
            Dictionary<string, double> cachedStars,
            bool detachIfStarNeeded)
        {
            if (map == null)
                return new LocalPlayMetadata(hasScoreBeatmap, false, null, null, null, null, null, 0, null);

            BeatmapInfo? detached = null;
            if (entry.DifficultyVersion == SticksDifficultyCalculator.CurrentVersion
                && SticksProfilePolicy.IsSupportedBeatmapRuleset(map.Ruleset)
                && string.Equals(map.MD5Hash, entry.SourceMd5, StringComparison.OrdinalIgnoreCase))
            {
                string key = SticksStarCache.MakeKey(entry.DifficultyVersion, entry.BeatmapId, entry.SourceMd5);
                bool hasCached = cachedStars.TryGetValue(key, out double cached) && cached > 0;
                bool hasRemote = shared.TryGetValue(entry.ScoreId, out var remote) && remote.StarRating is double r && double.IsFinite(r) && r > 0;
                if (!hasCached && !hasRemote)
                    detached = detachIfStarNeeded ? map.Detach() : map;
            }

            return new LocalPlayMetadata(
                hasScoreBeatmap,
                true,
                map.Metadata.Title,
                map.Metadata.TitleUnicode,
                map.Metadata.Artist,
                map.Metadata.ArtistUnicode,
                map.DifficultyName,
                map.Ruleset.OnlineID == 0 ? map.StarRating : 0,
                detached);
        }

        private (double? StarRating, bool IsStandardFallback) resolveStarRating(
            SticksProfileScore entry,
            SticksLeaderboardClient.RemotePlay? remote,
            LocalPlayMetadata local,
            Dictionary<string, double> cachedStars,
            List<(int DifficultyVersion, int BeatmapId, string SourceMd5, double StarRating)> computedStars,
            ref RulesetInfo? rulesetInfo)
        {
            string key = SticksStarCache.MakeKey(entry.DifficultyVersion, entry.BeatmapId, entry.SourceMd5);
            if (entry.DifficultyVersion > 0 && cachedStars.TryGetValue(key, out double cached) && cached > 0)
                return (cached, false);

            if (remote?.StarRating is double remoteStars && double.IsFinite(remoteStars) && remoteStars > 0)
            {
                if (entry.DifficultyVersion > 0)
                {
                    cachedStars[key] = remoteStars;
                    computedStars.Add((entry.DifficultyVersion, entry.BeatmapId, entry.SourceMd5, remoteStars));
                }
                return (remoteStars, false);
            }

            if (local.DetachedForStarCalculation is BeatmapInfo map)
            {
                try
                {
                    rulesetInfo ??= new SticksRuleset().RulesetInfo;
                    WorkingBeatmap working = beatmaps.GetWorkingBeatmap(map);
                    var calculator = new SticksDifficultyCalculator(rulesetInfo, working);
                    if (calculator.Calculate(Array.Empty<Mod>(), lifetime.Token) is SticksDifficultyAttributes sticks
                        && sticks.AccuracyObjectCount > 0 && double.IsFinite(sticks.StarRating) && sticks.StarRating > 0)
                    {
                        cachedStars[key] = sticks.StarRating;
                        computedStars.Add((entry.DifficultyVersion, entry.BeatmapId, entry.SourceMd5, sticks.StarRating));
                        return (sticks.StarRating, false);
                    }
                }
                catch
                {
                    // Fall back to osu!standard rating if the local beatmap file is missing or unreadable.
                }
            }

            if (remote?.StandardStarRating is double stdRemote && double.IsFinite(stdRemote) && stdRemote > 0)
                return (stdRemote, true);

            if (double.IsFinite(local.StandardStarRating) && local.StandardStarRating > 0)
                return (local.StandardStarRating, true);

            return (null, false);
        }

        private void watch(Guid id)
        {
            try
            {
                var info = scores.Query(s => s.ID == id && !s.DeletePending);
                // A play from another computer, or one whose local copy is gone: watch it as the leaderboard has it.
                if ((info?.BeatmapInfo == null || !new SticksReplayStore(storage).Contains(id)) && sharedPlays.TryGetValue(id, out var shared))
                {
                    sharedReplays.Watch(shared, api.LocalUser.Value);
                    return;
                }

                if (info?.BeatmapInfo == null) throw new InvalidOperationException("This play's beatmap is no longer installed");
                var score = new Score { ScoreInfo = info };
                if (!new SticksReplayStore(storage).TryRestore(score)) throw new InvalidOperationException("This play has no readable local replay");
                startReplay(score, info.BeatmapInfo);
            }
            catch (Exception e)
            {
                Logger.Log($"Could not open the local Sticks replay: {e}");
                notifications?.Post(new SimpleErrorNotification
                {
                    Text = e is InvalidOperationException ? e.Message : "Could not open this replay; check that the beatmap and replay are still installed",
                });
            }
        }

        private void startReplay(Score score, BeatmapInfo map)
        {
            if (disposed || !this.IsCurrentScreen()) return;
            Beatmap.Value = beatmaps.GetWorkingBeatmap(map);
            this.Push(new ReplayPlayerLoader(score));
        }

        #endregion

        #region Leaderboard

        private void resetLeaderboard()
        {
            leaderboardVersion++;
            leaderboardOffset = 0;
            leaderboardRequested = false;
            selectedLeaderboardRuleset = "sticks";
            selectedLeaderboardDifficultyVersion = null;
            availableRulesets = null;
            leaderboardRulesetSelector.SetRulesets(Array.Empty<SticksLeaderboardClient.RulesetSummary>(), selectedLeaderboardRuleset);
            leaderboardVersionStepper.SetVersions(Array.Empty<SticksLeaderboardClient.PPVersionOption>(), null);
            leaderboardSection.ClearItems();
            leaderboardSection.ClearNotice();
            leaderboardSection.SetMoreAvailable(false);
            statistics.SetGlobalRank(null, sharingEnabled ? "Checking the leaderboard…" : unrankedReason);

            // The rank in the header needs the first page, but only fetch it unprompted for players who opted in.
            // A sync in progress resets the leaderboard again when it finishes, picking up any newly uploaded plays.
            if (tab.Value == SticksProfileTab.Leaderboard || sharingEnabled)
                loadLeaderboard();
        }

        private void selectLeaderboardRuleset(string rulesetId)
        {
            if (string.Equals(selectedLeaderboardRuleset, rulesetId, StringComparison.Ordinal)) return;
            selectedLeaderboardRuleset = rulesetId;
            selectedLeaderboardDifficultyVersion = null;
            var rulesetSummary = availableRulesets?.FirstOrDefault(r => string.Equals(r.Id, rulesetId, StringComparison.Ordinal));
            leaderboardVersionStepper.SetVersions(rulesetSummary?.PPVersions ?? Array.Empty<SticksLeaderboardClient.PPVersionOption>(), null);
            leaderboardVersion++;
            leaderboardOffset = 0;
            leaderboardSection.ClearItems();
            leaderboardSection.ClearNotice();
            leaderboardSection.SetMoreAvailable(false);
            loadLeaderboard();
        }

        private void selectLeaderboardVersion(SticksLeaderboardClient.PPVersionOption option)
        {
            int? target = option.Current ? null : option.DifficultyVersion;
            if (selectedLeaderboardDifficultyVersion == target) return;
            selectedLeaderboardDifficultyVersion = target;
            leaderboardVersion++;
            leaderboardOffset = 0;
            leaderboardSection.ClearItems();
            leaderboardSection.ClearNotice();
            leaderboardSection.SetMoreAvailable(false);
            loadLeaderboard();
        }

        private async void loadLeaderboard()
        {
            leaderboardRequested = true;
            SticksLeaderboardClient client = createClient(storage);
            if (!client.IsConfigured)
            {
                leaderboardSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Globe, "Leaderboard unavailable",
                    "This build of Sticks isn't connected to an online leaderboard. Your top plays and pp are still tracked on this computer."));
                return;
            }

            int version = leaderboardVersion;
            int offset = leaderboardOffset;
            int user = userId;
            string ruleset = selectedLeaderboardRuleset;
            int? requestedDifficultyVersion = selectedLeaderboardDifficultyVersion;
            if (offset == 0) leaderboardSection.ShowLoading();

            try
            {
                if (availableRulesets == null)
                {
                    try
                    {
                        var discovered = await client.GetRulesets().ConfigureAwait(false);
                        Schedule(() =>
                        {
                            if (disposed) return;
                            availableRulesets = discovered;
                            leaderboardRulesetSelector.SetRulesets(discovered, selectedLeaderboardRuleset);
                            var activeSummary = discovered.FirstOrDefault(r => string.Equals(r.Id, selectedLeaderboardRuleset, StringComparison.Ordinal));
                            if (activeSummary?.PPVersions is { Length: > 0 } versions)
                                leaderboardVersionStepper.SetVersions(versions, selectedLeaderboardDifficultyVersion);
                        });
                    }
                    catch
                    {
                        // Ruleset discovery is best-effort; single-mode Sticks browsing still works.
                    }
                }

                var page = await client.GetLeaderboard(ruleset, offset, requestedDifficultyVersion).ConfigureAwait(false);
                var players = page.Entries;
                Schedule(() =>
                {
                    if (disposed || version != leaderboardVersion) return;
                    if (page.PPVersions is { Length: > 0 } pageVersions)
                        leaderboardVersionStepper.SetVersions(pageVersions, page.DifficultyVersion);
                    leaderboardOffset = offset + players.Length;
                    foreach (var player in players)
                        leaderboardSection.AddItem(new SticksLeaderboardRow(player, user > 0 && player.UserId == user, () => openPlayer(player)));
                    leaderboardSection.SetMoreAvailable(players.Length == page_size);
                    leaderboardSection.Note = page.PPVersion > 0
                        ? page.IsCurrentVersion
                            ? $"{page.Name} · PP v{page.PPVersion} · select a player to see their top plays"
                            : $"{page.Name} · PP v{page.PPVersion} (unconverted) · select a player to see their top plays"
                        : "Opt-in · select a player to see their top plays";

                    if (offset > 0) return;
                    if (string.Equals(ruleset, "sticks", StringComparison.Ordinal) && page.IsCurrentVersion)
                        updateGlobalRank(players, user);
                    if (players.Length > 0)
                        leaderboardSection.ClearNotice();
                    else if (!page.IsCurrentVersion)
                    {
                        leaderboardSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Users, "No players remaining",
                            $"No unconverted {page.Name} players remain on PP v{page.PPVersion}."));
                    }
                    else
                    {
                        leaderboardSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.Users, "No players yet",
                            $"Nobody has shared a {page.Name} score yet. Share yours to claim the top spot."));
                    }
                });
            }
            catch (Exception e)
            {
                Logger.Log($"Could not load the {ruleset} leaderboard: {e}");
                Schedule(() =>
                {
                    if (disposed || version != leaderboardVersion) return;
                    if (offset == 0)
                    {
                        if (string.Equals(ruleset, "sticks", StringComparison.Ordinal) && requestedDifficultyVersion == null)
                            statistics.SetGlobalRank(null, "The leaderboard couldn't be reached");
                        leaderboardSection.ShowNotice(new SticksProfileNotice(FontAwesome.Solid.ExclamationTriangle, "Couldn't load the leaderboard",
                            e is InvalidOperationException ? e.Message : "Check your connection and try again.", "Retry", () => loadLeaderboard()));
                    }
                    else
                        leaderboardSection.SetMoreAvailable(true);
                });
            }
        }

        private void openPlayer(SticksLeaderboardClient.Player player) =>
            this.Push(new SticksPlayerScreen(player, createClient, selectedLeaderboardRuleset, availableRulesets));

        private void updateGlobalRank(IReadOnlyCollection<SticksLeaderboardClient.Player> firstPage, int user)
        {
            var self = firstPage.FirstOrDefault(p => user > 0 && p.UserId == user);
            if (self != null)
                statistics.SetGlobalRank(self.Rank, $"{self.PP:N0}pp on the community leaderboard");
            else if (!sharingEnabled)
                statistics.SetGlobalRank(null, unrankedReason);
            else
                statistics.SetGlobalRank(null, firstPage.Count < page_size ? "Not ranked yet · sync your top plays" : $"Outside the top {page_size}");
        }

        private bool sharingEnabled => sharing.State is SticksSharingState.On or SticksSharingState.Syncing;

        private LocalisableString unrankedReason => sharing.State switch
        {
            SticksSharingState.Unavailable => "This build has no online leaderboard",
            SticksSharingState.Guest => "Log in to osu! and share your scores to get a global ranking",
            _ => "Share your scores to get a global ranking",
        };

        #endregion

        #region Score sharing

        private void updateSharingState(LocalisableString message = default, bool isError = false)
        {
            try
            {
                var client = createClient(storage);
                var state = !client.IsConfigured ? SticksSharingState.Unavailable
                    : userId == 0 ? SticksSharingState.Guest
                    : client.IsConnected(userId) ? SticksSharingState.On : SticksSharingState.Off;
                sharing.SetState(state, message, isError);
            }
            catch (Exception e)
            {
                Logger.Log($"Could not read Sticks leaderboard account settings: {e}");
                sharing.SetState(SticksSharingState.Off, "Could not read the account settings; local tracking is unaffected", true);
            }
        }

        private async void connect()
        {
            if (accountOperation != null) return;
            int user = userId;
            var operation = accountOperation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            sharing.SetState(SticksSharingState.Connecting);

            try
            {
                var client = createClient(storage);
                await client.Connect(user, url => Schedule(() => host.OpenUrlExternally(url)), operation.Token).ConfigureAwait(false);
                Schedule(() =>
                {
                    if (operation == accountOperation) sharing.SetState(SticksSharingState.Syncing);
                });
                await client.Sync(user, beatmaps).ConfigureAwait(false);
                finishAccountOperation(operation, "Connected · your top plays are shared");
            }
            catch (OperationCanceledException) when (operation.IsCancellationRequested)
            {
                finishAccountOperation(operation, "Sign-in cancelled");
            }
            catch (Exception e)
            {
                Logger.Log($"Sticks leaderboard connection failed: {e}");
                finishAccountOperation(operation, e is InvalidOperationException ? e.Message : "Could not connect; local tracking is unaffected", true);
            }
        }

        private async void sync()
        {
            if (accountOperation != null) return;
            int user = userId;
            var operation = accountOperation = new CancellationTokenSource();
            sharing.SetState(SticksSharingState.Syncing);

            try
            {
                // Includes a play that is still being recorded.
                await SticksProfileTracker.WaitForPending().ConfigureAwait(false);
                bool changed = await createClient(storage).SyncWithChanges(user, beatmaps).ConfigureAwait(false);
                finishAccountOperation(operation, default, refreshUi: changed);
            }
            catch (Exception e)
            {
                Logger.Log($"Sticks leaderboard sync failed: {e}");
                // A sync can fail after it has saved a new approved-set list, upgraded scores or sent some plays,
                // and the next sync would then report nothing new. So what is on screen is refreshed here too.
                finishAccountOperation(operation, e is InvalidOperationException ? e.Message : "Couldn't reach the leaderboard · unsent plays will retry next time", isError: true);
            }
        }

        private void disconnect()
        {
            if (accountOperation != null) return;
            try
            {
                createClient(storage).Disconnect();
                updateSharingState("Score sharing is off");
            }
            catch (Exception e)
            {
                Logger.Log($"Could not save Sticks account settings: {e}");
                updateSharingState("Could not save the disconnect; check storage permissions", true);
            }
            resetLeaderboard();
            refresh();
        }

        private void finishAccountOperation(CancellationTokenSource operation, LocalisableString message, bool isError = false, bool refreshUi = true) => Schedule(() =>
        {
            if (disposed || operation != accountOperation) return;
            accountOperation = null;
            operation.Dispose();
            updateSharingState(message, isError);
            if (!refreshUi) return;
            resetLeaderboard();
            // Connecting or syncing can bring in plays from your other computers.
            refresh();
        });

        private void cancelAccountOperation() => accountOperation?.Cancel();

        #endregion

        public override bool OnExiting(ScreenExitEvent e)
        {
            bool blocked = base.OnExiting(e);
            if (!blocked) lifetime.Cancel();
            return blocked;
        }

        protected override void Dispose(bool isDisposing)
        {
            // ScreenStack disposes its screens and then its children, so this can run twice.
            if (!disposed)
            {
                disposed = true;
                lifetime.Cancel();
                lifetime.Dispose();
            }

            base.Dispose(isDisposing);
        }

        private partial class TabBar : CompositeDrawable
        {
            public Bindable<SticksProfileTab> Current { get; init; } = new Bindable<SticksProfileTab>();

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                InternalChildren = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colourProvider.Dark4 },
                    new Container
                    {
                        RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Padding = new MarginPadding { Horizontal = WaveOverlayContainer.HORIZONTAL_PADDING },
                        Children = new Drawable[]
                        {
                            new TabControlOverlayHeader<SticksProfileTab>.OverlayHeaderTabControl { Current = Current },
                            new TooltipSpriteText
                            {
                                Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight,
                                Text = $"No Mod · ranked & approved · PP v{SticksDifficultyCalculator.DisplayVersion}",
                                Font = OsuFont.GetFont(size: 12), Colour = colourProvider.Foreground1,
                                TooltipText = $"Only No Mod passes on ranked osu! beatmaps and approved sets count toward Sticks pp (PP v{SticksDifficultyCalculator.DisplayVersion})",
                            },
                        },
                    },
                };
            }
        }
    }
}
