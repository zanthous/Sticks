#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Game.Rulesets.Sticks.Profiles;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksLeaderboardClientTest
    {
        [Test]
        public async Task TestOptInIdentitySummaryOnlyDedupeAndDisconnect()
        {
            using var storage = new TemporaryNativeStorage("sticks-online-test");
            var handler = new FakeService();
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            var store = new SticksProfileStore(storage);
            store.Append(SticksProfileTest.Entry());
            store.Append(SticksProfileTest.Entry(2) with { UserId = 99 });
            await client.Sync(42);
            Assert.That(handler.Paths, Is.Empty, "Tracking must not silently enable uploads.");
            string? browser = null;
            await client.Connect(42, url => browser = url);
            Assert.That(browser, Is.EqualTo("https://sticks.example/auth/browser?id=test"));
            Assert.That(client.IsConnected(42), Is.True);
            Assert.That(client.IsConnected(99), Is.False);
            await client.Sync(42);
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(1), "Unchanged PBs are not uploaded repeatedly.");
            using var summary = JsonDocument.Parse(handler.Summaries[0]);
            Assert.Multiple(() =>
            {
                Assert.That(summary.RootElement.GetProperty("userId").GetInt32(), Is.EqualTo(42));
                Assert.That(summary.RootElement.GetProperty("mods").GetInt32(), Is.Zero);
                Assert.That(summary.RootElement.GetProperty("judgements").GetArrayLength(), Is.EqualTo(16));
                Assert.That(summary.RootElement.TryGetProperty("replay", out _), Is.False);
                Assert.That(summary.RootElement.TryGetProperty("hitEvents", out _), Is.False);
            });
            store.Append(SticksProfileTest.Entry(1, 150));
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2));
            client.Disconnect();
            Assert.That(client.IsConnected(42), Is.False);
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2));
            var otherServer = new SticksLeaderboardClient(storage, "https://different.example", http);
            Assert.That(otherServer.IsConnected(42), Is.False, "Sessions must not cross service origins.");
        }

        [Test]
        public async Task TestRenewingTheSessionDoesNotResendTopPlays()
        {
            using var storage = new TemporaryNativeStorage("sticks-renew-test");
            var handler = new FakeService();
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            new SticksProfileStore(storage).Append(SticksProfileTest.Entry());
            await client.Connect(42, _ => { });
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(1));

            // Sessions expire; signing in again with the same account keeps the record of what was sent.
            await client.Connect(42, _ => { });
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(1));

            // Disconnecting forgets it, so connecting afterwards sends everything again.
            client.Disconnect();
            await client.Connect(42, _ => { });
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task TestNoServiceMeansNoNetworkAndNoUpload()
        {
            using var storage = new TemporaryNativeStorage("sticks-offline-test");
            var handler = new FakeService();
            using var http = new HttpClient(handler);
            foreach (string url in new[] { "", "http://sticks.example", "https://user:password@sticks.example" })
            {
                var client = new SticksLeaderboardClient(storage, url, http);
                Assert.That(client.IsConfigured, Is.False);
                await client.Sync(42);
            }
            Assert.That(handler.Paths, Is.Empty);
        }

        [TestCase(HttpStatusCode.TooManyRequests)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        public async Task TestDeferredSubmissionRetainsLocalScoreAndCanBeRetried(HttpStatusCode status)
        {
            using var storage = new TemporaryNativeStorage("sticks-deferred-test");
            var handler = new FakeService { NextSubmissionFailure = status };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            var store = new SticksProfileStore(storage);
            var score = SticksProfileTest.Entry();
            store.Append(score);
            await client.Connect(42, _ => { });

            Assert.CatchAsync(async () => await client.Sync(42));
            Assert.That(store.Read(), Has.Length.EqualTo(1), "A deferred upload must not delete the local play.");
            Assert.That(store.Read()[0].ScoreId, Is.EqualTo(score.ScoreId));
            Assert.That(handler.Summaries, Has.Count.EqualTo(1), "Do not immediately loop on a failed submission.");

            // A later sync (including after a restart) retries the unacknowledged score.
            client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2));
            Assert.That(handler.Summaries[1], Is.EqualTo(handler.Summaries[0]));
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2), "Only accepted submissions may be marked uploaded.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task TestRejectsAnotherRulesetsPolicyOrSubmissionReceipt(bool wrongPolicy)
        {
            using var storage = new TemporaryNativeStorage("sticks-ruleset-test");
            var handler = new FakeService
            {
                PolicyRuleset = wrongPolicy ? "test-mode" : "sticks",
                SubmissionRuleset = wrongPolicy ? "sticks" : "test-mode",
            };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            new SticksProfileStore(storage).Append(SticksProfileTest.Entry());
            await client.Connect(42, _ => { });
            Assert.ThrowsAsync<InvalidDataException>(async () => await client.Sync(42));
            Assert.That(handler.Summaries, Has.Count.EqualTo(wrongPolicy ? 0 : 1));
            if (wrongPolicy) Assert.That(client.WhitelistedSets, Is.Empty);

            handler.PolicyRuleset = handler.SubmissionRuleset = "sticks";
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(wrongPolicy ? 1 : 2), "A different ruleset's receipt must not acknowledge this play.");
            Assert.That(handler.Paths, Does.Contain("/v1/rulesets/sticks/policy"));
            Assert.That(handler.Paths, Does.Contain("/v1/rulesets/sticks/scores"));
            Assert.That(handler.Paths, Does.Not.Contain("/v1/scores"));
        }

        [Test]
        public async Task TestRankingsMustBeForSticks()
        {
            using var storage = new TemporaryNativeStorage("sticks-ranking-test");
            var handler = new FakeService { PlayersRuleset = "test-mode" };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            Assert.ThrowsAsync<InvalidDataException>(async () => await client.GetPlayers(0));
            handler.PlayersRuleset = "sticks";
            Assert.That(await client.GetPlayers(0), Is.Empty);
            Assert.That(handler.Paths, Is.All.EqualTo("/v1/rulesets/sticks/leaderboard"));
        }

        [Test]
        public async Task TestRecalculatedVersionReuploadsSummaryWithStarsWithoutReuploadingReplay()
        {
            using var storage = new TemporaryNativeStorage("sticks-recalc-sync-test");
            var handler = new FakeService { PolicyDifficultyVersion = 202609163, ReplaysEnabled = true };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            var store = new SticksProfileStore(storage);

            // Initial sync on current client fails clearly when server policy advertises a mismatched difficultyVersion.
            await client.Connect(42, _ => { });
            Assert.ThrowsAsync<InvalidOperationException>(async () => await client.Sync(42));

            // Now match server policy to current version, seed a play with replay + cached star rating, and sync.
            handler.PolicyDifficultyVersion = SticksDifficultyCalculator.CurrentVersion;
            var play = SticksProfileTest.Entry(1, 140);
            store.Append(play);
            new SticksStarCache(storage).Set(play.DifficultyVersion, play.BeatmapId, play.SourceMd5, 5.42);
            new Replays.SticksReplayStore(storage).SaveRaw(play.ScoreId, SticksReplaySharingTest.Recording(30));

            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(1));
            Assert.That(handler.ReplayPuts, Is.EqualTo(1));
            using (var doc = JsonDocument.Parse(handler.Summaries[0]))
            {
                Assert.That(doc.RootElement.GetProperty("starRating").GetDouble(), Is.EqualTo(5.42).Within(1e-6));
                Assert.That(doc.RootElement.GetProperty("difficultyVersion").GetInt32(), Is.EqualTo(SticksDifficultyCalculator.CurrentVersion));
            }

            // Simulate upgrading from an older Sticks client that already uploaded play 1's replay:
            // pre-seed old-format Uploaded["sticks:1:2"] and Replays["sticks:1:2"] for the same ScoreId,
            // then sync on the new difficultyVersion. Summary must re-upload with starRating, replay must NOT re-upload.
            var migrated = SticksProfileTest.Entry(2, 82);
            store.Append(migrated);
            new SticksStarCache(storage).Set(migrated.DifficultyVersion, migrated.BeatmapId, migrated.SourceMd5, 4.95);
            new Replays.SticksReplayStore(storage).SaveRaw(migrated.ScoreId, SticksReplaySharingTest.Recording(30));
            string onlinePath = storage.GetFullPath("ruleset-data/sticks/profile/online.json");
            var onlineState = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(onlinePath))!;
            var uploadedMap = JsonSerializer.Deserialize<Dictionary<string, Guid>>(onlineState["uploaded"].GetRawText())!;
            var replaysMap = JsonSerializer.Deserialize<Dictionary<string, Guid>>(onlineState["replays"].GetRawText())!;
            uploadedMap["sticks:1:2"] = migrated.ScoreId;
            replaysMap["sticks:1:2"] = migrated.ScoreId;
            File.WriteAllText(onlinePath, JsonSerializer.Serialize(new
            {
                origin = onlineState["origin"].GetString(),
                userId = onlineState["userId"].GetInt32(),
                token = onlineState["token"].GetString(),
                expires = onlineState["expires"].GetInt64(),
                whitelistedSets = new[] { 10 },
                uploaded = uploadedMap,
                replays = replaysMap,
            }));

            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2), "New difficultyVersion re-uploads the recalculated score summary.");
            Assert.That(handler.ReplayPuts, Is.EqualTo(1), "Already-uploaded replay for the same ScoreId is preserved without re-uploading.");
            using (var doc = JsonDocument.Parse(handler.Summaries[1]))
            {
                Assert.That(doc.RootElement.GetProperty("beatmapId").GetInt32(), Is.EqualTo(2));
                Assert.That(doc.RootElement.GetProperty("starRating").GetDouble(), Is.EqualTo(4.95).Within(1e-6));
            }
            // Second sync is a no-op for both summary and replay.
            await client.Sync(42);
            Assert.That(handler.Summaries, Has.Count.EqualTo(2));
            Assert.That(handler.ReplayPuts, Is.EqualTo(1));
        }

        [Test]
        public async Task TestRefusedReplayIsOnlyResentWhenTheServiceNamesAWait()
        {
            using var storage = new TemporaryNativeStorage("sticks-replay-refused-test");
            var handler = new FakeService { ReplaysEnabled = true, ReplayStatus = HttpStatusCode.Conflict, ReplayRetryAfterSeconds = 60 };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);
            var store = new SticksProfileStore(storage);
            var replays = new Replays.SticksReplayStore(storage);

            await client.Connect(42, _ => { });
            var play = SticksProfileTest.Entry(1, 140);
            store.Append(play);
            replays.SaveRaw(play.ScoreId, SticksReplaySharingTest.Recording(30));

            // An upload or cleanup is in progress: the service names a wait, so a later sync tries again.
            await client.Sync(42);
            await client.Sync(42);
            Assert.That(handler.ReplayPuts, Is.EqualTo(2));

            // The service keeps another play for this map: no wait is named, and the same recording is not sent again.
            handler.ReplayRetryAfterSeconds = null;
            await client.Sync(42);
            await client.Sync(42);
            await client.Sync(42);
            Assert.That(handler.ReplayPuts, Is.EqualTo(3));
            Assert.That(handler.Summaries, Has.Count.EqualTo(1));

            // A new best on the same map is a different play, and its recording is sent.
            handler.ReplayStatus = HttpStatusCode.Created;
            var better = SticksProfileTest.Entry(1, 150);
            store.Append(better);
            replays.SaveRaw(better.ScoreId, SticksReplaySharingTest.Recording(30));
            await client.Sync(42);
            await client.Sync(42);
            Assert.That(handler.ReplayPuts, Is.EqualTo(4));
            Assert.That(handler.Paths[^2], Does.EndWith($"/scores/1/{better.ScoreId:N}/replay"));
        }

        [Test]
        public async Task TestRulesetsDiscoveryAndNonSticksLeaderboardAndProfile()
        {
            using var storage = new TemporaryNativeStorage("sticks-multimode-test");
            var handler = new FakeService { MultiMode = true };
            using var http = new HttpClient(handler);
            var client = new SticksLeaderboardClient(storage, "https://sticks.example", http);

            var rulesets = await client.GetRulesets();
            Assert.That(rulesets, Has.Length.EqualTo(2));
            Assert.That(rulesets[0].Id, Is.EqualTo("sticks"));
            Assert.That(rulesets[1].Id, Is.EqualTo("fader"));
            Assert.That(rulesets[1].ReplaysEnabled, Is.False);

            var board = await client.GetLeaderboard("fader", 0);
            Assert.That(board.Name, Is.EqualTo("Fader"));
            Assert.That(board.PPVersion, Is.EqualTo(1));
            Assert.That(board.DifficultyVersion, Is.EqualTo(202611290));
            Assert.That(board.Entries, Has.Length.EqualTo(1));
            Assert.That(board.Entries[0].IsCurrent, Is.True);

            var top = await client.GetTopPlays("fader", 42);
            Assert.That(top.Ruleset, Is.EqualTo("fader"));
            Assert.That(top.Entries, Has.Length.EqualTo(1));
            var play = top.Entries[0];
            Assert.That(play.StarRating, Is.Null);
            Assert.That(play.StandardStarRating, Is.EqualTo(6.15).Within(1e-6));
            Assert.That(play.MissCount, Is.EqualTo(4));
            Assert.That(play.DisplayStats, Has.Length.EqualTo(6));
            Assert.That(play.DisplayStats![0].Label, Is.EqualTo("PERF"));
            Assert.That(play.ToScore(42).ActivationThreshold, Is.EqualTo(1f));
        }

        private sealed class FakeService : HttpMessageHandler
        {
            public List<string> Paths { get; } = new List<string>();
            public List<string> Summaries { get; } = new List<string>();
            public int ReplayPuts { get; private set; }
            public HttpStatusCode? NextSubmissionFailure { get; set; }
            public HttpStatusCode ReplayStatus { get; set; } = HttpStatusCode.Created;
            public int? ReplayRetryAfterSeconds { get; set; }
            public string PolicyRuleset { get; set; } = "sticks";
            public int PolicyDifficultyVersion { get; set; } = SticksDifficultyCalculator.CurrentVersion;
            public bool ReplaysEnabled { get; set; }
            public bool MultiMode { get; set; }
            public string SubmissionRuleset { get; set; } = "sticks";
            public string PlayersRuleset { get; set; } = "sticks";
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string path = request.RequestUri!.AbsolutePath;
                Paths.Add(path);
                if (request.Method == HttpMethod.Put && path.EndsWith("/replay", StringComparison.Ordinal))
                {
                    ReplayPuts++;
                    var replayResponse = new HttpResponseMessage(ReplayStatus)
                    {
                        Content = new StringContent(ReplayStatus == HttpStatusCode.Created ? "{\"stored\":true,\"alreadyStored\":false}" : "{\"error\":\"refused\"}", Encoding.UTF8, "application/json"),
                    };
                    if (ReplayRetryAfterSeconds is int seconds) replayResponse.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
                    return replayResponse;
                }
                string response = path switch
                {
                    "/auth/start" => "{\"id\":\"test\",\"url\":\"https://sticks.example/auth/browser?id=test\"}",
                    "/auth/complete" => JsonSerializer.Serialize(new { pending = false, userId = 42, token = new string('a', 64), expires = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds() }),
                    "/v1/rulesets" => MultiMode
                        ? JsonSerializer.Serialize(new
                        {
                            rulesets = new object[]
                            {
                                new { id = "sticks", name = "Sticks", generation = 1, ppVersion = SticksDifficultyCalculator.DisplayVersion, difficultyVersion = SticksDifficultyCalculator.CurrentVersion, replays = new { enabled = true } },
                                new { id = "fader", name = "Fader", generation = 1, ppVersion = 1, difficultyVersion = 202611290, replays = new { enabled = false } },
                            },
                        })
                        : "{\"rulesets\":[]}",
                    "/v1/rulesets/sticks/policy" => JsonSerializer.Serialize(new
                    {
                        ruleset = PolicyRuleset,
                        generation = 1,
                        ppVersion = SticksDifficultyCalculator.DisplayVersion,
                        difficultyVersion = PolicyDifficultyVersion,
                        whitelistedSets = new[] { 10 },
                        replays = ReplaysEnabled
                            ? new { enabled = true, retainedPerPlayer = 100, maxDurationSeconds = 1800, maxCompressedBytes = 4 << 20, maxRawBytes = 8 << 20 }
                            : null,
                    }),
                    "/v1/rulesets/sticks/scores" => JsonSerializer.Serialize(new { ruleset = SubmissionRuleset, accepted = true }),
                    "/v1/rulesets/sticks/leaderboard" => JsonSerializer.Serialize(new { ruleset = PlayersRuleset, entries = Array.Empty<object>() }),
                    "/v1/rulesets/fader/leaderboard" => JsonSerializer.Serialize(new
                    {
                        ruleset = "fader",
                        name = "Fader",
                        generation = 1,
                        ppVersion = 1,
                        difficultyVersion = 202611290,
                        entries = new object[]
                        {
                            new { rank = 1, userId = 42, username = "Player", pp = 320.5, difficultyVersion = 202611290, isCurrentVersion = true },
                        },
                    }),
                    "/v1/rulesets/fader/users/42/top" => JsonSerializer.Serialize(new
                    {
                        ruleset = "fader",
                        name = "Fader",
                        generation = 1,
                        difficultyVersion = 202611290,
                        player = new { userId = 42, username = "Player", pp = 320.5, difficultyVersion = 202611290, isCurrentVersion = true },
                        total = 1,
                        entries = new object[]
                        {
                            new
                            {
                                rank = 1, scoreId = "1".PadLeft(32, '0'), beatmapId = 5, beatmapSetId = 10,
                                sourceMd5 = "0123456789abcdef0123456789abcdef", playedAt = 1792417969000L, generation = 1,
                                difficultyVersion = 202611290, pp = 320.5, starRating = (double?)null, standardStarRating = 6.15,
                                accuracy = 0.985, maxCombo = 420, totalScore = 950000, activationThreshold = (float?)null,
                                title = "Fader Song", artist = "Artist", difficulty = "Extra",
                                judgements = new[] { 200, 30, 10, 5, 2, 4, 40, 1 },
                                missCount = 4,
                                displayStats = new object[]
                                {
                                    new { label = "PERF", value = 200, tone = "blue", description = "Perfect hits" },
                                    new { label = "GREAT", value = 30, tone = "blue", description = "Great hits" },
                                    new { label = "OK", value = 15, tone = "green", description = "Good and Ok hits" },
                                    new { label = "MEH", value = 2, tone = "yellow", description = "Meh hits" },
                                    new { label = "MISS", value = 4, tone = "red", description = "Missed notes" },
                                    new { label = "BREAKS", value = 1, tone = "orange", description = "Missed slide checks" },
                                },
                                replay = new { eligible = false, available = false, downloadPath = (string?)null },
                            },
                        },
                    }),
                    "/v1/disconnect" => "{\"disconnected\":true}",
                    _ => throw new InvalidOperationException(path),
                };
                if (path == "/v1/rulesets/sticks/scores")
                {
                    Assert.That(request.Headers.Authorization?.Parameter, Is.EqualTo(new string('a', 64)));
                    Summaries.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                    if (NextSubmissionFailure is HttpStatusCode failure)
                    {
                        NextSubmissionFailure = null;
                        return new HttpResponseMessage(failure) { Content = new StringContent("{\"error\":\"retry later\"}") };
                    }
                }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
            }
        }
    }
}
