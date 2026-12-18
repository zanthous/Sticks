using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.UI;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    public partial class DrawableSticksClick : DrawableSticksHitObject, ISticksApproachRateAdjustable
    {
        internal readonly SticksClickHalo Halo;
        private SticksPlayfield playfield = null!;
        private HitResult? pendingResult;
        private readonly Container nestedContainer;
        private DrawableSticksTimingWeight timingWeight = null!;
        internal DrawableSticksClick HoldHead { get; private set; }
        private StickSide? pressedSide;

        public new SticksClick HitObject => (SticksClick)base.HitObject;

        public override bool HandlePositionalInput => false;
        public override bool DisplayResult => HitObject is not SticksClickHold;

        internal bool HeadJudged => HoldHead?.Judged ?? Judged;
        internal bool Holding => playfield.RelaxMode || (HoldHead?.Result?.IsHit == true
            && playfield.IsClickPressed(pressedSide ?? HitObject.Side));

        public DrawableSticksClick(SticksClick hitObject)
            : base(hitObject)
        {
            Size = new Vector2(SticksPlayfield.SIZE);
            AddInternal(nestedContainer = new Container());
            AddInternal(Halo = new SticksClickHalo
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            });
        }

        [BackgroundDependencyLoader]
        private void load(SticksPlayfield sticksPlayfield) => playfield = sticksPlayfield;

        protected override void Update()
        {
            base.Update();
            if (HitObject is SticksClickHold)
                return;

            // Input is collected by the parent before our frame clock updates. Judge here so
            // timing offsets, result transforms and replay seeks use this frame's timestamp.
            if (pendingResult is HitResult pending)
            {
                pendingResult = null;
                if (!Judged)
                    applyClickResult(pending);
            }
            if (!Judged && playfield.RelaxMode && Time.Current >= HitObject.StartTime)
                applyClickResult(HitResult.Great);
        }

        internal bool HasPendingResult => HoldHead?.HasPendingResult ?? pendingResult.HasValue;

        internal bool TryHit(double time, StickSide? inputSide = null)
        {
            if (HoldHead != null)
            {
                if (!HoldHead.TryHit(time)) return false;
                pressedSide = inputSide ?? HitObject.Side;
                return true;
            }

            if (Judged || pendingResult.HasValue || HitObject.HitWindows == null)
                return false;

            HitResult result = HitObject.HitWindows.ResultFor(time - HitObject.StartTime);
            if (!result.IsHit())
                return false;

            pendingResult = result;
            return true;
        }

        protected override void CheckForResult(bool userTriggered, double timeOffset)
        {
            if (HitObject is SticksClickHold)
            {
                if (timeOffset < 0 || Judged) return;
                // A short hold can finish inside the late window of its head.
                if (!HoldHead.Judged)
                    HoldHead.applyClickResult(HitResult.Miss);
                ApplyMaxResult();
                return;
            }

            if (!Judged && HitObject.HitWindows != null && !HitObject.HitWindows.CanBeHit(timeOffset))
                applyClickResult(HitResult.Miss);
        }

        private void applyClickResult(HitResult result)
        {
            ApplyResult(result);
            timingWeight.ApplyTimingResult(result);
        }

        public override void PlaySamples()
        {
            // On a hold, the head and tail each own their samples.
            if (HitObject is not SticksClickHold)
                base.PlaySamples();
        }

        protected override DrawableHitObject CreateNestedHitObject(HitObject hitObject) => hitObject switch
        {
            SticksClick.TimingWeight weight => new DrawableSticksTimingWeight(weight),
            SticksClick head => new DrawableSticksClick(head) { Alpha = 0, AlwaysPresent = true },
            SticksHoldTick tick => new DrawableSticksHoldTick(tick),
            SticksHoldTail tail => new DrawableSticksHoldTail(tail),
            _ => base.CreateNestedHitObject(hitObject),
        };

        protected override void AddNestedHitObject(DrawableHitObject hitObject)
        {
            base.AddNestedHitObject(hitObject);
            nestedContainer.Add(hitObject);
            if (hitObject is DrawableSticksTimingWeight weight)
                timingWeight = weight;
            if (hitObject is DrawableSticksClick head)
                HoldHead = head;
        }

        protected override void ClearNestedHitObjects()
        {
            base.ClearNestedHitObjects();
            nestedContainer.Clear(false);
            timingWeight = null!;
            HoldHead = null!;
            pressedSide = null;
            pendingResult = null;
        }

        protected override double InitialLifetimeOffset => HitObject.ApproachDuration;

        public override void OnKilled()
        {
            Halo.DetachFromPlayfield();
            base.OnKilled();
        }

        protected override void OnFree()
        {
            Halo?.DetachFromPlayfield();
            base.OnFree();
        }

        void ISticksApproachRateAdjustable.RefreshApproachTransforms()
        {
            if (Judged)
                return;
            LifetimeStart = HitObject.StartTime - InitialLifetimeOffset;
            UpdateState(State.Value, true);
        }

        protected override void UpdateInitialTransforms() => this.Show();

        protected override void UpdateHitStateTransforms(ArmedState state)
        {
            if (state == ArmedState.Hit)
                this.FadeOut(140).Expire();
            else if (state == ArmedState.Miss)
                this.FadeColour(Color4.Gray, 100).FadeOut(240).Expire();
        }
    }
}
