using System;
using System.Linq;
using System.Threading;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects.Types;
using osu.Game.Rulesets.Sticks.Scoring;

namespace osu.Game.Rulesets.Sticks.Objects
{
    /// <summary>A button sustain. Keep IHasDuration off ordinary clicks so old editor carriers stay circles.</summary>
    public class SticksClickHold : SticksClick, IHasDuration
    {
        private double duration;
        private ControlPointInfo controlPoints = null!;
        private double tickRate;

        public double Duration
        {
            get => duration;
            set
            {
                duration = value;
                RefreshLegacyEditorMarker();
            }
        }

        public double EndTime => StartTime + Duration;

        public override Judgement CreateJudgement() => new SticksIgnoreJudgement();

        protected override void ApplyDefaultsToSelf(ControlPointInfo controlPointInfo, IBeatmapDifficultyInfo difficulty)
        {
            base.ApplyDefaultsToSelf(controlPointInfo, difficulty);
            controlPoints = controlPointInfo;
            tickRate = Math.Max(1, difficulty.SliderTickRate);
        }

        protected override void CreateNestedHitObjects(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The nested click owns both halves of the timing grade at the start.
            // The duration parent has no timing weight or scored result of its own.
            var samples = CreatePlayableSamples();
            AddNested(new SticksClick { StartTime = StartTime, Side = Side, Angle = Angle, Samples = samples });
            var tickSample = samples.FirstOrDefault(s => s.Name == HitSampleInfo.HIT_NORMAL)?.With("slidertick")
                             ?? new HitSampleInfo("slidertick");
            foreach (double time in SticksTickGenerator.Generate(controlPoints, StartTime, EndTime, tickRate, cancellationToken))
            {
                AddNested(new SticksHoldTick
                {
                    StartTime = time, HoldStartTime = StartTime, Side = Side, Samples = new[] { tickSample },
                });
            }

            AddNested(new SticksHoldTail
            {
                StartTime = EndTime, HoldStartTime = StartTime, Side = Side, Samples = CreatePlayableSamples(),
            });
        }
    }
}
