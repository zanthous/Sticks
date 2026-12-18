#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Extensions;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring.Legacy;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Difficulty;
using osu.Game.Rulesets.Sticks.Edit;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.UI;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Edit;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    /// <summary>
    /// Covers persistence boundaries which codec-only tests cannot: the same database save and
    /// working-beatmap reload path used by the editor, followed by legacy package export/import.
    /// </summary>
    [HeadlessTest]
    public partial class SticksPersistenceIntegrationTest : OsuTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RulesetStore originalRulesets { get; set; } = null!;

        private PersistenceRulesetStore? persistenceRulesets;
        private WorkingBeatmap reference = null!;
        private WorkingBeatmap authored = null!;
        private IBeatmap reopened = null!;
        private MemoryStream exportedPackage = null!;
        private string[] exportedEntries = Array.Empty<string>();
        private string exportedCarrierText = string.Empty;
        private string storedCarrierBeforeExport = string.Empty;
        private string storedCarrierAfterExport = string.Empty;
        private Guid originalSetId;
        private Guid importedSetId;
        private int importedOnlineSetId;
        private int importedOnlineBeatmapId;
        private string[] unmanagedSourceFilesBeforeExport = Array.Empty<string>();
        private string[] unmanagedSourceFilesAfterExport = Array.Empty<string>();
        private Guid[] unmanagedSourceBeatmapsBeforeExport = Array.Empty<Guid>();
        private Guid[] unmanagedSourceBeatmapsAfterExport = Array.Empty<Guid>();

        private void addRulesetSetupSteps()
        {
            AddStep("register package rulesets", () =>
            {
                persistenceRulesets = new PersistenceRulesetStore(originalRulesets);
                osu.Game.Beatmaps.Formats.Decoder.RegisterDependencies(persistenceRulesets);

                Realm.Write(realm =>
                {
                    foreach (RulesetInfo ruleset in persistenceRulesets.AvailableRulesets)
                    {
                        if (realm.Find<RulesetInfo>(ruleset.ShortName) == null)
                            realm.Add(ruleset.Clone());
                    }
                });
            });
        }

        private void addAuthoredDifficultySetupSteps()
        {
            AddStep("import reference package", () =>
            {
                reference = beatmaps.Import(new ImportTask(createReferencePackage(), "sticks-persistence-reference.osz"))
                                    .GetResultSafely().AsNonNull()
                                    .PerformRead(set => beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(beatmap => beatmap.DifficultyName == "Reference")));
            });

            AddStep("create authored difficulty", () =>
            {
                authored = SticksEditorBootstrap.CreateDifficulty(
                    beatmaps,
                    Realm,
                    reference,
                    reference.BeatmapInfo.Ruleset,
                    new SticksRuleset().RulesetInfo,
                    retainConvertedObjects: false);
            });
        }

        private void addAuthorAndSaveSteps(bool seedPositiveOnlineBeatmapId = false, bool includeClicks = false)
        {
            AddStep("author objects in editor", () =>
            {
                IBeatmap playable = authored.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
                var editor = new EditorBeatmap(playable, beatmapInfo: authored.BeatmapInfo);
                foreach (SticksHitObject hitObject in createAuthoredObjects())
                    editor.Add(hitObject);

                if (includeClicks)
                {
                    editor.Add(new SticksClick { StartTime = 4000, Side = StickSide.Right });
                    editor.Add(new SticksClickHold { StartTime = 4500, Duration = 975.125, Side = StickSide.Left,
                        Samples = new[] { new HitSampleInfo(HitSampleInfo.HIT_CLAP, volume: 53) } });
                }

                if (seedPositiveOnlineBeatmapId)
                    editor.BeatmapInfo.OnlineID = 97531;

                // This is the exact save pairing used by Editor.Save().
                beatmaps.Save(editor.BeatmapInfo, editor.PlayableBeatmap);
            });
        }

        [TearDownSteps]
        public void RestoreDecoderRulesets()
        {
            AddStep("restore decoder rulesets", () =>
            {
                osu.Game.Beatmaps.Formats.Decoder.RegisterDependencies(originalRulesets);
                persistenceRulesets?.Dispose();
                persistenceRulesets = null;
            });
        }

        [Test]
        public void TestEditorSavesMixedTapAndClickHoldWithOlderNotes()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps(includeClicks: true);
            AddStep("reload through lazer and convert with Double Encore", () =>
            {
                var persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                var fresh = beatmaps.GetWorkingBeatmap(persisted, refetch: true);
                reopened = fresh.GetPlayableBeatmap(new SticksRuleset().RulesetInfo, new Mod[] { new Mods.SticksModDoubleEncore() });
                Assert.That(reopened.HitObjects.Count, Is.EqualTo(5));
                Assert.That(reopened.HitObjects[1], Is.TypeOf<SticksSlider>());
                Assert.That(reopened.HitObjects[3], Is.TypeOf<SticksClick>());
                Assert.That(reopened.HitObjects[4], Is.TypeOf<SticksClickHold>());
                var hold = (SticksClickHold)reopened.HitObjects[4];
                Assert.That(hold.Side, Is.EqualTo(StickSide.Left));
                Assert.That(hold.EndTime, Is.EqualTo(5475.125));
                Assert.That(hold.NestedHitObjects.OfType<SticksHoldTail>().Single().StartTime, Is.EqualTo(hold.EndTime));
                Assert.That(hold.CreatePlayableSamples().Any(s => s.Name == HitSampleInfo.HIT_CLAP && s.Volume == 53), Is.True);
            });
        }

        [Test]
        public void TestEditorSaveCloseAndReopenThroughBeatmapManager()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps();

            AddStep("close and reopen working beatmap", () =>
            {
                BeatmapInfo persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                WorkingBeatmap fresh = beatmaps.GetWorkingBeatmap(persisted, refetch: true);
                reopened = fresh.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
            });

            AddAssert("objects survive editor reopen", objectsAreIntact);
        }

        [Test]
        public void TestRestoreAuthoredDifficultyAfterExternalImportResetsRuleset()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps();

            AddStep("simulate external import resetting mode", () =>
            {
                Realm.Write(realm =>
                {
                    BeatmapInfo liveBeatmap = realm.Find<BeatmapInfo>(authored.BeatmapInfo.ID).AsNonNull();
                    liveBeatmap.Ruleset = realm.Find<RulesetInfo>("osu").AsNonNull();
                });

                BeatmapInfo resetInfo = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                WorkingBeatmap reset = beatmaps.GetWorkingBeatmap(resetInfo, refetch: true);
                Assert.That(reset.BeatmapInfo.Ruleset.ShortName, Is.EqualTo("osu"));

                WorkingBeatmap restored = SticksEditorBootstrap.RestoreAuthoredDifficulty(
                    beatmaps,
                    Realm,
                    reset,
                    new SticksRuleset().RulesetInfo);

                Assert.That(restored.BeatmapInfo.Ruleset.ShortName, Is.EqualTo("sticks"));
                reopened = restored.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
            });

            AddAssert("objects survive identity restoration", objectsAreIntact);
        }

        [Test]
        public void TestExternalEditRecoveryRestoresAuthoredSticksDifficultiesAfterImportAsUpdate()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps();

            Guid beforeSetId = Guid.Empty;
            DateTimeOffset beforeDateAdded = default;
            Guid updatedSetId = Guid.Empty;
            Guid updatedSticksId = Guid.Empty;
            Guid updatedReferenceId = Guid.Empty;
            string rulesetBeforeRecovery = string.Empty;

            AddStep("run real BeginExternalEditing, modify file, and Finish", () =>
            {
                BeatmapInfo persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                BeatmapSetInfo originalSet = persisted.BeatmapSet.AsNonNull();
                beforeSetId = originalSet.ID;
                beforeDateAdded = Realm.Run(r => r.Find<BeatmapSetInfo>(beforeSetId).AsNonNull().DateAdded);

                ExternalEditOperation<BeatmapSetInfo> op = beatmaps.BeginExternalEditing(originalSet).GetResultSafely();
                File.WriteAllText(Path.Combine(op.MountedPath, "external-edit-note.txt"), "edited externally");

                Live<BeatmapSetInfo> updated = op.Finish().GetResultSafely().AsNonNull();
                updated.PerformRead(set =>
                {
                    updatedSetId = set.ID;
                    BeatmapInfo sticksDiff = set.Beatmaps.Single(b => b.DifficultyName == authored.BeatmapInfo.DifficultyName);
                    BeatmapInfo referenceDiff = set.Beatmaps.Single(b => b.DifficultyName == "Reference");
                    updatedSticksId = sticksDiff.ID;
                    updatedReferenceId = referenceDiff.ID;
                    rulesetBeforeRecovery = sticksDiff.Ruleset.ShortName;
                });
            });

            AddAssert("external edit replaced set and reset mode to osu", () =>
                updatedSetId != beforeSetId && rulesetBeforeRecovery == "osu");

            AddStep("run SticksExternalEditRecovery.RestoreReplacementSet", () =>
            {
                IReadOnlyList<WorkingBeatmap> restored = SticksExternalEditRecovery.RestoreReplacementSet(
                    beatmaps,
                    Realm,
                    new SticksRuleset().RulesetInfo,
                    beforeSetId,
                    beforeDateAdded);

                Assert.That(restored.Select(w => w.BeatmapInfo.ID), Is.EqualTo(new[] { updatedSticksId }));
                reopened = restored.Single().GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
            });

            AddAssert("authored Sticks objects survive external edit recovery", objectsAreIntact);
            AddAssert("Sticks difficulty restored in Realm and WorkingBeatmap cache", () =>
            {
                BeatmapInfo restoredInfo = beatmaps.QueryBeatmap(b => b.ID == updatedSticksId).AsNonNull();
                WorkingBeatmap cached = beatmaps.GetWorkingBeatmap(restoredInfo);
                return restoredInfo.Ruleset.ShortName == "sticks"
                       && restoredInfo.Ruleset.OnlineID == -1
                       && cached.BeatmapInfo.Ruleset.ShortName == "sticks";
            });
            AddAssert("ordinary osu!standard difficulty remains osu!standard", () =>
                beatmaps.QueryBeatmap(b => b.ID == updatedReferenceId).AsNonNull().Ruleset.ShortName == "osu");
        }

        [Test]
        public void TestImportedPublishedDifficultyKeepsItsIdentityAndCountsOnceApproved()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps();

            AddStep("simulate a download from osu!, listed as osu!standard", () => Realm.Write(realm =>
            {
                // What an unranked upload to osu! gives a difficulty.
                BeatmapInfo published = realm.Find<BeatmapInfo>(authored.BeatmapInfo.ID).AsNonNull();
                published.Ruleset = realm.Find<RulesetInfo>("osu").AsNonNull();
                published.OnlineID = 97531;
                published.OnlineMD5Hash = published.MD5Hash;
                published.Status = BeatmapOnlineStatus.Graveyard;
            }));

            AddStep("import it as osu!sticks", () =>
            {
                BeatmapInfo listed = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                WorkingBeatmap restored = SticksEditorBootstrap.RestoreAuthoredDifficulty(
                    beatmaps,
                    Realm,
                    beatmaps.GetWorkingBeatmap(listed, refetch: true),
                    new SticksRuleset().RulesetInfo);

                reopened = restored.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
            });

            AddAssert("objects survive the import", objectsAreIntact);
            AddAssert("published identity survives, so a play counts once the set is approved", () =>
            {
                BeatmapInfo imported = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                SticksProfileScore? record = SticksProfileScore.Capture(new ScoreInfo
                {
                    User = new APIUser { Id = 42, Username = "Test" },
                    BeatmapInfo = imported,
                    Accuracy = 0.98,
                    MaxCombo = 3,
                    TotalScore = 980000,
                    Date = DateTimeOffset.UtcNow,
                }, 100, SticksDifficultyCalculator.CurrentVersion, 0.97f);

                return imported.Ruleset.ShortName == "sticks" && imported.OnlineID == 97531 && imported.Status == BeatmapOnlineStatus.Graveyard
                       && record != null && record.BeatmapId == 97531 && record.BeatmapSetId == 24680
                       && record.MatchesPublishedMap && !record.Ranked
                       && !SticksProfilePolicy.IsEligible(record, new HashSet<int>())
                       && SticksProfilePolicy.IsEligible(record, new HashSet<int> { 24680 });
            });
        }

        [Test]
        public void TestAuthoredCarrierOszExportAndImportRoundTrip()
        {
            addRulesetSetupSteps();
            addAuthoredDifficultySetupSteps();
            addAuthorAndSaveSteps(seedPositiveOnlineBeatmapId: true);

            AddStep("export selected carrier package", () =>
            {
                BeatmapInfo persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                BeatmapSetInfo unmanagedSource = persisted.BeatmapSet.AsNonNull();
                originalSetId = unmanagedSource.ID;
                unmanagedSourceFilesBeforeExport = unmanagedSource.Files.Select(file => file.Filename).Order(StringComparer.Ordinal).ToArray();
                unmanagedSourceBeatmapsBeforeExport = unmanagedSource.Beatmaps.Select(beatmap => beatmap.ID).Order().ToArray();
                storedCarrierBeforeExport = readStoredCarrier(persisted);
                exportedPackage = new MemoryStream();
                new SticksBeatmapPackageExporter(LocalStorage, persisted.ID)
                    .ExportToStream(unmanagedSource, exportedPackage, null);

                unmanagedSourceFilesAfterExport = unmanagedSource.Files.Select(file => file.Filename).Order(StringComparer.Ordinal).ToArray();
                unmanagedSourceBeatmapsAfterExport = unmanagedSource.Beatmaps.Select(beatmap => beatmap.ID).Order().ToArray();

                exportedPackage.Position = 0;
                using (var archive = new ZipArchive(exportedPackage, ZipArchiveMode.Read, leaveOpen: true))
                {
                    exportedEntries = archive.Entries.Select(entry => entry.FullName).ToArray();
                    ZipArchiveEntry carrier = archive.Entries.Single(entry => entry.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                    using var reader = new StreamReader(carrier.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    exportedCarrierText = reader.ReadToEnd();
                }

                storedCarrierAfterExport = readStoredCarrier(beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull());
                exportedPackage.Position = 0;
            });

            AddAssert("only selected difficulty exported", () => exportedEntries.Count(entry => entry.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)) == 1);
            AddAssert("source contains nested orphan fixture", () => unmanagedSourceFilesBeforeExport.Contains("orphan/nested-official.osu"));
            AddAssert("nested orphan difficulty omitted", () => !exportedEntries.Contains("orphan/nested-official.osu"));
            AddAssert("audio resource exported", () => exportedEntries.Contains("audio.wav"));
            AddAssert("background resource exported", () => exportedEntries.Contains("background.jpg"));
            AddAssert("custom sample exported", () => exportedEntries.Contains("custom.wav"));
            AddAssert("source carrier retained online beatmap id", () => storedCarrierBeforeExport.Contains("BeatmapID: 97531", StringComparison.Ordinal));
            AddAssert("source carrier retained online set id", () => storedCarrierBeforeExport.Contains("BeatmapSetID: 24680", StringComparison.Ordinal));
            AddAssert("export strips beatmap online id", () => !exportedCarrierText.Contains("BeatmapID:", StringComparison.Ordinal));
            AddAssert("export strips set online id", () => !exportedCarrierText.Contains("BeatmapSetID:", StringComparison.Ordinal));
            AddAssert("export does not mutate stored carrier", () => storedCarrierAfterExport == storedCarrierBeforeExport);
            AddAssert("export does not mutate unmanaged source files", () => unmanagedSourceFilesAfterExport.SequenceEqual(unmanagedSourceFilesBeforeExport));
            AddAssert("export does not mutate unmanaged source difficulties", () => unmanagedSourceBeatmapsAfterExport.SequenceEqual(unmanagedSourceBeatmapsBeforeExport));

            AddStep("import exported carrier package", () =>
            {
                var imported = beatmaps.Import(new ImportTask(exportedPackage, "sticks-authored-carrier.osz"))
                                       .GetResultSafely().AsNonNull();

                reopened = imported.PerformRead(set =>
                {
                    importedSetId = set.ID;
                    importedOnlineSetId = set.OnlineID;
                    BeatmapInfo sticksCarrier = set.Beatmaps.Single();
                    importedOnlineBeatmapId = sticksCarrier.OnlineID;
                    return beatmaps.GetWorkingBeatmap(sticksCarrier).GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
                });
            });

            AddAssert("objects survive legacy export and import", objectsAreIntact);
            AddAssert("import creates a detached set", () => importedSetId != originalSetId);
            AddAssert("imported set has no official online id", () => importedOnlineSetId <= 0);
            AddAssert("imported beatmap has no official online id", () => importedOnlineBeatmapId <= 0);
            AddAssert("source online set survives collision import", () => Realm.Run(realm =>
                realm.Find<BeatmapSetInfo>(originalSetId) is BeatmapSetInfo set && !set.DeletePending && set.OnlineID == 24680));
        }

        private string readStoredCarrier(BeatmapInfo beatmap)
        {
            BeatmapSetInfo set = beatmap.BeatmapSet.AsNonNull();
            string path = beatmap.Path.AsNonNull();
            var usage = set.Files.Single(file => string.Equals(file.Filename, path, StringComparison.OrdinalIgnoreCase));
            using Stream stream = LocalStorage.GetStorageForDirectory("files").GetStream(usage.File.GetStoragePath()).AsNonNull();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        private bool objectsAreIntact()
        {
            SticksHitObject[] objects = reopened.HitObjects.Cast<SticksHitObject>().ToArray();
            if (objects.Length != 3 || !objects.Select(hitObject => hitObject.StartTime).SequenceEqual(new[] { 1000d, 1750, 3500 }))
                return false;

            if (objects[0] is not SticksFlick flick
                || flick.Side != StickSide.Left
                || Math.Abs(flick.Angle - 45) > 0.001)
                return false;

            // The fixture deliberately saves a legacy hold. Reload must preserve its input,
            // timeline and hitsounds while upgrading its representation to one stationary span.
            if (objects[1] is not SticksSlider hold
                || !hold.IsStationary || hold.SegmentCount != 1 || hold.RepeatCount != 0
                || hold.Side != StickSide.Right
                || Math.Abs(hold.Angle - 225) > 0.001
                || Math.Abs(hold.Duration - 1250) > 0.001
                || !hold.CreatePlayableSamples().Select(sample => (sample.Name, sample.Volume))
                        .SequenceEqual(new[] { (HitSampleInfo.HIT_NORMAL, 64), (HitSampleInfo.HIT_CLAP, 64) }))
                return false;

            return objects[2] is SticksSlider slider
                   && slider.Side == StickSide.Left
                   && Math.Abs(slider.Angle - 15) <= 0.001
                   && Math.Abs(slider.Duration - 2500) <= 0.001
                   && slider.HasCustomSegments
                   && slider.SegmentArcAngles.SequenceEqual(new[] { 90f, -135f, 180f });
        }

        private static SticksHitObject[] createAuthoredObjects()
        {
            var slider = new SticksSlider
            {
                StartTime = 3500,
                Duration = 2500,
                Side = StickSide.Left,
                Angle = 15,
            };
            slider.SetCustomSegments(new[] { 90f, -135f, 180f });

            return
            [
                new SticksFlick
                {
                    StartTime = 1000,
                    Side = StickSide.Left,
                    Angle = 45,
                },
                new SticksHold
                {
                    StartTime = 1750,
                    Duration = 1250,
                    Side = StickSide.Right,
                    Angle = 225,
                    Samples = new[]
                    {
                        new HitSampleInfo(HitSampleInfo.HIT_NORMAL, volume: 64),
                        new HitSampleInfo(HitSampleInfo.HIT_CLAP, volume: 64),
                    },
                },
                slider,
            ];
        }

        private static MemoryStream createReferencePackage()
        {
            const string beatmap = """
                                   osu file format v14

                                   [General]
                                   AudioFilename: audio.wav
                                   Mode: 0

                                   [Editor]
                                   DistanceSpacing: 1
                                   BeatDivisor: 4
                                   GridSize: 4
                                   TimelineZoom: 1

                                   [Metadata]
                                   Title:Sticks persistence integration
                                   Artist:Test
                                   Creator:Zankai LLC
                                   Version:Reference
                                   BeatmapID:13579
                                   BeatmapSetID:24680

                                   [Difficulty]
                                   HPDrainRate:5
                                   CircleSize:5
                                   OverallDifficulty:5
                                   ApproachRate:5
                                   SliderMultiplier:1.4
                                   SliderTickRate:1

                                   [TimingPoints]
                                   0,500,4,2,0,100,1,0
                                   2500,375,4,2,0,100,1,0

                                   [Events]
                                   0,0,"background.jpg",0,0

                                   [HitObjects]
                                   256,192,1000,1,0,0:0:0:100:sticks-v1~f~x~0.wav
                                   """;

            var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("reference.osu").Open(), new UTF8Encoding(false)))
                    writer.Write(beatmap);

                // lazer stores nested .osu entries as files but deliberately does not model them
                // as difficulties. The exporter must still exclude this collision-bearing orphan.
                using (var writer = new StreamWriter(archive.CreateEntry("orphan/nested-official.osu").Open(), new UTF8Encoding(false)))
                    writer.Write(beatmap.Replace("Version:Reference", "Version:Nested orphan", StringComparison.Ordinal)
                                                .Replace("BeatmapID:13579", "BeatmapID:86420", StringComparison.Ordinal));

                using (Stream audio = archive.CreateEntry("audio.wav").Open())
                    audio.Write(createSilentWave());

                using (Stream background = archive.CreateEntry("background.jpg").Open())
                    background.Write(new byte[] { 0xff, 0xd8, 0xff, 0xd9 });

                using (Stream customSample = archive.CreateEntry("custom.wav").Open())
                    customSample.Write(createSilentWave());

                // This deliberately occupies Sticks' reserved carrier namespace while remaining
                // ordinary source-map data. The explicit editor conversion must ignore it.
                using (Stream markerLikeSample = archive.CreateEntry("sticks-v1~f~x~0.wav").Open())
                    markerLikeSample.Write(createSilentWave());
            }

            stream.Position = 0;
            return stream;
        }

        private static byte[] createSilentWave()
        {
            // PCM, mono, 8 kHz, 16-bit, one silent sample.
            return
            [
                0x52, 0x49, 0x46, 0x46, 0x26, 0x00, 0x00, 0x00,
                0x57, 0x41, 0x56, 0x45, 0x66, 0x6d, 0x74, 0x20,
                0x10, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00,
                0x40, 0x1f, 0x00, 0x00, 0x80, 0x3e, 0x00, 0x00,
                0x02, 0x00, 0x10, 0x00, 0x64, 0x61, 0x74, 0x61,
                0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
            ];
        }

        internal static SticksHitObject[] CreateAuthoredObjects() => createAuthoredObjects();

        internal static MemoryStream CreateReferencePackage() => createReferencePackage();

        internal static bool AreAuthoredObjectsIntact(IBeatmap beatmap)
        {
            SticksHitObject[] objects = beatmap.HitObjects.Cast<SticksHitObject>().ToArray();
            if (objects.Length != 3 || !objects.Select(hitObject => hitObject.StartTime).SequenceEqual(new[] { 1000d, 1750, 3500 }))
                return false;

            if (objects[0] is not SticksFlick flick
                || flick.Side != StickSide.Left
                || Math.Abs(flick.Angle - 45) > 0.001)
                return false;

            if (objects[1] is not SticksSlider hold
                || !hold.IsStationary || hold.SegmentCount != 1 || hold.RepeatCount != 0
                || hold.Side != StickSide.Right
                || Math.Abs(hold.Angle - 225) > 0.001
                || Math.Abs(hold.Duration - 1250) > 0.001
                || !hold.CreatePlayableSamples().Select(sample => (sample.Name, sample.Volume))
                        .SequenceEqual(new[] { (HitSampleInfo.HIT_NORMAL, 64), (HitSampleInfo.HIT_CLAP, 64) }))
                return false;

            return objects[2] is SticksSlider slider
                   && slider.Side == StickSide.Left
                   && Math.Abs(slider.Angle - 15) <= 0.001
                   && Math.Abs(slider.Duration - 2500) <= 0.001
                   && slider.HasCustomSegments
                   && slider.SegmentArcAngles.SequenceEqual(new[] { 90f, -135f, 180f });
        }

        internal sealed class PersistenceRulesetStore : RulesetStore
        {
            private readonly RulesetInfo[] availableRulesets;

            public override IEnumerable<RulesetInfo> AvailableRulesets => availableRulesets;

            public PersistenceRulesetStore(RulesetStore original)
            {
                RulesetInfo standard = new PersistenceStandardRuleset().RulesetInfo;
                RulesetInfo sticks = new SticksRuleset().RulesetInfo;

                availableRulesets = original.AvailableRulesets
                                            .Where(ruleset => ruleset.ShortName != standard.ShortName && ruleset.ShortName != sticks.ShortName)
                                            .Append(standard)
                                            .Append(sticks)
                                            .ToArray();
            }
        }
    }

    [HeadlessTest]
    public partial class SticksExternalEditRecoveryTest : EditorTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RulesetStore originalRulesets { get; set; } = null!;

        private SticksPersistenceIntegrationTest.PersistenceRulesetStore? persistenceRulesets;
        private WorkingBeatmap authored = null!;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new SticksRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, osu.Game.Storyboards.Storyboard? storyboard = null) =>
            authored;

        public override void SetUpSteps()
        {
            AddStep("prepare database-backed authored Sticks beatmap", () =>
            {
                persistenceRulesets = new SticksPersistenceIntegrationTest.PersistenceRulesetStore(originalRulesets);
                osu.Game.Beatmaps.Formats.Decoder.RegisterDependencies(persistenceRulesets);

                Realm.Write(realm =>
                {
                    foreach (RulesetInfo ruleset in persistenceRulesets.AvailableRulesets)
                    {
                        if (realm.Find<RulesetInfo>(ruleset.ShortName) == null)
                            realm.Add(ruleset.Clone());
                    }
                });

                WorkingBeatmap reference = beatmaps.Import(new ImportTask(SticksPersistenceIntegrationTest.CreateReferencePackage(), "sticks-external-edit-ref.osz"))
                                                   .GetResultSafely().AsNonNull()
                                                   .PerformRead(set => beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(b => b.DifficultyName == "Reference")));

                authored = SticksEditorBootstrap.CreateDifficulty(
                    beatmaps,
                    Realm,
                    reference,
                    reference.BeatmapInfo.Ruleset,
                    new SticksRuleset().RulesetInfo,
                    retainConvertedObjects: false);

                IBeatmap playable = authored.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
                var editorBeatmap = new EditorBeatmap(playable, beatmapInfo: authored.BeatmapInfo);
                foreach (SticksHitObject hitObject in SticksPersistenceIntegrationTest.CreateAuthoredObjects())
                    editorBeatmap.Add(hitObject);

                beatmaps.Save(editorBeatmap.BeatmapInfo, editorBeatmap.PlayableBeatmap);

                BeatmapInfo persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                authored = beatmaps.GetWorkingBeatmap(persisted, refetch: true);
            });

            base.SetUpSteps();
        }

        [TearDownSteps]
        public void RestoreDecoderRulesets()
        {
            AddStep("restore decoder rulesets", () =>
            {
                osu.Game.Beatmaps.Formats.Decoder.RegisterDependencies(originalRulesets);
                persistenceRulesets?.Dispose();
                persistenceRulesets = null;
            });
        }

        [Test]
        public void TestEditorAutomaticallyRecoversSticksRulesetAfterExternalEdit()
        {
            Editor? firstEditor = null;
            EditorLoader? loader = null;
            Guid originalSetId = Guid.Empty;
            Guid updatedSetId = Guid.Empty;
            Guid updatedReferenceId = Guid.Empty;

            AddUntilStep("wait for Sticks composer", () =>
            {
                firstEditor = Editor;
                loader = firstEditor.GetParentScreen() as EditorLoader;
                return loader != null && firstEditor.ChildrenOfType<SticksHitObjectComposer>().Any(c => c.IsLoaded);
            });

            AddStep("perform external edit and switch difficulty like ExternalEditScreen.finish", () =>
            {
                BeatmapInfo persisted = beatmaps.QueryBeatmap(info => info.ID == authored.BeatmapInfo.ID).AsNonNull();
                BeatmapSetInfo originalSet = persisted.BeatmapSet.AsNonNull();
                originalSetId = originalSet.ID;

                ExternalEditOperation<BeatmapSetInfo> op = beatmaps.BeginExternalEditing(originalSet).GetResultSafely();
                File.WriteAllText(Path.Combine(op.MountedPath, "external-edit-note.txt"), "edited externally");
                Live<BeatmapSetInfo> updatedSet = op.Finish().GetResultSafely().AsNonNull();

                updatedSetId = updatedSet.ID;
                updatedReferenceId = updatedSet.Value.Beatmaps.Single(b => b.DifficultyName == "Reference").ID;
                BeatmapInfo target = updatedSet.Value.Beatmaps.Single(b => b.DifficultyName == authored.BeatmapInfo.DifficultyName);

                firstEditor!.SwitchToDifficulty(target);
            });

            AddUntilStep("reopened editor stays in Sticks with composer loaded", () =>
                loader!.GetChildScreen() is Editor reopenedEditor
                && !ReferenceEquals(reopenedEditor, firstEditor)
                && reopenedEditor.ReadyForUse
                && ((IOsuScreen)loader!).Ruleset.Value.ShortName == "sticks"
                && reopenedEditor.ChildrenOfType<SticksHitObjectComposer>().Any(c => c.IsLoaded));

            AddAssert("replacement set created and authored objects intact", () =>
            {
                IBeatmap reopened = ((IOsuScreen)loader!).Beatmap.Value.GetPlayableBeatmap(new SticksRuleset().RulesetInfo);
                return updatedSetId != originalSetId
                       && SticksPersistenceIntegrationTest.AreAuthoredObjectsIntact(reopened)
                       && beatmaps.QueryBeatmap(b => b.ID == updatedReferenceId).AsNonNull().Ruleset.ShortName == "osu";
            });
        }

        /// <summary>
        /// The same through osu!'s own "Edit externally" screen, left open a while as a mapper leaves it. Two things
        /// differ from the test above. The editor sits under that screen the whole time, and a screen under another
        /// is not alive. And osu! reimports in the background while the game goes on updating, so the watcher is
        /// told the original set is deleted before the reimported set can be told apart (this set has an osu! ID).
        /// </summary>
        [Test]
        public void TestEditorRecoversSticksRulesetThroughTheExternalEditScreen()
        {
            Editor? firstEditor = null;
            EditorLoader? loader = null;
            osu.Framework.Graphics.Containers.CompositeDrawable? externalEditScreen = null;
            var since = new System.Diagnostics.Stopwatch();

            AddUntilStep("wait for Sticks composer", () =>
            {
                firstEditor = Editor;
                loader = firstEditor.GetParentScreen() as EditorLoader;
                return loader != null && firstEditor.ChildrenOfType<SticksHitObjectComposer>().Any(c => c.IsLoaded);
            });

            AddStep("edit externally", () => firstEditor!.OnPressed(new osu.Framework.Input.Events.KeyBindingPressEvent<osu.Game.Input.Bindings.GlobalAction>(
                InputManager.CurrentState, osu.Game.Input.Bindings.GlobalAction.EditorEditExternally)));

            AddUntilStep("external edit screen ready", () =>
            {
                externalEditScreen = firstEditor!.GetChildScreen() as osu.Framework.Graphics.Containers.CompositeDrawable;
                return externalEditScreen?.ChildrenOfType<osu.Game.Graphics.UserInterface.DangerousRoundedButton>().FirstOrDefault()?.Enabled.Value == true;
            });

            // Longer than the watcher's once-a-second look at the editor.
            AddStep("start the clock", () => since.Restart());
            AddUntilStep("the mapper takes two seconds", () => since.ElapsedMilliseconds > 2000);

            AddStep("add a file to the mounted folder", () =>
            {
                // The screen's type is internal to osu!, so its operation is read by name.
                var operation = (ExternalEditOperation<BeatmapSetInfo>)externalEditScreen!.GetType().GetProperty("EditOperation")!.GetValue(externalEditScreen)!;
                File.WriteAllText(Path.Combine(operation.MountedPath, "external-edit-note.txt"), "edited externally");
            });

            AddStep("finish with the screen's button", () =>
                externalEditScreen!.ChildrenOfType<osu.Game.Graphics.UserInterface.DangerousRoundedButton>().First().TriggerClick());

            AddUntilStep("reopened editor is in Sticks with composer loaded", () =>
                loader!.GetChildScreen() is Editor reopenedEditor
                && !ReferenceEquals(reopenedEditor, firstEditor)
                && reopenedEditor.ReadyForUse
                && ((IOsuScreen)loader!).Ruleset.Value.ShortName == "sticks"
                && reopenedEditor.ChildrenOfType<SticksHitObjectComposer>().Any(c => c.IsLoaded));

            AddAssert("it is a reimported set, with the authored objects intact", () =>
            {
                WorkingBeatmap shown = ((IOsuScreen)loader!).Beatmap.Value;
                return shown.BeatmapInfo.ID != authored.BeatmapInfo.ID
                       && beatmaps.QueryBeatmap(b => b.ID == shown.BeatmapInfo.ID).AsNonNull().Ruleset.ShortName == "sticks"
                       && SticksPersistenceIntegrationTest.AreAuthoredObjectsIntact(shown.GetPlayableBeatmap(new SticksRuleset().RulesetInfo));
            });
        }
    }

    /// <summary>
    /// Test-only mode-0 implementation used because the standalone external-ruleset test package
    /// intentionally does not take a dependency on osu!standard's ruleset assembly.
    /// </summary>
    public sealed class PersistenceStandardRuleset : Ruleset, ILegacyRuleset
    {
        public override string Description => "osu!";
        public override string ShortName => "osu";

        int ILegacyRuleset.LegacyID => 0;

        public override IEnumerable<Mod> GetModsFor(ModType type) => Array.Empty<Mod>();

        public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null) => null!;

        public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap) => new PassThroughBeatmapConverter(beatmap);

        public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap) => new EmptyDifficultyCalculator(RulesetInfo, beatmap);

        ILegacyScoreSimulator ILegacyRuleset.CreateLegacyScoreSimulator() => new EmptyLegacyScoreSimulator();

        private sealed class PassThroughBeatmapConverter : IBeatmapConverter
        {
            public event Action<HitObject, IEnumerable<HitObject>>? ObjectConverted
            {
                add { }
                remove { }
            }

            public IBeatmap Beatmap { get; }

            public PassThroughBeatmapConverter(IBeatmap beatmap)
            {
                Beatmap = beatmap;
            }

            public bool CanConvert() => true;

            public IBeatmap Convert(CancellationToken cancellationToken = default) => Beatmap;
        }

        private sealed class EmptyLegacyScoreSimulator : ILegacyScoreSimulator
        {
            public LegacyScoreAttributes Simulate(IWorkingBeatmap workingBeatmap, IBeatmap playableBeatmap) => new LegacyScoreAttributes
            {
                MaxCombo = playableBeatmap.HitObjects.Count,
            };

            public double GetLegacyScoreMultiplier(IReadOnlyList<Mod> mods, LegacyBeatmapConversionDifficultyInfo difficulty) => 1;
        }

        private sealed class EmptyDifficultyCalculator : DifficultyCalculator
        {
            public EmptyDifficultyCalculator(IRulesetInfo ruleset, IWorkingBeatmap beatmap)
                : base(ruleset, beatmap)
            {
            }

            protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills) => new DifficultyAttributes(mods, 0)
            {
                MaxCombo = beatmap.HitObjects.Count,
            };

            protected override IEnumerable<DifficultyHitObject> CreateDifficultyHitObjects(IBeatmap beatmap, Mod[] mods) => Array.Empty<DifficultyHitObject>();

            protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods) => Array.Empty<Skill>();
        }
    }
}
