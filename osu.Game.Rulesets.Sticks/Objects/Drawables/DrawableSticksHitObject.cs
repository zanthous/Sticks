using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Configuration;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>
    /// Selects playback samples without changing authored samples, slider nodes or the
    /// custom sample filenames that store Sticks objects in the editor.
    /// </summary>
    public abstract partial class DrawableSticksHitObject : DrawableHitObject<SticksHitObject>
    {
        [Resolved(CanBeNull = true)]
        private SticksRulesetConfigManager config { get; set; }

        [Resolved(CanBeNull = true)]
        private IBeatmap beatmap { get; set; }

        protected DrawableSticksHitObject(SticksHitObject hitObject)
            : base(hitObject)
        {
        }

        public override IEnumerable<HitSampleInfo> GetSamples()
        {
            IEnumerable<HitSampleInfo> samples;
            if (ParentHitObject != null)
                samples = base.GetSamples();
            else if (HitObject is SticksSlider slider && slider.NodeSamples.Count > 0 && slider.NodeSamples[0].Count > 0)
                samples = SticksHitObject.CreatePlayableSamples(slider.NodeSamples[0]);
            else
                samples = HitObject.CreatePlayableSamples();

            // Timed slider segment boundaries also use SticksSliderTick, but play a node hit.
            string name = HitObject.Samples is [{ Name: "slidertick" }] ? "slidertick" : HitSampleInfo.HIT_NORMAL;
            return playbackSamples(samples, name);
        }

        protected ISampleInfo[] GetSlidingSamples()
        {
            var samples = HitObject.CreatePlayableSlidingSamples();
            if (samples.Count == 0)
                samples.Add(HitObject.CreateHitSampleInfo("sliderslide"));

            return playbackSamples(samples, "sliderslide").Cast<ISampleInfo>().ToArray();
        }

        private IEnumerable<HitSampleInfo> playbackSamples(IEnumerable<HitSampleInfo> samples, string defaultName)
        {
            if (config == null)
                return samples;

            bool converted = beatmap is SticksConvertedBeatmap;
            bool ignoreVolume = config.AppliesTo(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume, converted);
            if (!config.AppliesTo(SticksRulesetSetting.IgnoreBeatmapHitsounds, converted))
                return ignoreVolume ? samples.Select(sample => sample.With(newVolume: 100)) : samples;

            // Combining additions into one sound uses the normal sample's volume,
            // or the first addition for nodes with no normal sample.
            int volume = 100;
            if (!ignoreVolume)
            {
                var source = samples.FirstOrDefault(s => s.Name == defaultName) ?? samples.FirstOrDefault();
                volume = source?.Volume ?? 100;
            }

            return new[] { new HitSampleInfo(defaultName, volume: volume) };
        }
    }
}
