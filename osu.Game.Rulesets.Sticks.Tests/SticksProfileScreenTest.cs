#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Rulesets.Sticks.UI.Profile;
using osu.Game.Scoring;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [HeadlessTest]
    public partial class SticksProfileScreenTest : OsuTestScene
    {
        protected override bool UseFreshStoragePerRun => true;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // Local storage outlives each test in this fixture; one test's plays must not change another's totals.
        [SetUpSteps]
        public void ResetSticksData() => AddStep("reset Sticks data", () =>
        {
            if (LocalStorage.ExistsDirectory("ruleset-data/sticks"))
                LocalStorage.DeleteDirectory("ruleset-data/sticks");
        });

        [Test]
        public void TestRecordedPlayWithMissingScoreAndReplayDisplaysSafely()
        {
            SticksProfileScreen screen = null!;
            AddStep("seed a newly tracked play", () =>
            {
                new SticksProfileStore(LocalStorage).Append(SticksProfileTest.Entry() with { UserId = System.Math.Max(0, API.LocalUser.Value.Id) });
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen()) { RelativeSizeAxes = Axes.Both },
                };
            });
            AddUntilStep("profile loads", () => screen.ChildrenOfType<SticksProfilePlayRow>().Any());
            AddAssert("summary shows total pp", () => screen.ChildrenOfType<SticksProfileStatistics>().Single()
                                                            .ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == "100"));
            AddAssert("row title is safe and truncates", () => screen.ChildrenOfType<TruncatingSpriteText>().Any(t => t.Text.ToString().Contains("Beatmap 1")));
            AddAssert("missing replay has no watch button", () => !screen.ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Any());
        }

        [Test]
        public void TestPlayWithSavedReplayCanBeWatched()
        {
            SticksProfileScreen screen = null!;
            AddStep("seed a play with its score, beatmap and replay", () =>
            {
                Guid scoreId = Guid.NewGuid();
                Realm.Write(r =>
                {
                    RulesetInfo osu = r.Find<RulesetInfo>("osu") ?? r.Add(rulesets.GetRuleset("osu")!.Clone());
                    var set = new BeatmapSetInfo { OnlineID = 10 };
                    var beatmap = new BeatmapInfo(osu, new BeatmapDifficulty(), new BeatmapMetadata { Title = "Replay Song", Artist = "Someone" })
                    {
                        OnlineID = 1, DifficultyName = "Hard", BeatmapSet = set,
                    };
                    set.Beatmaps.Add(beatmap);
                    r.Add(set);
                    r.Add(new ScoreInfo(beatmap, osu) { ID = scoreId });
                });
                using (Stream replay = LocalStorage.GetStorageForDirectory("ruleset-data/sticks/replays").GetStream($"{scoreId:N}.stkr", FileAccess.Write, FileMode.Create))
                    replay.WriteByte(0);
                new SticksProfileStore(LocalStorage).Append(SticksProfileTest.Entry() with { ScoreId = scoreId, UserId = Math.Max(0, API.LocalUser.Value.Id) });

                Child = new ProfileContainer(LocalStorage, new ScoreManager(rulesets, () => beatmaps, LocalStorage, Realm, API))
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen()) { RelativeSizeAxes = Axes.Both },
                };
            });
            AddUntilStep("profile loads", () => screen.ChildrenOfType<SticksProfilePlayRow>().Any());
            AddAssert("installed beatmap title is shown", () => screen.ChildrenOfType<TruncatingSpriteText>().Any(t => t.Text.ToString() == "Replay Song"));
            AddAssert("saved replay has a watch button", () => screen.ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Single().Enabled.Value);
        }

        [Test]
        public void TestLeaderboardTabListsPlayers()
        {
            SticksProfileScreen screen = null!;
            AddStep("open profile with a leaderboard", () =>
            {
                var http = new HttpClient(new LeaderboardService());
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });
            AddUntilStep("profile loads", () => screen.IsLoaded);
            AddAssert("leaderboard is not fetched for players who have not opted in", () => !screen.ChildrenOfType<SticksLeaderboardRow>().Any());
            AddStep("switch to leaderboard", () => screen.ChildrenOfType<OsuTabControl<SticksProfileTab>>().Single().Current.Value = SticksProfileTab.Leaderboard);
            AddUntilStep("players are listed", () => screen.ChildrenOfType<SticksLeaderboardRow>().Count() == 2);
        }

        [Test]
        public void TestSelectingAPlayerShowsTheirTopPlaysAndReplays()
        {
            ScreenStack stack = null!;
            SticksProfileScreen screen = null!;
            AddStep("open leaderboard", () =>
            {
                var http = new HttpClient(new LeaderboardService());
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = stack = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });
            AddUntilStep("profile loads", () => screen.IsLoaded);
            AddStep("switch to leaderboard", () => screen.ChildrenOfType<OsuTabControl<SticksProfileTab>>().Single().Current.Value = SticksProfileTab.Leaderboard);
            AddUntilStep("players are listed", () => screen.ChildrenOfType<SticksLeaderboardRow>().Count() == 2);
            AddStep("select the first player", () => screen.ChildrenOfType<SticksLeaderboardRow>().First().TriggerClick());
            AddUntilStep("their top plays load", () => stack.CurrentScreen is SticksPlayerScreen player && player.ChildrenOfType<SticksProfilePlayRow>().Count() == 2);
            AddAssert("titles come from the service", () => player().ChildrenOfType<TruncatingSpriteText>().Any(t => t.Text.ToString() == "Uploaded Song"));
            AddAssert("only the uploaded replay can be watched", () => player().ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Count() == 1);
            AddAssert("each beatmap title opens the beatmap", () => player().ChildrenOfType<OsuHoverContainer>().Count(h => h.TooltipText == "View beatmap") == 2);
            AddAssert("misses count heads and clicks once", () => player().ChildrenOfType<OsuSpriteText>().Count(t => t.Text.ToString() == "3 misses") == 2);

            SticksPlayerScreen player() => (SticksPlayerScreen)stack.CurrentScreen;
        }

        [Test]
        public void TestOpeningProfileRetriesUnsentPlays()
        {
            SticksProfileScreen screen = null!;
            var service = new LeaderboardService();
            AddStep("connect and open profile", () =>
            {
                connect();
                var http = new HttpClient(service);
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });
            AddUntilStep("sync is retried", () => service.Paths.Contains("/v1/rulesets/sticks/policy"));
            AddUntilStep("sharing settles as on", () => screen.ChildrenOfType<SticksScoreSharingPanel>().SingleOrDefault()?.State == SticksSharingState.On);
            AddAssert("there is no manual sync button", () => !screen.ChildrenOfType<RoundedButton>().Any(b => b.Text.ToString().Contains("Sync")));
            AddUntilStep("rank is fetched after syncing", () => service.Paths.Contains("/v1/rulesets/sticks/leaderboard"));
        }

        [Test]
        public void TestProfileIncludesPlaysSharedFromOtherComputers()
        {
            SticksProfileScreen screen = null!;
            AddStep("connect with one play here and two shared from elsewhere", () =>
            {
                connect();
                new SticksProfileStore(LocalStorage).Append(SticksProfileTest.Entry(1, 100) with { UserId = API.LocalUser.Value.Id });
                var http = new HttpClient(new LeaderboardService());
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });
            AddUntilStep("plays from elsewhere are listed", () => screen.ChildrenOfType<SticksProfilePlayRow>().Count() == 2
                                                                  && titles(screen).Contains("Local Only Song"));
            AddAssert("a better play from elsewhere replaces this computer's", () => titles(screen).Contains("Uploaded Song"));
            AddAssert("total pp counts both", () => screen.ChildrenOfType<SticksProfileStatistics>().Single().ChildrenOfType<OsuSpriteText>()
                                                          .Any(t => t.Text.ToString() == (300 + 150 * 0.95).ToString("#,##0")));
            AddAssert("its uploaded replay can be watched", () => screen.ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Count() == 1);
        }

        [Test]
        public void TestProfileDoesNotContactTheLeaderboardWithoutSharing()
        {
            SticksProfileScreen screen = null!;
            var service = new LeaderboardService();
            AddStep("open profile with one play and sharing off", () =>
            {
                new SticksProfileStore(LocalStorage).Append(SticksProfileTest.Entry(1, 100) with { UserId = API.LocalUser.Value.Id });
                var http = new HttpClient(service);
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });
            AddUntilStep("this computer's play is listed", () => screen.ChildrenOfType<SticksProfilePlayRow>().Count() == 1);
            AddAssert("the leaderboard was not contacted", () => service.Paths.IsEmpty);
        }

        [Test]
        public void TestStarRatingDisplaysSticksAndFallsBackToStandard()
        {
            SticksProfileScreen screen = null!;
            double expectedStandardStars = 0;

            AddStep("seed one play with cached Sticks SR and one with only installed osu!standard SR", () =>
            {
                var archive = new MemoryStream();
                using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = zip.CreateEntry("std-fallback.osu");
                    using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                    writer.Write(
                        "osu file format v14\n\n[General]\nAudioFilename: audio.mp3\nMode: 0\n\n" +
                        "[Metadata]\nTitle: Standard Fallback Song\nArtist: Mapper\nCreator: Mapper\nVersion: Insane\nBeatmapID: 202\nBeatmapSetID: 20\n\n" +
                        "[Difficulty]\nHPDrainRate: 5\nCircleSize: 4\nOverallDifficulty: 7\nApproachRate: 9\nSliderMultiplier: 1.4\nSliderTickRate: 1\n\n" +
                        "[TimingPoints]\n0,333.333,4,1,0,100,1,0\n\n[HitObjects]\n" +
                        "64,192,1000,1,0,0:0:0:0:\n448,192,1250,1,0,0:0:0:0:\n64,192,1500,1,0,0:0:0:0:\n448,192,1750,1,0,0:0:0:0:\n");
                }
                archive.Position = 0;

                var imported = beatmaps.Import(new ImportTask(archive, "std-fallback.osz")).GetResultSafely()!;
                expectedStandardStars = imported.PerformRead(set => set.Beatmaps.Single().StarRating);

                int user = Math.Max(0, API.LocalUser.Value.Id);
                var withSticksStar = SticksProfileTest.Entry(1, 180) with { UserId = user };
                // Different SourceMd5 ensures Sticks SR cannot be calculated locally, exercising the osu!standard fallback.
                var withStandardOnly = SticksProfileTest.Entry(202, 120) with { UserId = user, BeatmapSetId = 20 };

                var store = new SticksProfileStore(LocalStorage);
                store.Append(withSticksStar);
                store.Append(withStandardOnly);
                new SticksStarCache(LocalStorage).Set(withSticksStar.DifficultyVersion, withSticksStar.BeatmapId, withSticksStar.SourceMd5, 5.85);

                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen()) { RelativeSizeAxes = Axes.Both },
                };
            });

            AddUntilStep("both rows render with star pills", () => screen.ChildrenOfType<SticksProfilePlayRow.StarPill>().Count() == 2);
            AddAssert("first play shows Sticks star rating", () =>
                screen.ChildrenOfType<SticksProfilePlayRow.StarPill>().Any(p => !p.IsStandardFallback && Math.Abs(p.StarRating - 5.85) < 1e-6));
            AddAssert("second play falls back to osu!standard star rating", () =>
                expectedStandardStars > 0
                && screen.ChildrenOfType<SticksProfilePlayRow.StarPill>().Any(p => p.IsStandardFallback && Math.Abs(p.StarRating - expectedStandardStars) < 1e-6));
            AddAssert("standard fallback is labelled", () =>
                screen.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == $"{expectedStandardStars:0.00} std"));
        }

        [Test]
        public void TestOldVersionPlayAutomaticallyRecalculatesAndCachesSticksStarRating()
        {
            SticksProfileScreen screen = null!;
            string importedMd5 = "";
            Guid installedScoreId = Guid.Empty;
            Guid missingScoreId = Guid.Empty;

            AddStep("import a real standard beatmap and seed old-version plays", () =>
            {
                var archive = new MemoryStream();
                using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = zip.CreateEntry("recalc-test.osu");
                    using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                    writer.Write(
                        "osu file format v14\n\n[General]\nAudioFilename: audio.mp3\nMode: 0\n\n" +
                        "[Metadata]\nTitle: Recalc Song\nArtist: Tester\nCreator: Mapper\nVersion: Normal\nBeatmapID: 777\nBeatmapSetID: 77\n\n" +
                        "[Difficulty]\nHPDrainRate: 5\nCircleSize: 4\nOverallDifficulty: 7\nApproachRate: 9\nSliderMultiplier: 1.4\nSliderTickRate: 1\n\n" +
                        "[TimingPoints]\n0,333.333,4,1,0,100,1,0\n\n[HitObjects]\n" +
                        "64,192,1000,1,0,0:0:0:0:\n448,192,1250,1,0,0:0:0:0:\n64,192,1500,1,0,0:0:0:0:\n448,192,1750,1,0,0:0:0:0:\n" +
                        "256,64,2000,1,0,0:0:0:0:\n256,320,2250,1,0,0:0:0:0:\n128,128,2500,1,0,0:0:0:0:\n384,256,2750,1,0,0:0:0:0:\n");
                }
                archive.Position = 0;

                var imported = beatmaps.Import(new ImportTask(archive, "recalc-test.osz")).GetResultSafely()!;
                importedMd5 = imported.PerformRead(set => set.Beatmaps.Single().MD5Hash);

                int user = Math.Max(0, API.LocalUser.Value.Id);
                var oldInstalled = SticksProfileTest.Entry(777, 999.0) with
                {
                    UserId = user,
                    BeatmapSetId = 77,
                    SourceMd5 = importedMd5,
                    DifficultyVersion = 202609163,
                    Accuracy = 1.0,
                    MaxCombo = 8,
                    Judgements = new[] { 8, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                };
                var oldMissing = SticksProfileTest.Entry(888, 888.0) with
                {
                    UserId = user,
                    BeatmapSetId = 88,
                    SourceMd5 = new string('e', 32),
                    DifficultyVersion = 202609163,
                };
                installedScoreId = oldInstalled.ScoreId;
                missingScoreId = oldMissing.ScoreId;

                var store = new SticksProfileStore(LocalStorage);
                store.Append(oldInstalled);
                store.Append(oldMissing);

                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new ScreenStack(screen = new SticksProfileScreen()) { RelativeSizeAxes = Axes.Both },
                };
            });

            AddUntilStep("recalculated play renders with Sticks star pill", () =>
                screen.ChildrenOfType<SticksProfilePlayRow>().Count() == 1
                && screen.ChildrenOfType<SticksProfilePlayRow.StarPill>().Any(p => !p.IsStandardFallback));

            AddAssert("installed play upgraded in scores.bin with recalculated PP and cached SR", () =>
            {
                var records = new SticksProfileStore(LocalStorage).Read();
                var upgraded = records.Single(r => r.ScoreId == installedScoreId);
                var skipped = records.Single(r => r.ScoreId == missingScoreId);
                double? cachedSr = new SticksStarCache(LocalStorage).TryGet(SticksDifficultyCalculator.CurrentVersion, 777, importedMd5);

                return upgraded.DifficultyVersion == SticksDifficultyCalculator.CurrentVersion
                       && upgraded.PP > 0 && upgraded.PP < 999.0
                       && skipped.DifficultyVersion == 202609163
                       && cachedSr is double sr && sr > 0;
            });
        }

        [Test]
        public void TestMultiModeLeaderboardAndPlayerProfileSwitchWithoutClientUpdate()
        {
            ScreenStack stack = null!;
            SticksProfileScreen screen = null!;
            AddStep("open profile connected to a multi-ruleset service", () =>
            {
                var http = new HttpClient(new MultiModeService());
                Child = new ProfileContainer(LocalStorage)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = stack = new ScreenStack(screen = new SticksProfileScreen(s => new SticksLeaderboardClient(s, "https://sticks.example", http)))
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                };
            });

            AddUntilStep("profile loads", () => screen.IsLoaded);
            AddStep("switch to leaderboard tab", () => screen.ChildrenOfType<OsuTabControl<SticksProfileTab>>().Single().Current.Value = SticksProfileTab.Leaderboard);
            AddUntilStep("mode selector and leaderboard load", () =>
                screen.ChildrenOfType<SticksRulesetSelector.ModePill>().Count() == 2
                && screen.ChildrenOfType<SticksLeaderboardRow>().Count() == 1);
            AddAssert("leaderboard shows short readable PP version rather than raw timestamp", () =>
                screen.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString().Contains("PP v2"))
                && !screen.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString().Contains("20261129")));

            AddStep("switch leaderboard to Fader", () =>
                screen.ChildrenOfType<SticksRulesetSelector.ModePill>().Single(p => p.RulesetId == "fader").TriggerClick());
            AddUntilStep("Fader leaderboard loads", () =>
                screen.ChildrenOfType<SticksLeaderboardRow>().Count() == 1
                && screen.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == "FaderTop"));

            AddStep("open Fader player profile", () => screen.ChildrenOfType<SticksLeaderboardRow>().Single().TriggerClick());
            AddUntilStep("Fader plays load with standard star fallback and dynamic headers", () =>
                stack.CurrentScreen is SticksPlayerScreen player
                && player.ChildrenOfType<SticksProfilePlayRow>().Count() == 1
                && player.ChildrenOfType<SticksProfilePlayRow.StarPill>().Single().IsStandardFallback);
            AddAssert("Fader profile shows dynamic PERF column header", () =>
                player().ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == "PERF"));
            AddAssert("non-Sticks profile hides Sticks replay button", () =>
                !player().ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Any());

            AddStep("switch player profile back to Sticks", () =>
                player().ChildrenOfType<SticksRulesetSelector.ModePill>().Single(p => p.RulesetId == "sticks").TriggerClick());
            AddUntilStep("Sticks plays load with Sticks star rating and replay button", () =>
                player().ChildrenOfType<SticksProfilePlayRow>().Count() == 2
                && player().ChildrenOfType<SticksProfilePlayRow.WatchReplayButton>().Count() == 1
                && player().ChildrenOfType<SticksProfilePlayRow.StarPill>().Any(p => !p.IsStandardFallback && Math.Abs(p.StarRating - 6.25) < 1e-6));

            SticksPlayerScreen player() => (SticksPlayerScreen)stack.CurrentScreen;
        }

        private sealed class MultiModeService : LeaderboardService
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string path = request.RequestUri!.AbsolutePath;
                Paths.Enqueue(path);
                string? body = path switch
                {
                    "/v1/rulesets" => JsonSerializer.Serialize(new
                    {
                        rulesets = new object[]
                        {
                            new { id = "sticks", name = "Sticks", generation = 1, ppVersion = SticksDifficultyCalculator.DisplayVersion, difficultyVersion = SticksDifficultyCalculator.CurrentVersion, replays = new { enabled = true } },
                            new { id = "fader", name = "Fader", generation = 1, ppVersion = 1, difficultyVersion = 202611290, replays = new { enabled = false } },
                        },
                    }),
                    "/v1/rulesets/sticks/leaderboard" => JsonSerializer.Serialize(new
                    {
                        ruleset = "sticks", name = "Sticks", generation = 1, ppVersion = SticksDifficultyCalculator.DisplayVersion, difficultyVersion = SticksDifficultyCalculator.CurrentVersion,
                        entries = new object[]
                        {
                            new { rank = 1, userId = 2, username = "first", pp = 1234.5, difficultyVersion = SticksDifficultyCalculator.CurrentVersion, isCurrentVersion = true },
                        },
                    }),
                    "/v1/rulesets/fader/leaderboard" => JsonSerializer.Serialize(new
                    {
                        ruleset = "fader", name = "Fader", generation = 1, ppVersion = 1, difficultyVersion = 202611290,
                        entries = new object[]
                        {
                            new { rank = 1, userId = 2, username = "FaderTop", pp = 650.0, difficultyVersion = 202611290, isCurrentVersion = true },
                        },
                    }),
                    "/v1/rulesets/fader/users/2/top" => JsonSerializer.Serialize(new
                    {
                        ruleset = "fader", name = "Fader", generation = 1, difficultyVersion = 202611290,
                        player = new { userId = 2, username = "FaderTop", pp = 650.0, difficultyVersion = 202611290, isCurrentVersion = true },
                        total = 1,
                        entries = new object[]
                        {
                            new
                            {
                                rank = 1, scoreId = "9".PadLeft(32, '0'), userId = 2, beatmapId = 9, beatmapSetId = 10,
                                sourceMd5 = "0123456789abcdef0123456789abcdef", playedAt = 1792417969000L, generation = 1,
                                difficultyVersion = 202611290, pp = 650.0, starRating = (double?)null, standardStarRating = 6.15,
                                accuracy = 0.99, maxCombo = 500, totalScore = 980000, activationThreshold = (float?)null,
                                title = "Fader Track", artist = "Composer", difficulty = "Expert",
                                judgements = new[] { 300, 20, 5, 2, 1, 2, 50, 0 },
                                missCount = 2,
                                displayStats = new object[]
                                {
                                    new { label = "PERF", value = 300, tone = "blue", description = "Perfect hits" },
                                    new { label = "GREAT", value = 20, tone = "blue", description = "Great hits" },
                                    new { label = "OK", value = 7, tone = "green", description = "Good and Ok hits" },
                                    new { label = "MEH", value = 1, tone = "yellow", description = "Meh hits" },
                                    new { label = "MISS", value = 2, tone = "red", description = "Missed notes" },
                                    new { label = "BREAKS", value = 0, tone = "orange", description = "Missed slide checks" },
                                },
                                replay = new { eligible = false, available = false, downloadPath = (string?)null },
                            },
                        },
                    }),
                    _ => null,
                };
                if (body != null)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
                return base.SendAsync(request, cancellationToken);
            }
        }

        private static string[] titles(SticksProfileScreen screen) => screen.ChildrenOfType<TruncatingSpriteText>().Select(t => t.Text.ToString()).ToArray();

        private void connect()
        {
            using Stream stream = LocalStorage.GetStorageForDirectory("ruleset-data/sticks/profile").GetStream("online.json", FileAccess.Write, FileMode.Create);
            stream.Write(Encoding.UTF8.GetBytes($"{{\"origin\":\"https://sticks.example\",\"userId\":{API.LocalUser.Value.Id},"
                                                + $"\"token\":\"{new string('a', 64)}\",\"expires\":9999999999}}"));
        }

        private class LeaderboardService : HttpMessageHandler
        {
            public readonly ConcurrentQueue<string> Paths = new ConcurrentQueue<string>();

            // Two misses on note heads and one click miss; angle, tracking and tail misses don't add to the count.
            private static string topPlays(int userId) => JsonSerializer.Serialize(new
            {
                ruleset = "sticks", player = new { userId, username = "first", pp = 1234.5 }, total = 2,
                entries = new[]
                {
                    play(userId, 1, "1", "Uploaded Song", true),
                    play(userId, 2, "2", "Local Only Song", false),
                },
            });

            private static object play(int userId, int rank, string id, string title, bool uploaded) => new
            {
                rank, scoreId = id.PadLeft(32, '0'), userId, beatmapId = rank, beatmapSetId = 10,
                sourceMd5 = "0123456789abcdef0123456789abcdef", playedAt = 1792417969000, generation = 1,
                difficultyVersion = SticksDifficultyCalculator.CurrentVersion,
                pp = 300.0 / rank, starRating = rank == 1 ? 6.25 : (double?)null, standardStarRating = 5.90,
                accuracy = 0.97, maxCombo = 400, totalScore = 900000, activationThreshold = 0.97,
                title, artist = "Artist", difficulty = "Hard",
                judgements = new[] { 200, 5, 0, 2, 190, 15, 0, 2, 10, 0, 0, 1, 20, 3, 30, 1 },
                replay = new { eligible = true, available = uploaded, downloadPath = uploaded ? $"/v1/rulesets/sticks/users/{userId}/scores/{rank}/{id.PadLeft(32, '0')}/replay" : null },
            };

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string path = request.RequestUri!.AbsolutePath;
                Paths.Enqueue(path);
                string body = path.EndsWith("/policy", StringComparison.Ordinal)
                    ? "{\"ruleset\":\"sticks\",\"generation\":1,\"whitelistedSets\":[]}"
                    : path.StartsWith("/v1/rulesets/sticks/users/", StringComparison.Ordinal) && path.EndsWith("/top", StringComparison.Ordinal)
                        ? topPlays(int.Parse(path.Split('/')[^2]))
                        : "{\"ruleset\":\"sticks\",\"entries\":[{\"rank\":1,\"userId\":2,\"username\":\"first\",\"pp\":1234.5},"
                          + "{\"rank\":2,\"userId\":3,\"username\":\"second\",\"pp\":987.6}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }

        private partial class ProfileContainer : Container
        {
            private readonly Storage storage;
            private readonly ScoreManager? scores;

            public ProfileContainer(Storage storage, ScoreManager? scores = null)
            {
                this.storage = storage;
                this.scores = scores;
            }

            protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
            {
                var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
                dependencies.CacheAs(storage);
                if (scores != null) dependencies.CacheAs(scores);
                return dependencies;
            }
        }
    }
}
