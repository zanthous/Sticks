using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Database;
using osu.Game.Online.Leaderboards;
using osu.Game.Overlays;
using osu.Game.Overlays.Toolbar;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Scoring;
using osu.Game.Screens.Menu;
using osu.Game.Screens.Select;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    /// <summary>
    /// The "Create converted Sticks difficulties for the selected set" and "Import selected difficulty as
    /// osu!sticks map" buttons, pressed in osu!'s own song select with two songs of several difficulties. What
    /// each makes must be right in the database, and song select must be left on the new Sticks difficulty.
    /// </summary>
    /// <remarks>
    /// The screen is set up the way osu!'s own song select tests set it up.
    /// </remarks>
    [HeadlessTest]
    public partial class TestSceneSticksDifficultyButtonsInSongSelect : ScreenTestScene
    {
        private BeatmapManager beatmaps;
        private RealmRulesetStore rulesets;
        private OsuConfigManager config;
        private RealmDetachedBeatmapStore beatmapStore;
        private SongSelect songSelect;
        private BeatmapSetInfo set;
        private CountingUpdater updater;

        [Cached]
        private readonly OsuLogo logo;

        [Cached]
        private readonly VolumeOverlay volume;

        [Cached(typeof(INotificationOverlay))]
        private readonly INotificationOverlay notificationOverlay = new NotificationOverlay();

        [Cached]
        private readonly LeaderboardManager leaderboardManager = new LeaderboardManager();

        public TestSceneSticksDifficultyButtonsInSongSelect()
        {
            Children = new Drawable[]
            {
                new PopoverContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        leaderboardManager,
                        new Toolbar { State = { Value = Visibility.Visible } },
                        logo = new OsuLogo { Alpha = 0f },
                        volume = new VolumeOverlay(),
                    },
                },
            };

            Stack.Padding = new MarginPadding { Top = Toolbar.HEIGHT };
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

            dependencies.Cache(rulesets = new RealmRulesetStore(Realm));
            dependencies.Cache(Realm);
            dependencies.Cache(beatmaps = new BeatmapManager(LocalStorage, Realm, null, Dependencies.Get<AudioManager>(), Resources, Dependencies.Get<GameHost>(), Beatmap.Default));
            dependencies.Cache(config = new OsuConfigManager(LocalStorage));
            dependencies.Cache(new ScoreManager(rulesets, () => beatmaps, LocalStorage, Realm, API, config));
            dependencies.CacheAs<BeatmapStore>(beatmapStore = new RealmDetachedBeatmapStore());

            return dependencies;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(beatmapStore);
        }

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private static readonly string[] difficulty_names = { "Easy", "Hard", "Insane" };

        // The name the game gives a Sticks difficulty made from Hard with the single-difficulty button.
        private const string authored = "Sticks Converted";

        /// <summary>
        /// Song select, open under a ruleset on a song of three ordinary osu! difficulties, with one of its
        /// difficulties selected. With <paramref name="withAuthored"/> the song also has an authored Sticks
        /// difficulty that is listed as osu!, the way a download from osu! lists it.
        /// </summary>
        private void openSongSelectOn(string selected, string under, bool withAuthored)
        {
            AddStep("start from nothing", () =>
            {
                Ruleset.Value = rulesets.AvailableRulesets.First();
                Beatmap.SetDefault();
                SelectedMods.SetDefault();
                config.SetValue(OsuSetting.ShowConvertedBeatmaps, true);
                songSelect = null;
                beatmaps.Delete();

                // As the game sets it up: every save has osu! rate every difficulty of the saved set again.
                updater ??= new CountingUpdater(createBeatmapUpdater(beatmaps));
                beatmaps.ProcessBeatmap = (processed, scope) => updater.Process(processed, scope);
            });

            AddStep("import two songs with three difficulties each", () =>
            {
                set = beatmaps.Import(new ImportTask(package("Song"), $"sticks-song-select-{Guid.NewGuid():N}.osz")).GetResultSafely().AsNonNull().PerformRead(s => s.Detach());
                // With only one song in the list, song select selects for itself in ways it does not otherwise.
                beatmaps.Import(new ImportTask(package("Other song"), $"sticks-song-select-{Guid.NewGuid():N}.osz")).GetResultSafely();
            });

            if (withAuthored)
            {
                AddStep("give the song an authored Sticks difficulty, listed as osu!", () =>
                {
                    WorkingBeatmap source = beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(b => b.DifficultyName == "Hard"));
                    Guid made = SticksEditorBootstrap.CreateDifficulty(beatmaps, Realm, source, rulesets.GetRuleset(0).AsNonNull(), rulesets.GetRuleset("sticks").AsNonNull(),
                        retainConvertedObjects: true).BeatmapInfo.ID;

                    Realm.Write(realm => realm.Find<BeatmapInfo>(made).AsNonNull().Ruleset = realm.Find<RulesetInfo>("osu").AsNonNull());

                    Guid setId = set.ID;
                    set = beatmaps.QueryBeatmapSet(s => s.ID == setId).AsNonNull().PerformRead(s => s.Detach());

                    // osu! keeps the copy it opened while the difficulty was still osu!sticks for as long as memory
                    // is not reclaimed, and would hand that one to song select. Have it opened afresh.
                    beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(b => b.ID == made), true);
                });
            }

            AddAssert("every difficulty of the song is listed as osu!", () => set.Beatmaps.Count(b => b.Ruleset.OnlineID == 0), () => Is.EqualTo(withAuthored ? 4 : 3));

            AddStep("open song select", () => Stack.Push(songSelect = new SoloSongSelect()));
            AddUntilStep("it has loaded", () => Stack.CurrentScreen == songSelect && songSelect.IsLoaded);

            AddStep($"choose {under}", () => Ruleset.Value = rulesets.GetRuleset(under));
            AddUntilStep("the list has settled", () => !carousel.IsFiltering);

            AddStep($"select {selected}", () => Beatmap.Value = beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(b => b.DifficultyName == selected)));
            AddWaitStep("let song select take that in", 5);
            AddAssert($"{selected} is selected", () => Beatmap.Value.BeatmapInfo.DifficultyName, () => Is.EqualTo(selected));
            AddAssert("in the list too", () => carousel.CurrentBeatmap?.DifficultyName, () => Is.EqualTo(selected));
        }

        private BeatmapInfo[] difficultiesInTheDatabase()
        {
            Guid setId = set.ID;
            return beatmaps.QueryBeatmapSet(s => s.ID == setId).AsNonNull().PerformRead(s => s.Detach()).Beatmaps.ToArray();
        }

        /// <summary>
        /// Song select takes a moment over a change of selection, and more over a change of ruleset. The new
        /// difficulty must come to be selected, in the game and in the list, and must still be a good while
        /// later, when everything song select had in hand has run its course.
        /// </summary>
        private void assertComesToBeSelectedAndStays(Func<Guid> expected)
        {
            bool selected() => Ruleset.Value.ShortName == "sticks"
                               && Beatmap.Value.BeatmapInfo.ID == expected()
                               && !carousel.IsFiltering && carousel.CurrentBeatmap?.ID == expected();

            var since = new System.Diagnostics.Stopwatch();

            AddUntilStep("the new Sticks difficulty comes to be selected", selected);
            AddStep("start the clock", () => since.Restart());
            AddUntilStep("two seconds pass", () => since.ElapsedMilliseconds > 2000);

            AddAssert("the ruleset is osu!sticks", () => Ruleset.Value.ShortName, () => Is.EqualTo("sticks"));
            AddAssert("it is still the one selected", () => Beatmap.Value.BeatmapInfo.ID, () => Is.EqualTo(expected()));
            AddAssert("in the list too", () => carousel.CurrentBeatmap?.ID, () => Is.EqualTo(expected()));
            AddAssert("song select is still the screen", () => Stack.CurrentScreen, () => Is.SameAs(songSelect));
        }

        // Under osu!sticks, where a Sticks player sees the osu! difficulties as converts, and under osu!.
        [TestCase("Hard", "sticks")]
        [TestCase("Easy", "sticks")]
        [TestCase("Hard", "osu")]
        [TestCase("Insane", "osu")]
        public void TestEveryDifficultyOfTheSetIsConverted(string selected, string under)
        {
            SticksEditorBootstrap.ConvertedSet converted = null;
            int[] notesExpected = Array.Empty<int>();

            openSongSelectOn(selected, under, withAuthored: false);

            AddStep("note how many notes each difficulty converts to", () => notesExpected = difficulty_names.Select(name =>
                new SticksBeatmapConverter(beatmaps.GetWorkingBeatmap(set.Beatmaps.Single(b => b.DifficultyName == name), true).Beatmap, new SticksRuleset(),
                    forceProceduralConversion: true).Convert().HitObjects.Count).ToArray());

            AddStep("press the button", () =>
            {
                updater.Passes.Clear();
                converted = SticksEditorBootstrap.ConvertSelectedSet(songSelect, beatmaps, Realm, rulesets, Scheduler, updater);
            });

            AddAssert("nothing failed", () => converted.Failed, () => Is.Empty);
            // Left to itself osu! rates the whole set after each of the two saves a new difficulty takes: here
            // six passes over a set growing from four difficulties to six. That is what made the button slow.
            AddAssert("osu! rated the song once, when all were made", () => updater.Passes.ToArray(), () => Is.EqualTo(new[] { (set.ID, 6) }));
            AddAssert("so every difficulty has its star rating", () => difficultiesInTheDatabase().Select(b => b.StarRating >= 0).ToArray(), () => Is.All.True);
            AddAssert("each difficulty got a Sticks one named after it", () => converted.Created.Select(c => c.BeatmapInfo.DifficultyName).ToArray(),
                () => Is.EqualTo(difficulty_names.Select(name => $"{name} (Sticks Converted)").ToArray()));
            AddAssert("holding that difficulty's converted notes", () => converted.Created.Select(c => c.GetPlayableBeatmap(c.BeatmapInfo.Ruleset).HitObjects.Count).ToArray(),
                () => Is.EqualTo(notesExpected));
            AddAssert("which differ from one difficulty to the next", () => notesExpected.Distinct().Count(), () => Is.EqualTo(3));
            AddAssert("the one for the selected difficulty is known", () => converted.ForSelected?.BeatmapInfo.DifficultyName, () => Is.EqualTo($"{selected} (Sticks Converted)"));

            AddAssert("the song has three osu!sticks difficulties", () => difficultiesInTheDatabase().Count(b => b.Ruleset.ShortName == "sticks"), () => Is.EqualTo(3));
            AddAssert("and its three osu! ones as they were", () => difficultiesInTheDatabase().Where(b => b.Ruleset.OnlineID == 0).Select(b => (b.ID, b.DifficultyName, b.MD5Hash)).Order().ToArray(),
                () => Is.EqualTo(set.Beatmaps.Select(b => (b.ID, b.DifficultyName, b.MD5Hash)).Order().ToArray()));

            assertComesToBeSelectedAndStays(() => converted.ForSelected.BeatmapInfo.ID);

            // Last, because it rewrites one of the osu! difficulties checked above.
            AddStep("save one of the osu! difficulties", () =>
            {
                updater.Passes.Clear();
                WorkingBeatmap easy = beatmaps.GetWorkingBeatmap(difficultiesInTheDatabase().Single(b => b.DifficultyName == "Easy"), true);
                beatmaps.Save(easy.BeatmapInfo, easy.Beatmap);
            });
            AddAssert("osu! goes on rating after later saves", () => updater.Passes.Count, () => Is.EqualTo(1));
        }

        [TestCase("sticks")]
        [TestCase("osu")]
        public void TestTheSelectedDifficultyIsImported(string under)
        {
            WorkingBeatmap restored = null;

            openSongSelectOn(authored, under, withAuthored: true);

            AddStep("press the button", () => restored = SticksEditorBootstrap.ImportSelectedDifficulty(songSelect, beatmaps, Realm, rulesets, Scheduler));

            AddAssert("it imported the selected one", () => restored.BeatmapInfo.DifficultyName, () => Is.EqualTo(authored));
            AddAssert("the database has only that one as osu!sticks", () => difficultiesInTheDatabase().Where(b => b.Ruleset.ShortName == "sticks").Select(b => b.ID).ToArray(),
                () => Is.EqualTo(new[] { restored.BeatmapInfo.ID }));

            assertComesToBeSelectedAndStays(() => restored.BeatmapInfo.ID);
        }

        private static MemoryStream package(string title)
        {
            var stream = new MemoryStream();

            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                for (int i = 0; i < difficulty_names.Length; i++)
                {
                    var text = new StringBuilder();
                    text.Append("osu file format v14\n\n[General]\nAudioFilename: audio.mp3\nMode: 0\n\n");
                    text.Append($"[Metadata]\nTitle:{title}\nArtist:Test\nCreator:Test\nVersion:{difficulty_names[i]}\n\n");
                    text.Append("[Difficulty]\nHPDrainRate:5\nCircleSize:4\nOverallDifficulty:5\nApproachRate:5\nSliderMultiplier:1.4\nSliderTickRate:1\n\n");
                    text.Append("[TimingPoints]\n0,500,4,2,0,100,1,0\n\n[HitObjects]\n");

                    // Each difficulty has a different number of circles, so no two files are alike.
                    for (int n = 0; n < 8 + i * 4; n++)
                        text.Append($"{64 + n * 97 % 384},{64 + n * 53 % 256},{1000 + n * 500},1,0,0:0:0:0:\n");

                    using var writer = new StreamWriter(archive.CreateEntry($"{difficulty_names[i]}.osu").Open(), new UTF8Encoding(false));
                    writer.Write(text.ToString());
                }

                // Not a real recording; osu! only needs the file to be there.
                using (Stream audio = archive.CreateEntry("audio.mp3").Open())
                    audio.Write(new byte[64]);
            }

            stream.Position = 0;
            return stream;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (rulesets.IsNotNull())
                rulesets.Dispose();

            updater?.Dispose();
        }

        /// <summary>osu!'s own updater, noting each set it is asked to rate and how many difficulties the set had.</summary>
        /// <summary>
        /// osu! 2026.1211.0 Tachyon and every later release construct a <see cref="BeatmapUpdater"/> from a
        /// <see cref="LocalCachedBeatmapMetadataSource"/>; the pinned osu! NuGet package (2026.1204.0) still takes a
        /// <see cref="Storage"/>. Pick whichever constructor the referenced osu! has. Once the pinned package has the
        /// new constructor, replace this with a direct call.
        /// </summary>
        private BeatmapUpdater createBeatmapUpdater(BeatmapManager beatmaps)
        {
            var constructor = typeof(BeatmapUpdater).GetConstructors().Single(c => c.GetParameters().Length == 4);
            Type metadataParameter = constructor.GetParameters()[3].ParameterType;

            object metadata = metadataParameter.IsAssignableFrom(typeof(LocalCachedBeatmapMetadataSource))
                ? new LocalCachedBeatmapMetadataSource(LocalStorage)
                : LocalStorage;

            return (BeatmapUpdater)constructor.Invoke(new[] { beatmaps, new BeatmapDifficultyCache(), API, metadata });
        }

        private sealed class CountingUpdater : IBeatmapUpdater
        {
            public readonly System.Collections.Generic.List<(Guid Set, int Difficulties)> Passes = new System.Collections.Generic.List<(Guid, int)>();

            private readonly IBeatmapUpdater real;

            public CountingUpdater(IBeatmapUpdater real)
            {
                this.real = real;
            }

            public void Queue(Live<BeatmapSetInfo> beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst) => real.Queue(beatmapSet, lookupScope);

            public void Process(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
            {
                Passes.Add((beatmapSet.ID, beatmapSet.Beatmaps.Count));
                real.Process(beatmapSet, lookupScope);
            }

            public void ProcessObjectCounts(BeatmapInfo beatmapInfo, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst) => real.ProcessObjectCounts(beatmapInfo, lookupScope);

            public void Dispose() => real.Dispose();
        }
    }
}
