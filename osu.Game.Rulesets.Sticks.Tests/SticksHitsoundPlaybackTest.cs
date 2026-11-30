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
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Skinning;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    /// <summary>
    /// Plays a converted osu! map in a real player and records the volume of every sound it plays, so the
    /// "Disable beatmap hitsounds" setting is checked where it is heard, not only where notes are converted.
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

        private readonly List<int> playedVolumes = new List<int>();
        private readonly SortedSet<double> channelVolumes = new SortedSet<double>();

        protected override bool HasCustomSteps => true;

        protected override bool Autoplay => true;

        protected override Ruleset CreatePlayerRuleset() => new SticksRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(source_map));
            using var reader = new LineBufferedReader(stream);
            Beatmap beatmap = new LegacyBeatmapDecoder { ApplyOffsets = false }.Decode(reader);
            beatmap.BeatmapInfo.Ruleset = new OsuRuleset().RulesetInfo;
            return beatmap;
        }

        private SticksRulesetConfigManager config => (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(new SticksRuleset())!;

        [Test]
        public void TestMapperVolumesAreHeardByDefault()
        {
            play(disableBeatmapHitsounds: false);
            AddAssert("notes ask for the mapper's volumes", () => playedVolumes.Distinct().Count(), () => Is.GreaterThan(1));
            AddAssert("sounds are set to the mapper's volumes", () => channelVolumes.Count, () => Is.GreaterThan(1));
        }

        [Test]
        public void TestEverySoundPlaysAtFullVolumeWhenDisabled()
        {
            play(disableBeatmapHitsounds: true);
            AddAssert("every note asks for full volume", () => playedVolumes, () => Has.All.EqualTo(100));
            AddAssert("every sound is set to full volume", () => channelVolumes, () => Has.All.EqualTo(1.0));
        }

        private void play(bool disableBeatmapHitsounds)
        {
            CreateTest(() => AddStep($"disable beatmap hitsounds: {disableBeatmapHitsounds}", () =>
            {
                config.SetValue(SticksRulesetSetting.DisableBeatmapHitsounds, disableBeatmapHitsounds);
                playedVolumes.Clear();
                channelVolumes.Clear();
            }));

            AddStep("record every sound played", () => Player.GameplayState.LastPlayedSamples.BindValueChanged(samples =>
            {
                if (samples.NewValue == null)
                    return;

                playedVolumes.AddRange(samples.NewValue.Select(sample => sample.Volume));
            }));
            AddUntilStep("map played through", () => Player.GameplayState.HasPassed);
            AddAssert("sounds were played", () => playedVolumes, () => Is.Not.Empty);
            AddStep("restore default", () => config.GetBindable<bool>(SticksRulesetSetting.DisableBeatmapHitsounds).SetDefault());
        }

        protected override void Update()
        {
            base.Update();

            if (Player?.DrawableRuleset == null)
                return;

            // The volume each loaded hit sound is set to, whether or not a judgement has triggered it yet.
            foreach (PoolableSkinnableSample sample in Player.DrawableRuleset.ChildrenOfType<PoolableSkinnableSample>())
                channelVolumes.Add(Math.Round(sample.Volume.Value, 4));
        }
    }
}
