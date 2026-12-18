using System;
using osu.Framework.Allocation;
using osu.Game.Rulesets.Sticks.UI;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    public partial class DrawableSticksHoldTail : DrawableSticksHitObject, ISticksApproachRateAdjustable
    {
        private SticksPlayfield playfield = null!;

        public new SticksHoldTail HitObject => (SticksHoldTail)base.HitObject;

        internal bool IsClickTail => ParentHitObject is DrawableSticksClick;

        public override bool HandlePositionalInput => false;

        public DrawableSticksHoldTail()
            : this(null!)
        {
        }

        public DrawableSticksHoldTail(SticksHoldTail hitObject)
            : base(hitObject)
        {
            Alpha = 0;
            AlwaysPresent = true;
        }

        [BackgroundDependencyLoader]
        private void load(SticksPlayfield sticksPlayfield) => playfield = sticksPlayfield;

        protected override double InitialLifetimeOffset => HitObject.PreemptDuration;

        void ISticksApproachRateAdjustable.RefreshApproachTransforms()
        {
            if (Judged)
                return;

            LifetimeStart = HitObject.StartTime - InitialLifetimeOffset;
            UpdateState(State.Value, true);
        }

        protected override void CheckForResult(bool userTriggered, double timeOffset)
        {
            if (Judged || Time.Current < HitObject.StartTime)
                return;

            if (ParentHitObject is DrawableSticksClick click)
            {
                if (click.Holding) ApplyMaxResult();
                else ApplyMinResult();
                return;
            }

            if (ParentHitObject is not ISticksTrackingSource { TrackingAuthorised: true })
            {
                ApplyMinResult();
                return;
            }

            StickSide inputSide = ((ISticksTrackingSource)ParentHitObject).TrackingSide;
            Vector2 stick = playfield.StickVector(inputSide);
            float actualAngle = SticksHitObject.NormaliseAngle(MathF.Atan2(stick.Y, stick.X) * 180 / MathF.PI);
            float angleError = Math.Abs(SticksHitObject.DeltaAngle(actualAngle, HitObject.Angle));

            if (playfield.IsStickBeyondRechargeBoundary(inputSide) && angleError <= HitObject.LenientHalfAngle)
                ApplyMaxResult();
            else
                ApplyMinResult();
        }
    }
}
