using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Input;
using osu.Framework.Testing;
using osu.Framework.Testing.Input;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Tests.Visual;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [HeadlessTest]
    public partial class SticksClickGameplayTest : OsuTestScene
    {
        private ManualClock manual = null!;
        private FramedClock clock = null!;
        private ManualInputManager controller = null!;
        private DrawableSticksRuleset drawable = null!;
        private SticksReplayInputProvider input = null!;
        private SticksPlayfield playfield => (SticksPlayfield)drawable.Playfield;
        private DrawableSticksClick left => drawable.ChildrenOfType<DrawableSticksClick>().First(c => c.HitObject.Side == StickSide.Left);
        private DrawableSticksClick right => drawable.ChildrenOfType<DrawableSticksClick>().First(c => c.HitObject.Side == StickSide.Right);
        private SticksRimLight leftLight => playfield.ChildrenOfType<SticksRimLight>().Single(l => l.Side == StickSide.Left);
        private SticksRimLight rightLight => playfield.ChildrenOfType<SticksRimLight>().Single(l => l.Side == StickSide.Right);

        private void createClickPair(bool strum, double leftDuration = 0, double rightDuration = 0)
        {
            AddStep("create click pair", () =>
            {
                Clear();
                var ruleset = new SticksRuleset();
                var beatmap = new Beatmap<SticksHitObject>
                {
                    BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, new BeatmapDifficulty()),
                };
                if (leftDuration > 0 || rightDuration > 0)
                    beatmap.ControlPointInfo.Add(0, new osu.Game.Beatmaps.ControlPoints.TimingControlPoint { BeatLength = 500 });
                beatmap.HitObjects.Add(leftDuration > 0
                    ? new SticksClickHold { StartTime = 1000, Duration = leftDuration, Side = StickSide.Left }
                    : new SticksClick { StartTime = 1000, Side = StickSide.Left });
                beatmap.HitObjects.Add(rightDuration > 0
                    ? new SticksClickHold { StartTime = 1000, Duration = rightDuration, Side = StickSide.Right }
                    : new SticksClick { StartTime = 1000, Side = StickSide.Right });
                foreach (var hitObject in beatmap.HitObjects)
                    hitObject.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);
                manual = new ManualClock { CurrentTime = 500 };
                clock = new FramedClock(manual);
                clock.ProcessFrame();
                drawable = new DrawableSticksRuleset(ruleset, beatmap) { Clock = clock };
                input = (SticksReplayInputProvider)typeof(DrawableSticksRuleset)
                    .GetField("replayInputProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(drawable)!;
                input.Update(Vector2.Zero, Vector2.Zero);
                playfield.StrumMode = strum;
                Add(controller = new ManualInputManager { Child = drawable });
            });
            AddUntilStep("halos loaded", () => playfield.AllHitObjects.OfType<DrawableSticksClick>().Count() == 2 && left.IsLoaded && right.IsLoaded);
            AddWaitStep("observe neutral buttons", 2);
        }

        [Test]
        public void TestDisabledPhysicalButtonsIgnoreMisclicksWithoutFilteringReplays()
        {
            SticksRulesetConfigManager config = null!;
            createClickPair(false, 500, 500);
            AddStep("disable left shoulder and right stick click", () =>
            {
                config = (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(new SticksRuleset())!;
                config.SetValue(SticksRulesetSetting.ClickL1, false);
                config.SetValue(SticksRulesetSetting.ClickR3, false);
                input.Deactivate();
            });
            seek(1000);
            AddStep("press disabled inputs", () =>
            {
                controller.PressJoystickButton(JoystickButton.GamePadLeftShoulder);
                controller.PressJoystickButton(JoystickButton.GamePadRightStick);
            });
            AddWaitStep("observe misclicks", 2);
            AddAssert("no presses or rim lights", () => !left.HeadJudged && !right.HeadJudged && leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddStep("press enabled left stick", () => controller.PressJoystickButton(JoystickButton.GamePadLeftStick));
            AddUntilStep("left hold active", () => left.Holding && !right.HeadJudged && leftLight.Alpha == 1);
            AddStep("release only enabled left button", () => controller.ReleaseJoystickButton(JoystickButton.GamePadLeftStick));
            AddUntilStep("disabled shoulder cannot sustain", () => !left.Holding);
            AddStep("attach recorded right stick press", () => input.Update(Vector2.Zero, Vector2.Zero, rightStickButton: true));
            AddUntilStep("right replay hold active", () => right.Holding);
            AddStep("reset preferences", () =>
            {
                controller.ReleaseJoystickButton(JoystickButton.GamePadLeftShoulder);
                controller.ReleaseJoystickButton(JoystickButton.GamePadRightStick);
                config.SetValue(SticksRulesetSetting.ClickL1, true);
                config.SetValue(SticksRulesetSetting.ClickR3, true);
            });
        }

        [TestCase(SticksClickNoteStyle.WeightedHalo)]
        [TestCase(SticksClickNoteStyle.OriginalHalo)]
        [TestCase(SticksClickNoteStyle.OpenArc)]
        [TestCase(SticksClickNoteStyle.DottedArc)]
        public void TestHoldTracksEachButtonAndRewinds(SticksClickNoteStyle style)
        {
            createClickPair(false, 1000, 1000);
            AddStep("choose style", () => playfield.ClickNoteStyle = style);
            AddAssert("both hands route their hold art through background layers", () =>
                playfield.ClickHoldBodies.AliveChildren.Count == 2 && playfield.ClickHoldPresses.AliveChildren.Count == 2);
            seek(1000);
            AddStep("hit both", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true, rightTrigger: true));
            AddUntilStep("both press grades", () => left.HoldHead.Result.Type == HitResult.Great && right.HoldHead.Result.Type == HitResult.Great);
            AddAssert("no early parent results", () => !left.Judged && !right.Judged);
            AddAssert("one shared body", () => left.Halo.Sustain.Style == style && left.Halo.Sustain.Emphasis == null
                && left.Halo.Sustain.Colour == playfield.ClickColourFor(null) && left.Halo.Alpha == 1 && right.Halo.Alpha == 0);
            AddStep("let go right", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true));
            seek(1500);
            AddAssert("head locked and tail approaching", () => left.Halo.Sustain.HeadRadius == SticksPlayfield.GUIDE_RADIUS
                && left.Halo.Sustain.TailRadius < left.Halo.Sustain.HeadRadius);
            AddAssert("left tick only", () => left.ChildrenOfType<DrawableSticksHoldTick>().Single().Result.IsHit
                && !right.ChildrenOfType<DrawableSticksHoldTick>().Single().Result.IsHit);
            seek(2000);
            AddAssert("held through tail", () => left.AllJudged && right.AllJudged
                && left.ChildrenOfType<DrawableSticksHoldTail>().Single().Result.Type == HitResult.SliderTailHit
                && right.ChildrenOfType<DrawableSticksHoldTail>().Single().Result.Type == HitResult.IgnoreMiss);
            AddStep("release", () => input.Update(Vector2.Zero, Vector2.Zero));
            seek(500);
            AddUntilStep("heads, tails and input reset", () => !left.HeadJudged && !right.HeadJudged
                && !left.Judged && !right.Judged && !left.Holding && !right.Holding);
            AddAssert("rewind did not duplicate either hand", () =>
                playfield.ClickHoldBodies.Children.Count == 2 && playfield.ClickHoldPresses.Children.Count == 2);
        }

        [Test]
        public void TestRelaxHoldsThroughTheEndAndABriefTapDoesNotHideItsPartner()
        {
            createClickPair(false, 0, 500);
            AddStep("enable Relax", () => playfield.RelaxMode = true);
            AddUntilStep("right body still visible under shared press", () => right.Halo.Alpha == 1
                && right.Halo.Sustain.Emphasis == StickSide.Right && left.Halo.Ring.Emphasis == null);
            seek(1000);
            AddAssert("both presses resolve", () => left.IsHit && right.HoldHead.IsHit && right.Holding);
            seek(1500);
            AddAssert("tail earned without physical input", () => right.AllJudged
                && right.ChildrenOfType<DrawableSticksHoldTail>().Single().Result.Type == HitResult.SliderTailHit);
        }

        [Test]
        public void TestShortHoldAndLongHoldKeepSeparateTails()
        {
            createClickPair(true, 50, 900);
            seek(1000);
            AddStep("strum shoulders and right stick", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true, rightStickButton: true));
            AddUntilStep("only stick hit", () => !left.HeadJudged && right.HeadJudged);
            AddAssert("different tails visible", () => left.Halo.Sustain.Emphasis == StickSide.Left && right.Halo.Sustain.Emphasis == StickSide.Right
                && right.Halo.Alpha == 1);
            seek(1050);
            AddAssert("short head resolved", () => left.AllJudged && left.HoldHead.Result.Type == HitResult.Miss);
            AddAssert("right continues", () => right.Holding && !right.Judged);
        }

        [TestCase(false, SticksClickNoteStyle.WeightedHalo)]
        [TestCase(true, SticksClickNoteStyle.WeightedHalo)]
        [TestCase(false, SticksClickNoteStyle.OriginalHalo)]
        [TestCase(false, SticksClickNoteStyle.OpenArc)]
        [TestCase(false, SticksClickNoteStyle.DottedArc)]
        public void TestButtonsJudgeOnlyTheirOwnHand(bool strum, SticksClickNoteStyle style)
        {
            createClickPair(strum);
            AddStep("choose click style", () => playfield.ClickNoteStyle = style);
            AddUntilStep("style applied", () => left.Halo.Ring.Style == style && right.Halo.Ring.Style == style);
            AddAssert("one balanced double halo", () => left.Halo.Alpha == 1 && right.Halo.Alpha == 0
                && left.Halo.Ring.Emphasis == null && left.Halo.Ring.Colour == playfield.ClickColourFor(null));
            AddAssert("one full circle without duplicate dots", () => style == SticksClickNoteStyle.DottedArc
                ? left.Halo.Ring.Dots.Select(d => d.Angle).SequenceEqual(Enumerable.Range(0, 36).Select(i => 5 + i * 10f))
                : left.Halo.Ring.Arcs.Single() == new SticksWeightedRing.Arc(0, 360));
            AddStep("use custom overlap colour", () =>
            {
                playfield.UseSkinColours = false;
                playfield.SetColours(Color4.CornflowerBlue, Color4.Red, Color4.Gold);
            });
            var bothTint = SticksClickPalette.Lighten(Color4.Gold);
            AddUntilStep("double follows the tinted palette", () => left.Halo.Ring.Colour == bothTint && right.Halo.Ring.Colour == bothTint);
            AddStep("reach hit time", () =>
            {
                manual.CurrentTime = 1000;
                clock.ProcessFrame();
            });
            AddWaitStep("finish clock seek", 2);
            AddStep("press left shoulder", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true));
            AddWaitStep("process shoulder", 2);
            AddAssert("shoulder follows strum restriction", () => left.Judged == !strum);
            AddAssert("only click buttons light up", () => leftLight.Alpha == (strum ? 0 : 1) && rightLight.Alpha == 0);
            AddAssert("right hand untouched", () => !right.Judged);
            AddStep("press left stick while shoulder stays held", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true, leftStickButton: true));
            AddUntilStep("left click judged", () => left.Judged);
            AddAssert("left timing is perfect without aim", () => left.Result.Type == HitResult.Great);
            AddAssert("Strum suppresses L3 feedback without blocking the hit", () =>
                strum ? leftLight.Alpha == 0 : leftLight.Alpha == 1 && leftLight.Colour == Color4.CornflowerBlue);
            AddAssert("only the red right click remains", () => left.Halo.Alpha == 0 && right.Halo.Alpha == 1
                && right.Halo.Ring.Emphasis == StickSide.Right && right.Halo.Ring.Colour == playfield.ClickColourFor(StickSide.Right));
            if (style == SticksClickNoteStyle.OpenArc)
                AddAssert("arc narrows to the right", () => right.Halo.Ring.Arcs.Single() == new SticksWeightedRing.Arc(-90, 90));
            if (style == SticksClickNoteStyle.DottedArc)
                AddAssert("only the right dots remain", () => right.Halo.Ring.Dots.Count == 18 && right.Halo.Ring.Dots.All(d => Math.Abs(d.Angle) < 90));
            AddStep("press right trigger", () => input.Update(Vector2.Zero, Vector2.Zero, rightTrigger: true, leftShoulder: true, leftStickButton: true));
            AddWaitStep("process trigger", 2);
            AddAssert("trigger follows strum restriction", () => right.Judged == !strum);
            AddAssert("trigger light follows strum restriction", () => rightLight.Alpha == (strum ? 0 : 1));
            if (!strum)
                AddAssert("both lights use the personal overlap colour", () => leftLight.Colour == Color4.Gold && rightLight.Colour == Color4.Gold);
            AddStep("press right stick", () => input.Update(Vector2.Zero, Vector2.Zero, rightTrigger: true, rightStickButton: true));
            AddUntilStep("right click judged", () => right.Judged);
            AddAssert("right timing is perfect without aim", () => right.Result.Type == HitResult.Great);
            if (strum)
                AddAssert("no rim lights for both stick clicks in Strum", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddAssert("both scoring halves follow the click", () =>
                drawable.ChildrenOfType<osu.Game.Rulesets.Objects.Drawables.DrawableHitObject>()
                        .Where(d => d.HitObject is SticksClick.TimingWeight)
                        .All(d => d.Result.Type == HitResult.Great));
            AddStep("rewind before clicks", () =>
            {
                input.Update(Vector2.Zero, Vector2.Zero);
                manual.CurrentTime = 500;
                clock.ProcessFrame();
            });
            AddUntilStep("clicks and weights reset", () =>
                drawable.ChildrenOfType<osu.Game.Rulesets.Objects.Drawables.DrawableHitObject>()
                        .Where(d => d.HitObject is SticksClick or SticksClick.TimingWeight)
                        .All(d => !d.Judged));
            AddAssert("rewind clears both lights", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddUntilStep("rewind restores the combined halo", () => left.Halo.Alpha == 1 && right.Halo.Alpha == 0
                && left.Halo.Ring.Emphasis == null && left.Halo.Ring.Colour == bothTint);
            AddStep("relax at click time", () =>
            {
                playfield.RelaxMode = true;
                manual.CurrentTime = 1000;
                clock.ProcessFrame();
            });
            AddUntilStep("relax resolves both halves", () =>
                drawable.ChildrenOfType<osu.Game.Rulesets.Objects.Drawables.DrawableHitObject>()
                        .Where(d => d.HitObject is SticksClick or SticksClick.TimingWeight)
                        .All(d => d.Result.Type == HitResult.Great));
            AddAssert("both hit together fade in the combination colour", () =>
                left.Halo.Ring.Emphasis == null && left.Halo.Ring.Colour == bothTint && right.Halo.Alpha == 0);
            AddAssert("automatic judgements do not invent presses", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
        }

        [Test]
        public void TestRimLightStaysOutsideTheGuide()
        {
            const float guideEdge = SticksPlayfield.GUIDE_RADIUS + 1;
            // Every triangle in the glow fan is beyond this tangent, including
            // the half facing the centre of the playfield.
            for (int i = 0; i <= 32; i++)
                Assert.That(SticksRimLight.GlowPoint(MathF.Tau * i / 32).X, Is.GreaterThan(guideEdge));
            Assert.That(SticksRimLight.GlowPoint(0).X, Is.EqualTo(SticksRimLight.RADIUS + 96));

            foreach (float flash in new[] { 0f, 0.5f, 1f })
            foreach (float feather in new[] { 0.25f, 0.5f, 2f })
            foreach (float width in new[] { 1.4f, 5.5f, 11f, 18f })
            {
                var peak = SticksRimLight.BandRadii(width, flash, 1, feather);
                // The shortest radius along a straight segment is bounded by
                // the inner radius times the cosine of half the angular step.
                float halfStep = (42 + 10 * flash) * MathF.PI / 180 / 40;
                Assert.That(peak.InnerEdge * MathF.Cos(halfStep), Is.GreaterThan(guideEdge));
                Assert.That(peak.Inner, Is.GreaterThan(peak.InnerEdge));
                Assert.That(peak.OuterEdge, Is.EqualTo(SticksRimLight.RADIUS + width * (1 + 0.4f * flash) + feather).Within(0.001));
            }
        }

        [Test]
        public void TestRimLightsBetweenNotes()
        {
            createClickPair(false);
            AddAssert("dark before input", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddStep("press left before the hit window", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true));
            AddUntilStep("pulse on the pressed side", () => leftLight.Flash == 1 && leftLight.Alpha == 1 && rightLight.Alpha == 0);
            AddAssert("both notes still waiting", () => !left.Judged && !right.Judged);
            seek(635);
            AddAssert("held light settles", () => leftLight.Alpha == 1 && leftLight.Flash == 0);
            AddStep("add a second button on the same side", () => input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: true, leftTrigger: true));
            AddUntilStep("new press pulses again", () => leftLight.Flash == 1);
            AddStep("release shoulder and press opposite stick", () => input.Update(Vector2.Zero, Vector2.Zero, leftTrigger: true, rightStickButton: true));
            AddUntilStep("both light up in the combined colour", () => leftLight.Alpha == 1 && rightLight.Alpha == 1
                && leftLight.Colour == playfield.OverlapColour && rightLight.Colour == playfield.OverlapColour);
            AddStep("check rim positions against the timing ring", () =>
            {
                Vector2 localPeak = SticksPlayfield.PointAt(0, SticksRimLight.RADIUS);
                Vector2 centre = new Vector2(SticksPlayfield.SIZE / 2);
                Vector2 offset = Vector2.UnitX * (SticksPlayfield.GUIDE_RADIUS + 15);
                Assert.That((playfield.ToLocalSpace(leftLight.ToScreenSpace(localPeak)) - (centre - offset)).Length, Is.LessThan(0.001f));
                Assert.That((playfield.ToLocalSpace(rightLight.ToScreenSpace(localPeak)) - (centre + offset)).Length, Is.LessThan(0.001f));
            });
            AddStep("release last left button", () => input.Update(Vector2.Zero, Vector2.Zero, rightStickButton: true));
            AddUntilStep("right colour returns immediately", () => rightLight.Colour == playfield.ColourFor(StickSide.Right));
            seek(710);
            AddAssert("left fades independently in its previous colour", () => leftLight.Alpha == 0.25f
                && leftLight.Colour == playfield.OverlapColour && rightLight.Alpha == 1);
            seek(785);
            AddAssert("left extinguished after 150 ms", () => leftLight.Alpha == 0 && rightLight.Alpha == 1);
            AddStep("enable Strum while holding R3", () => playfield.StrumMode = true);
            AddUntilStep("Strum immediately clears the rim", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddStep("disable Strum", () => playfield.StrumMode = false);
            AddUntilStep("R3 is still held without a fresh pulse", () => rightLight.Alpha == 1 && rightLight.Flash == 0);
            AddStep("pause", () => drawable.IsPaused.Value = true);
            AddUntilStep("lights cleared on pause", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddStep("resume", () => drawable.IsPaused.Value = false);
            AddUntilStep("held button returns without a new pulse", () => rightLight.Alpha == 1 && rightLight.Flash == 0);
            AddStep("detach replay", () => input.Deactivate());
            AddUntilStep("no stale replay light", () => leftLight.Alpha == 0 && rightLight.Alpha == 0);
            AddStep("press shoulder through joystick input", () => controller.PressJoystickButton(JoystickButton.GamePadLeftShoulder));
            AddUntilStep("controller lights left without a note", () => leftLight.Alpha == 1 && leftLight.Colour == playfield.ColourFor(StickSide.Left)
                && !left.Judged && !right.Judged);
            AddStep("release controller", () => controller.ReleaseJoystickButton(JoystickButton.GamePadLeftShoulder));
        }

        private void seek(double time)
        {
            AddStep($"advance to {time} ms", () =>
            {
                manual.CurrentTime = time;
                clock.ProcessFrame();
            });
            AddWaitStep("advance playfield", 2);
        }
    }
}
