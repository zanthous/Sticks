#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Sticks.Edit;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Screens.Edit.Compose.Components.Timeline;
using osu.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace osu.Game.Rulesets.Sticks.Tests
{
    public partial class SticksTimelineClickHoldTest : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new SticksRuleset();

        [SetUpSteps]
        public override void SetUpSteps()
        {
            base.SetUpSteps();
            AddStep("clear and pause editor", () =>
            {
                EditorClock.Stop();
                EditorBeatmap.Clear();
                EditorBeatmap.ControlPointInfo.Clear();
                EditorBeatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
                EditorClock.Seek(2250);
                add(new SticksClickHold { StartTime = 2000, Duration = 1000, Side = StickSide.Left });
                add(new SticksClickHold { StartTime = 2000, Duration = 750, Side = StickSide.Right });
                add(new SticksFlick { StartTime = 2250, Side = StickSide.Right });
            });
            AddUntilStep("both tracks appear", () => this.ChildrenOfType<SticksTimelineClickHold>().Count() == 2);
        }

        [Test]
        public void TestOverlappingHoldsAndFlick()
        {
            AddStep("check separated visuals and hit areas", () =>
            {
                var left = track(StickSide.Left);
                var right = track(StickSide.Right);
                var note = flick();
                Assert.That(left.SelectionQuad.AABBFloat.Bottom, Is.LessThan(right.SelectionQuad.AABBFloat.Top));
                Assert.That(right.SelectionQuad.AABBFloat.Bottom, Is.LessThan(note.SelectionQuad.AABBFloat.Top));
                Assert.That(left.ReceivePositionalInputAt(note.SelectionQuad.Centre), Is.False);
                Assert.That(right.ReceivePositionalInputAt(note.SelectionQuad.Centre), Is.False);
                Assert.That(sample(left).IsPresent || sample(right).IsPresent, Is.False);
                checkEndpoints(left);
                checkEndpoints(right);
            });
            AddStep("click the flick through both holds", () => click(flick()));
            AddUntilStep("only flick selected", () => selected(flick()));
            AddStep("select upper track", () => click(track(StickSide.Left)));
            AddUntilStep("only left selected", () => selected(track(StickSide.Left)) && sample(track(StickSide.Left)).IsPresent);
            AddAssert("sample appears below notes", () => sample(track(StickSide.Left)).ScreenSpaceDrawQuad.AABBFloat.Top
                                                        > flick().SelectionQuad.AABBFloat.Bottom);
            AddStep("select lower track", () => click(track(StickSide.Right)));
            AddUntilStep("only right selected", () => selected(track(StickSide.Right)) && !sample(track(StickSide.Left)).IsPresent);
            AddStep("add left to selection", () => EditorBeatmap.SelectedHitObjects.Add(hold(StickSide.Left)));
            AddUntilStep("paired hitsound buttons split around the start", () =>
                sample(track(StickSide.Left)).ScreenSpaceDrawQuad.AABBFloat.Right < sample(track(StickSide.Right)).ScreenSpaceDrawQuad.AABBFloat.Left);
        }

        [Test]
        public void TestNativeDragAndUndo()
        {
            Vector2 start = default;
            Vector2 delta = default;
            AddStep("grab upper tail", () =>
            {
                var left = track(StickSide.Left);
                start = handle(left).ScreenSpaceDrawQuad.Centre;
                var bounds = left.SelectionQuad.AABBFloat;
                // Stop just short of one beat to exercise snapping.
                delta = new Vector2((bounds.Width - bounds.Height) * 0.49f, 0);
                InputManager.MoveMouseTo(start);
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("stretch hold", () => InputManager.MoveMouseTo(start + delta));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("only left duration increased by one beat", () => hold(StickSide.Left).Duration == 1500 && hold(StickSide.Right).Duration == 750);
            AddStep("check resized endpoints", () => checkEndpoints(track(StickSide.Left)));
            AddStep("undo resize", () => Editor.Undo());
            AddUntilStep("original duration restored", () => hold(StickSide.Left).Duration == 1000);

            AddStep("grab upper body", () =>
            {
                start = track(StickSide.Left).SelectionQuad.Centre;
                InputManager.MoveMouseTo(start);
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("move hold", () => InputManager.MoveMouseTo(start + delta));
            AddStep("release body", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("only left start moved one beat", () => hold(StickSide.Left).StartTime == 2500 && hold(StickSide.Right).StartTime == 2000);
            AddAssert("duration unchanged", () => hold(StickSide.Left).Duration == 1000);
        }

        [Test]
        public void TestChordAtStart()
        {
            AddStep("add both sticks at the same time as the holds", () =>
            {
                add(new SticksFlick { StartTime = 2000, Side = StickSide.Left });
                add(new SticksFlick { StartTime = 2000, Side = StickSide.Right });
                EditorBeatmap.SelectedHitObjects.Add(hold(StickSide.Left));
                EditorBeatmap.SelectedHitObjects.Add(hold(StickSide.Right));
            });
            AddUntilStep("both sample buttons visible", () => sample(track(StickSide.Left)).IsPresent && sample(track(StickSide.Right)).IsPresent);
            AddStep("tracks, notes and sample buttons have space", () =>
            {
                var left = track(StickSide.Left);
                var right = track(StickSide.Right);
                var strip = this.ChildrenOfType<Timeline>().Single().ScreenSpaceDrawQuad.AABBFloat;
                var notes = this.ChildrenOfType<TimelineHitObjectBlueprint>().Where(b => b.Item is SticksFlick && b.Item.StartTime == 2000).ToArray();
                Assert.That(notes.Length, Is.EqualTo(2));
                Assert.That(notes[0].Y, Is.Not.EqualTo(notes[1].Y));
                Assert.That(left.SelectionQuad.AABBFloat.Top, Is.GreaterThanOrEqualTo(strip.Top));
                Assert.That(notes.Min(b => b.SelectionQuad.AABBFloat.Top), Is.GreaterThanOrEqualTo(right.SelectionQuad.AABBFloat.Bottom - 0.01f));
                Assert.That(sample(left).ScreenSpaceDrawQuad.AABBFloat.Right, Is.LessThan(sample(notes[0]).ScreenSpaceDrawQuad.AABBFloat.Left));
                Assert.That(sample(right).ScreenSpaceDrawQuad.AABBFloat.Left, Is.GreaterThan(sample(notes[0]).ScreenSpaceDrawQuad.AABBFloat.Right));
                Assert.That(sample(right).ScreenSpaceDrawQuad.AABBFloat.Bottom, Is.LessThanOrEqualTo(strip.Bottom));
            });
        }

        [Test]
        public void TestChangeHandZoomAndSeek()
        {
            float width = 0;
            AddStep("zoom in", () =>
            {
                width = track(StickSide.Left).DrawWidth;
                this.ChildrenOfType<Timeline>().Single().AdjustZoomRelatively(1);
            });
            AddUntilStep("hold grows", () => track(StickSide.Left).DrawWidth > width);
            AddStep("check alignment during zoom", () => checkEndpoints(track(StickSide.Left)));
            AddStep("change remaining hold to right", () =>
            {
                EditorBeatmap.Remove(hold(StickSide.Right));
                var remaining = hold(StickSide.Left);
                remaining.Side = StickSide.Right;
                EditorBeatmap.Update(remaining);
            });
            AddUntilStep("right label and lower row", () => track(StickSide.Right).Y > -25 &&
                track(StickSide.Right).ChildrenOfType<OsuSpriteText>().Any(t => t.IsPresent && t.Text.ToString() == "R"));
            AddStep("seek away", () => EditorClock.Seek(20000));
            AddWaitStep("retire old drawables", 5);
            AddStep("seek back", () => EditorClock.Seek(2250));
            AddUntilStep("one track after seek", () => this.ChildrenOfType<SticksTimelineClickHold>().Count() == 1);
            AddStep("check restored alignment", () => checkEndpoints(track(StickSide.Right)));
            AddStep("remove last hold", () => EditorBeatmap.Remove(hold(StickSide.Right)));
            AddUntilStep("ordinary note back in original row", () => flick().Y == 0 && flick().Height == 32);
        }

        private void add(SticksHitObject hit)
        {
            hit.EnsureLegacyEditorMarker();
            EditorBeatmap.Add(hit);
        }

        private void click(TimelineHitObjectBlueprint blueprint)
        {
            InputManager.MoveMouseTo(blueprint.SelectionQuad.Centre);
            InputManager.Click(MouseButton.Left);
        }

        private bool selected(TimelineHitObjectBlueprint blueprint) => EditorBeatmap.SelectedHitObjects.SingleOrDefault() == blueprint.Item;

        private SticksClickHold hold(StickSide side) => EditorBeatmap.HitObjects.OfType<SticksClickHold>().Single(h => h.Side == side);

        private TimelineHitObjectBlueprint track(StickSide side) =>
            this.ChildrenOfType<TimelineHitObjectBlueprint>().Single(b => b.Item == hold(side));

        private TimelineHitObjectBlueprint flick() =>
            this.ChildrenOfType<TimelineHitObjectBlueprint>().Single(b => b.Item is SticksFlick);

        private static TimelineHitObjectBlueprint.DragArea handle(TimelineHitObjectBlueprint blueprint) =>
            blueprint.ChildrenOfType<TimelineHitObjectBlueprint.DragArea>().Single();

        private static SamplePointPiece sample(TimelineHitObjectBlueprint blueprint) => blueprint.ChildrenOfType<SamplePointPiece>().Single();

        private static void checkEndpoints(TimelineHitObjectBlueprint blueprint)
        {
            var quad = blueprint.SelectionQuad.AABBFloat;
            var start = blueprint.ToScreenSpace(new Vector2(0, blueprint.DrawHeight / 2));
            var end = blueprint.ToScreenSpace(new Vector2(blueprint.DrawWidth, blueprint.DrawHeight / 2));
            var caps = blueprint.ChildrenOfType<SticksTimelineClickHold>().Single().ChildrenOfType<Circle>()
                                .Select(c => c.ScreenSpaceDrawQuad.Centre).OrderBy(c => c.X).ToArray();
            Assert.That(caps.Length, Is.EqualTo(2));
            Assert.That((caps[0] - start).Length, Is.LessThan(0.5f));
            Assert.That((caps[1] - end).Length, Is.LessThan(0.5f));
            Assert.That(quad.Left + quad.Height / 2, Is.EqualTo(start.X).Within(0.5f));
            Assert.That(quad.Right - quad.Height / 2, Is.EqualTo(end.X).Within(0.5f));
            Assert.That((handle(blueprint).ScreenSpaceDrawQuad.Centre - end).Length, Is.LessThan(0.5f));
        }
    }
}
