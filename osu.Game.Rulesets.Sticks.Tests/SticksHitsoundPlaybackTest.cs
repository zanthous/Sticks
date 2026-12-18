using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.IO;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Skinning;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    /// <summary>
    /// Check the independent sample and volume preferences on the channels used by the player.
    /// </summary>
    [HeadlessTest]
    public partial class SticksHitsoundPlaybackTest : PlayerTestScene
    {
        // The mapper changes volume through the timing points (30, 55, 80) and on single notes (20, 45).
        private const string source_map = """
                                          osu file format v14

                                          [General]
                                          Mode: 0
                                          SampleSet: Soft

                                          [Difficulty]
                                          HPDrainRate:5
                                          CircleSize:4
                                          OverallDifficulty:5
                                          ApproachRate:5
                                          SliderMultiplier:1.4
                                          SliderTickRate:2

                                          [TimingPoints]
                                          0,500,4,2,0,30,1,0
                                          1000,-100,4,2,0,55,0,0
                                          2000,-100,4,1,0,80,0,0

                                          [HitObjects]
                                          256,96,500,1,0,0:0:0:0:
                                          400,192,1000,1,8,0:0:0:0:
                                          256,288,1500,1,2,0:0:0:20:
                                          100,192,2000,2,0,L|380:192,1,280,4|8,0:0|0:0,0:0:0:0:
                                          256,192,3500,1,4,0:0:0:45:
                                          """;

        public enum MapSource
        {
            Standard,
            Native,
            SavedSticks,
        }

        private MapSource source;
        private readonly List<ISampleInfo> playedSamples = new List<ISampleInfo>();
        private readonly SortedSet<double> channelVolumes = new SortedSet<double>();
        private readonly HashSet<string> loopNames = new HashSet<string>();
        private readonly HashSet<int> loopVolumes = new HashSet<int>();

        protected override bool HasCustomSteps => true;

        protected override bool Autoplay => true;

        protected override Ruleset CreatePlayerRuleset() => new SticksRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset)
        {
            var player = base.CreatePlayer(ruleset);
            // The prior player can still be present during setup. Start recording as
            // soon as this one loads, before playback can advance past the first note.
            player.OnLoadComplete += _ =>
            {
                playedSamples.Clear();
                channelVolumes.Clear();
                loopNames.Clear();
                loopVolumes.Clear();
                player.GameplayState.LastPlayedSamples.BindValueChanged(samples =>
                {
                    if (player == Player && samples.NewValue != null)
                        playedSamples.AddRange(samples.NewValue);
                });
            };
            return player;
        }

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(source_map));
            using var reader = new LineBufferedReader(stream);
            Beatmap beatmap = new LegacyBeatmapDecoder { ApplyOffsets = false }.Decode(reader);
            if (source != MapSource.Standard)
            {
                beatmap.BeatmapInfo.Ruleset = ruleset;
                beatmap.HitObjects.Clear();
                var slider = new SticksSlider
                {
                    StartTime = 1500,
                    Duration = 2000,
                    ArcAngle = 90,
                    RepeatCount = 1,
                    Samples = new[]
                    {
                        new HitSampleInfo(HitSampleInfo.HIT_NORMAL, HitSampleInfo.BANK_DRUM, volume: 45),
                        new HitSampleInfo(HitSampleInfo.HIT_WHISTLE, volume: 35),
                    },
                };
                foreach (int volume in new[] { 30, 40, 50 })
                    slider.NodeSamples.Add(new[] { new HitSampleInfo(HitSampleInfo.HIT_FINISH, volume: volume) });

                SticksHitObject[] notes =
                {
                    new SticksFlick
                    {
                        StartTime = 500,
                        Samples = new[] { new HitSampleInfo(HitSampleInfo.HIT_NORMAL, HitSampleInfo.BANK_SOFT, "3", 25, useBeatmapSamples: true) },
                    },
                    new SticksClick { StartTime = 1000, Samples = new[] { new HitSampleInfo(HitSampleInfo.HIT_CLAP, volume: 55) } },
                    slider,
                };
                foreach (var note in notes)
                    beatmap.HitObjects.Add(source == MapSource.Native ? note : SticksAuthoredBeatmapCodec.CreateLegacyProxy(note));
                return beatmap;
            }

            beatmap.BeatmapInfo.Ruleset = new OsuRuleset().RulesetInfo;
            return beatmap;
        }

        private SticksRulesetConfigManager config => (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(new SticksRuleset())!;

        [TestCase(MapSource.Standard)]
        [TestCase(MapSource.Native)]
        [TestCase(MapSource.SavedSticks)]
        public void TestMapperVolumesAreHeardByDefault(MapSource map)
        {
            play(map, SticksBeatmapScope.Off, SticksBeatmapScope.Off);
            AddAssert("notes ask for the mapper's volumes", () => playedSamples.Select(s => s.Volume).Distinct().Count(), () => Is.GreaterThan(1));
            AddAssert("sounds are set to the mapper's volumes", () => channelVolumes.Count, () => Is.GreaterThan(1));
            if (map != MapSource.Standard)
                AddAssert("slider whistle preserved", () => loopNames, () => Does.Contain("sliderwhistle"));
        }

        [TestCase(MapSource.Standard)]
        [TestCase(MapSource.Native)]
        [TestCase(MapSource.SavedSticks)]
        public void TestBothOverrides(MapSource map)
        {
            play(map, SticksBeatmapScope.Both, SticksBeatmapScope.Both);
            AddAssert("every note asks for full volume", () => playedSamples.Select(s => s.Volume), () => Has.All.EqualTo(100));
            AddAssert("only default hits and ticks", () => playedSamples.All(s => s is HitSampleInfo
            {
                Name: HitSampleInfo.HIT_NORMAL or "slidertick",
                Bank: HitSampleInfo.BANK_NORMAL,
                Suffix: null,
                UseBeatmapSamples: false,
            }));
            if (map != MapSource.Standard)
            {
                AddAssert("slider ticks preserved", () => playedSamples.Any(s => s is HitSampleInfo { Name: "slidertick" }));
                AddAssert("only the default slider loop", () => loopNames, () => Is.EquivalentTo(new[] { "sliderslide" }));
                AddAssert("authored samples intact", () => Player.GameplayState.Beatmap.HitObjects.OfType<SticksSlider>().Single()
                    .Samples.Any(s => s.Name == HitSampleInfo.HIT_WHISTLE && s.Volume == 35));
            }

            AddAssert("every sound is set to full volume", () => channelVolumes, () => Has.All.EqualTo(1.0));
        }

        [TestCase(MapSource.Standard, SticksBeatmapScope.Converted, SticksBeatmapScope.Native)]
        [TestCase(MapSource.Native, SticksBeatmapScope.Native, SticksBeatmapScope.Converted)]
        [TestCase(MapSource.SavedSticks, SticksBeatmapScope.Native, SticksBeatmapScope.Converted)]
        public void TestDefaultSoundsKeepMapperVolumes(MapSource map, SticksBeatmapScope sounds, SticksBeatmapScope volume)
        {
            play(map, sounds, volume);
            AddAssert("default sounds without beatmap samples", () => playedSamples.All(s => s is HitSampleInfo
            {
                Name: HitSampleInfo.HIT_NORMAL or "slidertick",
                Bank: HitSampleInfo.BANK_NORMAL,
                Suffix: null,
                UseBeatmapSamples: false,
            }));
            AddAssert("channel volume changes with the map", () => channelVolumes.Count, () => Is.GreaterThan(1));
            if (map == MapSource.Standard)
            {
                AddAssert("source timing point and note volumes retained", () => playedSamples.Select(s => s.Volume),
                    () => Is.SupersetOf(new[] { 30, 55, 20, 45 }));
            }
            else
            {
                // The legacy proxy stores one set of samples for the entire slider.
                int[] expected = map == MapSource.Native ? new[] { 25, 55, 30, 40, 50, 45 } : new[] { 25, 55, 45 };
                AddAssert("click and slider volumes retained", () => playedSamples.Select(s => s.Volume).Distinct(),
                    () => Is.EquivalentTo(expected));
                AddAssert("default loop retains slide volume", () => loopVolumes, () => Is.EquivalentTo(new[] { 45 }));
                AddAssert("whistle removed", () => loopNames, () => Is.EquivalentTo(new[] { "sliderslide" }));
            }
        }

        [TestCase(MapSource.Standard, SticksBeatmapScope.Native, SticksBeatmapScope.Converted)]
        [TestCase(MapSource.Native, SticksBeatmapScope.Converted, SticksBeatmapScope.Native)]
        [TestCase(MapSource.SavedSticks, SticksBeatmapScope.Converted, SticksBeatmapScope.Native)]
        public void TestFullVolumeKeepsMapperSounds(MapSource map, SticksBeatmapScope sounds, SticksBeatmapScope volume)
        {
            play(map, sounds, volume);
            AddAssert("clap preserved", () => playedSamples.OfType<HitSampleInfo>().Any(s => s.Name == HitSampleInfo.HIT_CLAP));
            AddAssert("all mapper sounds use full volume", () => playedSamples.Select(s => s.Volume), () => Has.All.EqualTo(100));
            AddAssert("all channels at full volume", () => channelVolumes, () => Has.All.EqualTo(1.0));
            if (map != MapSource.Standard)
            {
                AddAssert("both slider loops preserved", () => loopNames, () => Is.EquivalentTo(new[] { "sliderslide", "sliderwhistle" }));
                AddAssert("both slider loops at full volume", () => loopVolumes, () => Is.EquivalentTo(new[] { 100 }));
            }
            if (map == MapSource.Native)
            {
                AddAssert("custom bank, suffix and sample lookup preserved", () => playedSamples.OfType<HitSampleInfo>()
                    .Any(s => s.Bank == HitSampleInfo.BANK_SOFT && s.Suffix == "3" && s.UseBeatmapSamples));
                AddAssert("slider node sound preserved", () => playedSamples.OfType<HitSampleInfo>().Any(s => s.Name == HitSampleInfo.HIT_FINISH));
                AddAssert("authored repeat volume unchanged", () => Player.GameplayState.Beatmap.HitObjects.OfType<SticksSlider>().Single()
                    .NodeSamples[1].Single().Volume == 40);
            }
            if (map == MapSource.SavedSticks)
                AddAssert("saved slider whistle preserved", () => playedSamples.OfType<HitSampleInfo>().Any(s => s.Name == HitSampleInfo.HIT_WHISTLE));
        }

        private void play(MapSource map, SticksBeatmapScope sounds, SticksBeatmapScope volume)
        {
            CreateTest(() => AddStep($"ignore sounds on {sounds}, volume on {volume}", () =>
            {
                source = map;
                config.SetValue(SticksRulesetSetting.IgnoreBeatmapHitsounds, sounds);
                config.SetValue(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume, volume);
            }));

            AddUntilStep("map played through", () => Player.GameplayState.HasPassed);
            AddAssert("sounds were played", () => playedSamples, () => Is.Not.Empty);
            AddAssert("loaded sample channels observed", () => channelVolumes, () => Is.Not.Empty);
            AddStep("restore defaults", () =>
            {
                config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsounds).SetDefault();
                config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume).SetDefault();
            });
        }

        protected override void Update()
        {
            base.Update();

            if (Player?.DrawableRuleset == null)
                return;

            // The volume each loaded hit sound is set to, whether or not a judgement has triggered it yet.
            foreach (PoolableSkinnableSample sample in Player.DrawableRuleset.ChildrenOfType<PoolableSkinnableSample>())
                channelVolumes.Add(Math.Round(sample.Volume.Value, 4));

            foreach (var sound in Player.DrawableRuleset.ChildrenOfType<PausableSkinnableSound>().Where(s => s.Looping))
            {
                foreach (var sample in sound.Samples.OfType<HitSampleInfo>())
                {
                    loopNames.Add(sample.Name);
                    loopVolumes.Add(sample.Volume);
                }
            }
        }
    }
}
