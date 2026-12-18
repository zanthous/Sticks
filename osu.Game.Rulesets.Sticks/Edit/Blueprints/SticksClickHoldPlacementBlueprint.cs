#nullable enable

using osu.Framework.Allocation;
using osu.Framework.Input.Events;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Screens.Edit;
using osuTK.Input;

namespace osu.Game.Rulesets.Sticks.Edit.Blueprints
{
    public partial class SticksClickHoldPlacementBlueprint : SticksPlacementBlueprint<SticksClickHold>
    {
        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        private SticksSliderPlacementGesture? gesture;

        public SticksClickHoldPlacementBlueprint() : base(new SticksClickHold())
        {
        }

        protected override bool IsValidForPlacement => base.IsValidForPlacement
            && (PlacementActive == PlacementState.Waiting || gesture?.CanCommit == true);

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button == MouseButton.Left && PlacementActive == PlacementState.Waiting && HasValidPosition)
            {
                BeginPlacement(true);
                gesture = new SticksSliderPlacementGesture(HitObject.Angle, HitObject.StartTime, editorClock.CurrentTimeAccurate);
                return true;
            }

            if (e.Button == MouseButton.Left && PlacementActive == PlacementState.Active)
            {
                finishIfReady();
                return true;
            }

            return base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            if (e.Button == MouseButton.Left && PlacementActive == PlacementState.Active)
                finishIfReady();
            base.OnMouseUp(e);
        }

        protected override void TimeUpdated(double time)
        {
            if (gesture == null || PlacementActive != PlacementState.Active) return;
            gesture.UpdateTime(editorClock.CurrentTimeAccurate);
            HitObject.Duration = gesture.Duration;
        }

        private void finishIfReady()
        {
            TimeUpdated(editorClock.CurrentTimeAccurate);
            if (gesture?.CanCommit == true)
                EndPlacement(true);
        }
    }
}
