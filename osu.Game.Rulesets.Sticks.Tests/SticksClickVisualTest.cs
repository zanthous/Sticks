using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Edit.Blueprints;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.Skinning;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Tests.Visual;
using osuTK;
using osuTK.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [HeadlessTest]
    public partial class SticksClickVisualTest : OsuTestScene
    {
        private const double hit_time = 2000;

        private ManualClock manual = null!;
        private FramedClock clock = null!;
        private DrawableSticksRuleset drawable = null!;

        private IEnumerable<DrawableSticksClick> clicks => ((SticksHitObjectContainer)drawable.Playfield.HitObjectContainer)
            .VisibleObjects.OfType<DrawableSticksClick>();
        private DrawableSticksClick click => clicks.Single();
        private DrawableSticksFlick flick => drawable.ChildrenOfType<DrawableSticksFlick>().Single();
        private DrawableSticksHold hold => drawable.ChildrenOfType<DrawableSticksHold>().Single();
        private SticksWeightedRing halo => click.Halo.Ring;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.Cache(new OverlayColourProvider(OverlayColourScheme.Pink));
            return dependencies;
        }

        [Test]
        public void TestDisplayChoiceFollowsTheStyleInSettingsAndGameplay()
        {
            SticksSettingsSubsection panel = null!;
            FormEnumDropdown<SticksClickNoteStyle> style() => panel.ChildrenOfType<FormEnumDropdown<SticksClickNoteStyle>>().Single();
            FormEnumDropdown<SticksClickHoldDisplay> display() => panel.ChildrenOfType<FormEnumDropdown<SticksClickHoldDisplay>>().Single();
            SticksClickHalo[] preview() => panel.ChildrenOfType<SticksClickPreview>().Single().ChildrenOfType<SticksClickHalo>().ToArray();
            SticksPlayfield field() => (SticksPlayfield)drawable.Playfield;
            createMixedNotes(StickSide.Left, holdDuration: 650);
            AddStep("open visual settings", () => Add(panel = new SticksSettingsSubsection(new SticksRuleset()) { RelativeSizeAxes = Axes.None, Width = 430 }));
            AddUntilStep("left, both and right samples loaded", () => panel.ChildrenOfType<SticksClickSustain>().Count(s => s.IsLoaded) == 3);
            AddAssert("preview is spaced and tinted", () => preview().Select(h => h.Ring.Emphasis)
                .SequenceEqual(new StickSide?[] { StickSide.Left, null, StickSide.Right })
                && preview()[1].Sustain.Colour == field().ClickColourFor(null)
                && preview().Zip(preview().Skip(1), (a, b) => a.ScreenSpaceDrawQuad.AABBFloat.Right < b.ScreenSpaceDrawQuad.AABBFloat.Left).All(v => v));
            foreach (var design in Enum.GetValues<SticksClickNoteStyle>())
            {
                AddStep($"choose {design}", () => style().Current.Value = design);
                AddUntilStep("only the body is shown by default", () => display().Current.IsDefault
                    && display().Current.Value == SticksClickHoldDisplay.BodyOnly
                    && click.Halo.Sustain.Style == design && click.Halo.Sustain.Display == SticksClickHoldDisplay.BodyOnly
                    && preview().All(h => h.Sustain.Style == design && h.Sustain.Display == SticksClickHoldDisplay.BodyOnly));
            }
            AddStep("switch to dots", () => style().Current.Value = SticksClickNoteStyle.DottedArc);
            FormCheckBox clearance() => panel.ChildrenOfType<FormCheckBox>().Single(c => c.Caption.ToString() == "Clear space around stick notes");
            AddStep("enable clearance", () => clearance().Current.Value = true);
            AddUntilStep("live preview and playfield use clearance", () => field().ClearClickOverlaps && halo.Clearance.HasHeads &&
                preview()[0].Ring.Clearance.HasHeads && preview().All(h => h.Sustain.Clearance.Enabled));
            foreach (float width in new[] { 430f, 320f })
            {
                AddStep($"resize settings to {width}", () => panel.Width = width);
                AddWaitStep("lay out samples", 2);
                AddStep("flick is centred over the left sample's gap", () =>
                {
                    var sample = preview()[0];
                    var cell = (Container)sample.Parent;
                    var marker = cell.ChildrenOfType<SticksArcMarker>().Single();
                    var order = childrenInDrawOrder(cell);
                    Assert.That(cell.Masking, Is.True);
                    Assert.That(Array.IndexOf(order, marker), Is.GreaterThan(Array.IndexOf(order, sample)));
                    Assert.That(marker.Angle, Is.EqualTo(180));
                    Assert.That(marker.Scale, Is.EqualTo(sample.Scale));
                    Assert.That((marker.ToScreenSpace(marker.DrawSize / 2) - sample.ToScreenSpace(sample.DrawSize / 2)).Length, Is.LessThan(0.01f));
                    float radius = SticksPlayfield.RadiusFor(marker.Side) + marker.DisplayedRadialOffset;
                    Assert.That(radius, Is.EqualTo((sample.Ring.Radius + sample.Sustain.TailRadius) / 2));
                    Assert.That(sample.Ring.Clearance.OpacityAt(new Vector2(-radius, 0)), Is.Zero);
                    Assert.That(preview().Skip(1).All(h => !h.Ring.Clearance.HasHeads), Is.True);
                });
            }
            AddStep("restore original geometry", () => clearance().Current.SetDefault());
            AddUntilStep("no stale gaps", () => !field().ClearClickOverlaps && !halo.Clearance.HasHeads &&
                preview().All(h => !h.Sustain.Clearance.Enabled && !h.Ring.Clearance.HasHeads));
            AddStep("show tails on dots", () => display().Current.Value = SticksClickHoldDisplay.BodyAndTail);
            AddUntilStep("dotted samples include tails", () => click.Halo.Sustain.Display == SticksClickHoldDisplay.BodyAndTail
                && preview().All(h => h.Sustain.Display == SticksClickHoldDisplay.BodyAndTail && h.Ring.Style == SticksClickNoteStyle.DottedArc));
            AddStep("switch to open arc", () => style().Current.Value = SticksClickNoteStyle.OpenArc);
            AddUntilStep("open arc keeps its default", () => display().Current.IsDefault && field().ClickHoldDisplay == SticksClickHoldDisplay.BodyOnly);
            AddStep("show the tail alone", () => display().Current.Value = SticksClickHoldDisplay.TailOnly);
            AddUntilStep("only end marker enabled", () => preview().All(h => h.Sustain.Display == SticksClickHoldDisplay.TailOnly));
            AddStep("reset this style", () => display().Current.SetDefault());
            AddUntilStep("reset hides the tail", () => click.Halo.Sustain.Display == SticksClickHoldDisplay.BodyOnly
                && preview().All(h => h.Sustain.Display == SticksClickHoldDisplay.BodyOnly));
            AddStep("return to dots", () => style().Current.Value = SticksClickNoteStyle.DottedArc);
            AddUntilStep("dotted preference retained", () => display().Current.Value == SticksClickHoldDisplay.BodyAndTail
                && field().ClickHoldDisplay == SticksClickHoldDisplay.BodyAndTail);
            AddStep("restore defaults", () =>
            {
                display().Current.SetDefault();
                style().Current.SetDefault();
            });
        }

        [Test]
        public void TestStickOutlinesAndClickColours()
        {
            SticksSettingsSubsection panel = null!;
            var left = new Color4(0.2f, 0.6f, 0.8f, 1);
            SticksPlayfield field() => (SticksPlayfield)drawable.Playfield;
            SticksClickHalo held() => clicks.Single(c => c.HitObject is SticksClickHold).Halo;
            SticksClickHalo tap() => clicks.Single(c => c.HitObject is not SticksClickHold).Halo;
            SticksClickPreview preview() => panel.ChildrenOfType<SticksClickPreview>().Single();
            FormEnumDropdown<SticksNoteStyle> style() => panel.ChildrenOfType<FormEnumDropdown<SticksNoteStyle>>().Single();
            FormEnumDropdown<SticksClickColourMode> colours() => panel.ChildrenOfType<FormEnumDropdown<SticksClickColourMode>>().Single();
            SettingsColour[] pickers() => panel.ChildrenOfType<SettingsColour>().Where(c => c.LabelText.ToString().Contains("click")).ToArray();
            createMixedNotes(StickSide.Left, 125, holdDuration: 650, withTap: true);
            AddStep("open skin and visuals", () =>
            {
                Add(panel = new SticksSettingsSubsection(new SticksRuleset()) { RelativeSizeAxes = Axes.None, Width = 430 });
                field().SetColours(left, Color4.Red, Color4.Violet);
            });
            AddUntilStep("palette ready", () => pickers().Length == 3 && style().IsLoaded && colours().IsLoaded);
            AddStep("standard with ten percent white", () =>
            {
                Assert.That(style().Current.Value, Is.EqualTo(SticksNoteStyle.Standard));
                Assert.That(colours().Current.Value, Is.EqualTo(SticksClickColourMode.Lighter));
                Assert.That(pickers().All(p => p.Alpha == 0), Is.True);
                Assert.That(drawable.ChildrenOfType<SticksNoteOutline>(), Is.Empty);
                var tint = held().Ring.Colour.TopLeft.SRGB;
                Assert.That(tint.R, Is.EqualTo(0.28f).Within(0.0001));
                Assert.That(tint.G, Is.EqualTo(0.64f).Within(0.0001));
                Assert.That(tint.B, Is.EqualTo(0.82f).Within(0.0001));
                Assert.That(held().Sustain.Colour, Is.EqualTo(held().Ring.Colour));
                Assert.That(tap().Ring.Colour.TopLeft.SRGB, Is.EqualTo(new Color4(1, 0.1f, 0.1f, 1)));
            });
            AddStep("outline the stick heads", () => style().Current.Value = SticksNoteStyle.DarkOutline);
            AddUntilStep("flick, hold, slider and preview outlined", () =>
                drawable.ChildrenOfType<SticksNoteOutline>().Count(o => o.IsPresent) == 3 &&
                preview().ChildrenOfType<SticksNoteOutline>().Count(o => o.IsPresent) == 1);
            AddAssert("independent of clearance", () => !field().ClearClickOverlaps && !held().Ring.Clearance.HasHeads);
            AddStep("match active stick colours", () => colours().Current.Value = SticksClickColourMode.Match);
            AddUntilStep("exact stick colours", () => held().Ring.Colour == left && tap().Ring.Colour == Color4.Red
                && field().ClickColourFor(null) == Color4.Violet);
            AddStep("choose custom", () => colours().Current.Value = SticksClickColourMode.Custom);
            AddUntilStep("all three pickers visible", () => pickers().All(p => p.IsPresent));
            AddStep("change all three colours", () =>
            {
                var config = (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(new SticksRuleset())!;
                config.SetValue(SticksRulesetSetting.LeftClickColour, (Colour4)Color4.Lime);
                config.SetValue(SticksRulesetSetting.RightClickColour, (Colour4)Color4.Yellow);
                config.SetValue(SticksRulesetSetting.BothClickColour, (Colour4)Color4.Cyan);
            });
            AddUntilStep("custom clicks and preview follow edits", () => held().Ring.Colour == Color4.Lime
                && held().Sustain.Colour == Color4.Lime && tap().Ring.Colour == Color4.Yellow
                && field().ClickColourFor(null) == Color4.Cyan
                && preview().ChildrenOfType<SticksClickHalo>().Select(h => h.Ring.Colour.TopLeft.SRGB)
                    .SequenceEqual(new[] { Color4.Lime, Color4.Cyan, Color4.Yellow }));
            AddAssert("independent stick palette", () => field().ColourFor(StickSide.Left) == left &&
                field().ColourFor(StickSide.Right) == Color4.Red && field().OverlapColour == Color4.Violet);
            AddStep("reset visual options", () =>
            {
                foreach (var picker in pickers()) picker.Current.SetDefault();
                colours().Current.SetDefault();
                style().Current.SetDefault();
            });
            AddUntilStep("outlines hidden and default tint restored", () => drawable.ChildrenOfType<SticksNoteOutline>().All(o => o.Alpha == 0)
                && held().Sustain.Colour == SticksClickPalette.Lighten(left) && pickers().All(p => p.Alpha == 0));
        }

        [Test]
        public void TestStyleDropdownChangesVisibleClicks()
        {
            createMixedNotes(StickSide.Left);
            SticksSettingsSubsection panel = null!;
            FormEnumDropdown<SticksClickNoteStyle> dropdown() => panel.ChildrenOfType<FormEnumDropdown<SticksClickNoteStyle>>().Single();
            float radius = 0;
            AddStep("open Sticks settings", () =>
            {
                radius = halo.Radius;
                Add(panel = new SticksSettingsSubsection(new SticksRuleset()));
            });
            AddUntilStep("style dropdown loaded", () => panel.ChildrenOfType<FormEnumDropdown<SticksClickNoteStyle>>().Any(d => d.IsLoaded));
            AddAssert("open arc by default", () => dropdown().Caption.ToString() == "Click note style"
                && dropdown().Current.Default == SticksClickNoteStyle.OpenArc && halo.Style == SticksClickNoteStyle.OpenArc);
            AddAssert("all four names are readable", () => Enum.GetValues<SticksClickNoteStyle>().Select(s => s.GetDescription().ToString())
                .SequenceEqual(new[] { "Open arc", "Weighted halo", "Original halo", "Dotted arc" }));
            AddStep("choose weighted", () => dropdown().Current.Value = SticksClickNoteStyle.WeightedHalo);
            AddUntilStep("weighted with both gaps", () => halo.Style == SticksClickNoteStyle.WeightedHalo && halo.Arcs.Count == 2);
            AddStep("choose original", () => dropdown().Current.Value = SticksClickNoteStyle.OriginalHalo);
            AddUntilStep("continuous circle under both heads", () => halo.Style == SticksClickNoteStyle.OriginalHalo
                && halo.Arcs.Single() == new SticksWeightedRing.Arc(0, 360));
            AddStep("choose dotted", () => dropdown().Current.Value = SticksClickNoteStyle.DottedArc);
            AddUntilStep("dots clear the hold head", () => halo.Style == SticksClickNoteStyle.DottedArc && halo.Arcs.Count == 0
                && halo.Dots.Count is > 0 and < 18 && halo.Dots.All(d => Math.Abs(d.Angle - 135) > 10));
            AddAssert("same timing radius and hand", () => halo.Radius == radius && halo.Emphasis == StickSide.Left && !click.Judged);
            AddStep("restore default", () => dropdown().Current.SetDefault());
            AddUntilStep("only the head on the left cuts the default arc", () => halo.Style == SticksClickNoteStyle.OpenArc
                && halo.Dots.Count == 0 && halo.Arcs.Count == 2 && halo.Arcs[0].Start == 90 && halo.Arcs[1].End == 270);
        }

        [TestCase(StickSide.Left, 180)]
        [TestCase(StickSide.Right, 0)]
        public void TestArcStylesTrackHandAndLeaveRoomForHeads(StickSide side, float middle)
        {
            using var ring = new SticksWeightedRing();
            ring.ResetGeometry(230, SticksClickNoteStyle.OpenArc, side);
            Assert.That(ring.Arcs.Single(), Is.EqualTo(new SticksWeightedRing.Arc(middle - 90, middle + 90)));
            Assert.That(SticksWeightedRing.ProfileAt(230, side, 1, ring.Style), Is.EqualTo((3f, 1f)));
            ring.ExcludeHead(SticksHitObject.NormaliseAngle(middle - 1), 30);
            float margin = 15 + 11 / 230f * 180 / MathF.PI;
            Assert.That(ring.Arcs, Has.Count.EqualTo(2));
            Assert.That(ring.Arcs[0].End, Is.EqualTo(middle - 1 - margin).Within(0.001));
            Assert.That(ring.Arcs[1].Start, Is.EqualTo(middle - 1 + margin).Within(0.001));

            ring.ResetGeometry(230, SticksClickNoteStyle.DottedArc, side);
            Assert.That(ring.Dots.Select(d => d.Angle), Is.EqualTo(Enumerable.Range(0, 18).Select(i => middle - 85 + i * 10)));
            Assert.That(ring.Dots[8].Radius, Is.GreaterThan(ring.Dots[0].Radius));
            Assert.That(ring.Dots.All(d => Math.Abs(Math.Cos(d.Angle * Math.PI / 180)) * ring.Radius > d.Radius), Is.True);
            ring.ExcludeHead(middle, 30);
            Assert.That(ring.Dots, Has.Count.EqualTo(14));
            Assert.That(ring.Dots.Min(d => Math.Abs(d.Angle - middle)), Is.EqualTo(25));
            ring.ResetGeometry(20, SticksClickNoteStyle.DottedArc, side);
            Assert.That(ring.Dots.Max(d => d.Radius), Is.EqualTo(1.12f).Within(0.001));

            ring.ResetGeometry(230, SticksClickNoteStyle.OriginalHalo, side);
            ring.ExcludeHead(middle, 60);
            Assert.That(ring.Arcs.Single(), Is.EqualTo(new SticksWeightedRing.Arc(0, 360)));
            Assert.That(SticksWeightedRing.ProfileAt(230, side, -1, ring.Style), Is.EqualTo((2.5f, 1f)));
            Assert.That(SticksWeightedRing.ProfileAt(230, side, 1, ring.Style), Is.EqualTo((2.5f, 1f)));
        }

        [Test]
        public void TestPlacementUsesSideAndCombinationColour()
        {
            using var preview = new SticksBlueprintPiece();
            var note = new SticksClick { StartTime = hit_time, Side = StickSide.Right };
            preview.UpdateFrom(note);
            var ring = preview.ChildrenOfType<SticksWeightedRing>().Single();
            Assert.That(ring.Style, Is.EqualTo(SticksClickNoteStyle.OpenArc));
            Assert.That(ring.Emphasis, Is.EqualTo(StickSide.Right));
            preview.UpdateFrom(note, bothSticks: true);
            Assert.That(ring.Emphasis, Is.Null);
            Assert.That(ring.Colour.TopLeft.SRGB, Is.EqualTo(SticksClickPalette.Lighten(SticksPlayfield.OVERLAP_COLOUR)));
            note.Side = StickSide.Left;
            preview.UpdateFrom(note);
            Assert.That(ring.Emphasis, Is.EqualTo(StickSide.Left));
        }

        [Test]
        public void TestWeightTracksTheHandAndKeepsBothBalanced()
        {
            var left = SticksWeightedRing.ProfileAt(230, StickSide.Left, -1);
            var far = SticksWeightedRing.ProfileAt(230, StickSide.Left, 1);
            Assert.Multiple(() =>
            {
                Assert.That(left, Is.EqualTo((7f, 1f)));
                Assert.That(far.HalfWidth, Is.EqualTo(1.3f));
                Assert.That(far.Opacity, Is.LessThan(0.4f));
                Assert.That(SticksWeightedRing.ProfileAt(230, StickSide.Right, 1), Is.EqualTo(left));
                Assert.That(SticksWeightedRing.ProfileAt(230, StickSide.Right, -1), Is.EqualTo(far));
                Assert.That(SticksWeightedRing.ProfileAt(230, null, -1), Is.EqualTo(left));
                Assert.That(SticksWeightedRing.ProfileAt(230, null, 1), Is.EqualTo(left));
                Assert.That(SticksWeightedRing.ProfileAt(230, null, 0).Opacity, Is.EqualTo(1));
                Assert.That(SticksWeightedRing.ProfileAt(2, null, 1).HalfWidth, Is.EqualTo(2));
            });
        }

        [Test]
        public void TestGapsMergeAcrossZeroAndReset()
        {
            using var ring = new SticksWeightedRing();
            ring.ResetGeometry(230, SticksClickNoteStyle.WeightedHalo, null);
            ring.ExcludeHead(355, 30);
            ring.ExcludeHead(5, 30);
            Assert.That(ring.Arcs, Has.Count.EqualTo(1));
            float pad = 15 / 230f * 180 / MathF.PI;
            Assert.That(SticksHitObject.NormaliseAngle(ring.Arcs[0].Start), Is.EqualTo(20 + pad).Within(0.001));
            Assert.That(SticksHitObject.NormaliseAngle(ring.Arcs[0].End), Is.EqualTo(340 - pad).Within(0.001));
            ring.ExcludeHead(180, 30);
            Assert.That(ring.Arcs, Has.Count.EqualTo(2));
            ring.ResetGeometry(180, SticksClickNoteStyle.WeightedHalo, null);
            Assert.That(ring.Arcs.Single(), Is.EqualTo(new SticksWeightedRing.Arc(0, 360)));
        }

        [TestCase(StickSide.Left)]
        [TestCase(StickSide.Right)]
        public void TestHaloStrokeCentreTracksSimultaneousNormalHeads(StickSide side)
        {
            createMixedNotes(side, reverseInsertion: side == StickSide.Right);
            AddStep("use the full weighted ring", () => ((SticksPlayfield)drawable.Playfield).ClickNoteStyle = SticksClickNoteStyle.WeightedHalo);

            foreach (double progress in new[] { 0.1, 0.5, 1.0 })
            {
                AddStep($"seek to {progress:P0} approach", () =>
                {
                    manual.CurrentTime = hit_time - click.HitObject.ApproachDuration * (1 - progress);
                    clock.ProcessFrame();
                });
                AddWaitStep("update note geometry", 2);
                AddAssert("halo stroke matches both marker centres", () =>
                {
                    float haloRadius = halo.Radius;
                    float expectedRadius = SticksPlayfield.GUIDE_RADIUS * (float)progress;

                    Assert.Multiple(() =>
                    {
                        Assert.That(halo.Emphasis, Is.EqualTo(side));
                        Assert.That(halo.Arcs, Has.Count.EqualTo(2), "Separate gaps for the two directional heads");
                        Assert.That(halo.ScreenSpaceDrawQuad.Centre.X, Is.EqualTo(click.ScreenSpaceDrawQuad.Centre.X).Within(0.001));
                        Assert.That(halo.ScreenSpaceDrawQuad.Centre.Y, Is.EqualTo(click.ScreenSpaceDrawQuad.Centre.Y).Within(0.001));
                        Assert.That(haloRadius, Is.EqualTo(expectedRadius).Within(0.001));
                        Assert.That(markerRadius(flick), Is.EqualTo(haloRadius).Within(0.001), "Flick centreline");
                        Assert.That(markerRadius(hold), Is.EqualTo(haloRadius).Within(0.001), "Hold head centreline");

                        if (progress == 1)
                        {
                            CircularContainer guide = drawable.Playfield.ChildrenOfType<SticksSkinnedSprite>()
                                .Single(s => s.Name == "sticks-playfield").ChildrenOfType<CircularContainer>().Single();
                            float guideRadius = (guide.DrawWidth - guide.BorderThickness) / 2;
                            Assert.That(guideRadius, Is.EqualTo(haloRadius).Within(0.001), "Guide and note stroke centres coincide at hit time");
                        }
                    });
                    return true;
                });
            }
        }

        [TestCase(-100, false)]
        [TestCase(0, false)]
        [TestCase(0, true)]
        [TestCase(100, true)]
        public void TestNormalHeadsDrawAfterHaloRegardlessOfTimeOrInsertion(double clickTimeOffset, bool reverseInsertion)
        {
            createMixedNotes(StickSide.Left, clickTimeOffset, reverseInsertion);
            AddAssert("halo precedes both ordinary heads in actual draw order", () =>
            {
                var container = drawable.ChildrenOfType<SticksHitObjectContainer>().Single();
                Drawable[] drawOrder = childrenInDrawOrder(container);
                int haloIndex = Array.IndexOf(drawOrder, click);

                // The framework draws this sorted child list forwards. Test the loaded
                // container so insertion and lifetime ordering are exercised together.
                Assert.Multiple(() =>
                {
                    Assert.That(haloIndex, Is.GreaterThanOrEqualTo(0));
                    if (clickTimeOffset != 0)
                        Assert.That(halo.Arcs.Single(), Is.EqualTo(new SticksWeightedRing.Arc(90, 270)));
                    Assert.That(Array.IndexOf(drawOrder, flick), Is.GreaterThan(haloIndex), "Flick must cover the halo");
                    Assert.That(Array.IndexOf(drawOrder, hold), Is.GreaterThan(haloIndex), "Hold head must cover the halo");
                });
                return true;
            });
        }

        [Test]
        public void TestLocalClearanceProtectsCapsAndWrapsAtZero()
        {
            var mask = new SticksClickClearance();
            mask.Reset(true);
            mask.Add(180, 358, 24, 30, 220);
            Vector2 at(float angle, float radius) => SticksPlayfield.PointAt(angle, radius) - new Vector2(SticksPlayfield.SIZE / 2);
            Assert.That(mask.OpacityAt(at(2, 180)), Is.Zero);
            Assert.That(mask.OpacityAt(at(10, 189)), Is.Zero, "rounded cap");
            Assert.That(mask.OpacityAt(at(10, 194)), Is.InRange(0.01f, 0.99f));
            Assert.That(mask.OpacityAt(at(10, 200)), Is.EqualTo(1));
            Assert.That(mask.OpacityAt(at(10, 200), 6), Is.LessThan(1), "allow for a press dot's radius");
            Assert.That(mask.OpacityAt(at(30, 180)), Is.EqualTo(1));
            Assert.That(mask.Crosses(at(0, 30), at(0, 220), 3), Is.True, "both ends miss but the trail crosses");
            Assert.That(mask.Crosses(at(180, 30), at(180, 220), 3), Is.False);
            var snapshot = new SticksClickClearance();
            snapshot.CopyFrom(mask);
            mask.Reset();
            Assert.That(snapshot.OpacityAt(at(2, 180)), Is.Zero);
            Assert.That(mask.OpacityAt(at(2, 180)), Is.EqualTo(1));
            mask.Reset(true);
            mask.Add(1, 0, 20, 0, 220);
            Assert.That(mask.OpacityAt(Vector2.Zero), Is.GreaterThan(0.9f), "click remains visible at spawn");
        }

        [TestCase(SticksClickNoteStyle.DottedArc)]
        [TestCase(SticksClickNoteStyle.WeightedHalo)]
        [TestCase(SticksClickNoteStyle.OpenArc)]
        [TestCase(SticksClickNoteStyle.OriginalHalo)]
        public void TestClearanceDuringHold(SticksClickNoteStyle style)
        {
            createMixedNotes(StickSide.Left, -75, holdDuration: 650);
            AddStep("enable separation before press", () =>
            {
                var field = (SticksPlayfield)drawable.Playfield;
                field.ClickNoteStyle = style;
                field.ClearClickOverlaps = true;
            });
            AddUntilStep("clear both moving heads inside the hold", () => halo.Clearance.HasHeads && click.Halo.Sustain.Style == style);
            float first = 0;
            AddStep("same colour flick has room and trail survives elsewhere", () =>
            {
                first = markerRadius(flick);
                Assert.That(first, Is.InRange(click.Halo.Sustain.TailRadius, halo.Radius));
                Assert.That(click.Halo.Sustain.Clearance, Is.SameAs(halo.Clearance));
                Assert.That(opacity(135, markerRadius(hold)), Is.Zero);
                Assert.That(opacity(45, first), Is.Zero);
                Assert.That(opacity(180, first), Is.EqualTo(1));
            });
            AddStep("rewind across the approach", () =>
            {
                manual.CurrentTime = hit_time - flick.HitObject.ApproachDuration * 0.66;
                clock.ProcessFrame();
            });
            AddUntilStep("cutout follows head and leaves old radius clear", () => markerRadius(flick) < first - 25 &&
                opacity(45, markerRadius(flick)) == 0 && opacity(45, first) == 1);
            AddStep("switch off", () => ((SticksPlayfield)drawable.Playfield).ClearClickOverlaps = false);
            AddUntilStep("unmodified body restored", () => !halo.Clearance.HasHeads && !click.Halo.Sustain.Clearance.Enabled);

            float opacity(float angle, float radius) => halo.Clearance.OpacityAt(SticksPlayfield.PointAt(angle, radius) - new Vector2(SticksPlayfield.SIZE / 2));
        }

        private static Drawable[] childrenInDrawOrder(CompositeDrawable container) =>
            ((IEnumerable<Drawable>)typeof(CompositeDrawable)
                .GetProperty("InternalChildren", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(container)!).ToArray();

        [TestCase(-75, false)]
        [TestCase(0, false)]
        [TestCase(0, true)]
        [TestCase(125, true)]
        public void TestHoldBehindRibbonsAndNotes(double offset, bool reverse)
        {
            createMixedNotes(StickSide.Left, offset, reverse, 650, withTap: true);
            SticksPlayfield field() => (SticksPlayfield)drawable.Playfield;
            bool registered() => field().ClickHoldBodies.AliveChildren.Count == 1 && field().ClickHoldPresses.AliveChildren.Count == 1
                                  && field().ClickTaps.AliveChildren.Count == 1;
            AddUntilStep("one body, one press and one tap in the background", registered);
            AddStep("all click art precedes ribbons and directional notes", () =>
            {
                var playfield = field();
                Assert.That(playfield.ClearClickOverlaps, Is.False);
                var order = childrenInDrawOrder(playfield);
                int body = Array.IndexOf(order, playfield.ClickHoldBodies);
                int press = Array.IndexOf(order, playfield.ClickHoldPresses);
                int taps = Array.IndexOf(order, playfield.ClickTaps);
                int ribbons = Array.IndexOf(order, order.OfType<SticksPlayfield.SticksRibbonBuffer>().Single());
                int notes = Array.IndexOf(order, playfield.HitObjectContainer);
                Assert.That(body, Is.GreaterThanOrEqualTo(0));
                Assert.That(press, Is.GreaterThan(body));
                Assert.That(taps, Is.GreaterThan(press));
                Assert.That(ribbons, Is.GreaterThan(taps));
                Assert.That(notes, Is.GreaterThan(ribbons));
                Assert.That(clicks.Count(c => c.HitObject is not SticksClickHold), Is.EqualTo(1));
            });
            AddStep("seek before approach", () => seek(-5000));
            AddUntilStep("no stale click proxies", () => field().ClickHoldBodies.Children.Count == 0 && field().ClickHoldPresses.Children.Count == 0
                                                       && field().ClickTaps.Children.Count == 0);
            AddStep("return to overlap", () => seek(hit_time - 100));
            AddUntilStep("same pair restored once", registered);

            void seek(double time)
            {
                manual.CurrentTime = time;
                clock.ProcessFrame();
            }
        }

        [TestCase(StickSide.Left, SticksClickNoteStyle.OpenArc)]
        [TestCase(StickSide.Right, SticksClickNoteStyle.OpenArc)]
        [TestCase(StickSide.Left, SticksClickNoteStyle.DottedArc)]
        [TestCase(StickSide.Right, SticksClickNoteStyle.DottedArc)]
        public void TestHoldAcrossOppositeTap(StickSide side, SticksClickNoteStyle style)
        {
            createMixedNotes(side, 125, holdDuration: 650, withTap: true);
            AddStep("advance to hold head", () =>
            {
                ((SticksPlayfield)drawable.Playfield).ClickNoteStyle = style;
                manual.CurrentTime = hit_time + 125;
                clock.ProcessFrame();
            });
            AddWaitStep("advance playfield", 2);
            AddStep("press and hold one hand", () =>
            {
                var input = (SticksReplayInputProvider)typeof(DrawableSticksRuleset)
                    .GetField("replayInputProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(drawable)!;
                input.Update(Vector2.Zero, Vector2.Zero, leftShoulder: side == StickSide.Left, rightShoulder: side == StickSide.Right);
            });
            AddWaitStep("process press", 3);
            AddAssert("hold active", () => clicks.Single(c => c.HitObject is SticksClickHold).Holding);
            AddStep("opposite tap reaches the guide", () =>
            {
                manual.CurrentTime = hit_time + 275;
                clock.ProcessFrame();
            });
            AddWaitStep("show both at the same radius", 2);
            AddStep("opposing hands do not cross the seam", () =>
            {
                Assert.That(clicks.Select(c => c.Halo.Ring.Emphasis), Is.EquivalentTo(new StickSide?[] { StickSide.Left, StickSide.Right }));
                Assert.That(clicks.Single(c => c.HitObject is SticksClickHold).Halo.Sustain.Emphasis, Is.EqualTo(side));
                foreach (var note in clicks)
                {
                    var ring = note.Halo.Ring;
                    Assert.That(ring.Radius, Is.EqualTo(SticksPlayfield.GUIDE_RADIUS).Within(0.01f));
                    float middle = note.HitObject.Side == StickSide.Left ? 180 : 0;
                    if (style == SticksClickNoteStyle.OpenArc)
                        Assert.That(ring.Arcs.Count > 0 && ring.Arcs.All(a => a.Start >= middle - 90 && a.End <= middle + 90), Is.True);
                    else
                        Assert.That(ring.Dots.Count > 0 && ring.Dots.All(d => Math.Abs(d.Angle - middle) <= 85), Is.True);
                }
            });
        }

        internal void CheckPreviewClearancePixels(GameHost host)
        {
            SticksRulesetConfigManager config = null!;
            SticksClickPreview preview = null!;
            Task<SixLabors.ImageSharp.Image<Rgba32>> before = null!, after = null!;
            AddStep("show three dotted holds", () =>
            {
                config = (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(new SticksRuleset())!;
                config.SetValue(SticksRulesetSetting.ClickNoteStyle, SticksClickNoteStyle.DottedArc);
                config.SetValue(SticksRulesetSetting.ClearClickOverlaps, false);
                Add(new Container
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(430, 118),
                    Child = preview = new SticksClickPreview(config),
                });
            });
            AddUntilStep("samples visible", () => preview.ChildrenOfType<SticksClickSustain>().Count(s => s.IsLoaded) == 3);
            AddWaitStep("settle preview", 6);
            AddStep("read original", () => before = host.TakeScreenshotAsync());
            AddUntilStep("original available", () => before.IsCompleted);
            AddStep("enable clearance", () => config.SetValue(SticksRulesetSetting.ClearClickOverlaps, true));
            AddWaitStep("settle clearance", 6);
            AddStep("read result", () => after = host.TakeScreenshotAsync());
            AddUntilStep("result available", () => after.IsCompleted);
            AddStep("only the local crossing changes", () =>
            {
                using var a = before.GetAwaiter().GetResult()!;
                using var b = after.GetAwaiter().GetResult()!;
                foreach (var sample in preview.ChildrenOfType<SticksClickHalo>())
                {
                    var centre = sample.ToScreenSpace(sample.DrawSize / 2);
                    float scale = (sample.ToScreenSpace(sample.DrawSize / 2 + Vector2.UnitX * 100) - centre).Length / 100;
                    int changed = 0;
                    for (int y = (int)(centre.Y - 100 * scale); y < centre.Y + 100 * scale; y++)
                    for (int x = (int)(centre.X - 125 * scale); x < centre.X + 125 * scale; x++)
                    {
                        if (a[x, y] == b[x, y]) continue;
                        changed++;
                        Assert.That(sample.Ring.Emphasis, Is.EqualTo(StickSide.Left), "neighbouring hold changed");
                        Assert.That((x - centre.X) / scale, Is.InRange(-114f, -54f), "trail changed away from the arc");
                        Assert.That(Math.Abs(y - centre.Y) / scale, Is.LessThan(54f), "unrelated trail changed");
                    }
                    if (sample.Ring.Emphasis == StickSide.Left)
                        Assert.That(changed, Is.Positive, "the demonstration flick must actually be visible");
                }
            });
            AddStep("restore preview settings", () =>
            {
                config.SetValue(SticksRulesetSetting.ClearClickOverlaps, false);
                config.GetBindable<SticksClickNoteStyle>(SticksRulesetSetting.ClickNoteStyle).SetDefault();
            });
        }

        internal void CheckHoldLayerPixels(GameHost host)
        {
            // Two concentric rings cross red and blue ribbons. The red ring also
            // intersects a blue flick. Read only the test backbuffer, without saving it.
            createMixedNotes(StickSide.Left, 125, holdDuration: 650, withTap: true);
            Task<SixLabors.ImageSharp.Image<Rgba32>> capture = null!;
            int edgeX = 0, edgeY = 0;
            AddStep("use continuous rings without any gaps", () =>
            {
                var field = (SticksPlayfield)drawable.Playfield;
                field.ClearClickOverlaps = false;
                field.ClickNoteStyle = SticksClickNoteStyle.OriginalHalo;
            });
            AddWaitStep("settle graphics", 6);
            AddStep("read back rendered crossings", () => capture = host.TakeScreenshotAsync());
            AddUntilStep("frame available", () => capture.IsCompleted);
            AddStep("blue hold is visible only behind other notes", () =>
            {
                using var frame = capture.GetAwaiter().GetResult()!;
                var sustain = clicks.Single(c => c.HitObject is SticksClickHold);
                var tap = clicks.Single(c => c.HitObject is not SticksClickHold);
                float headRadius = sustain.Halo.Ring.Radius;
                float tapRadius = tap.Halo.Ring.Radius;
                Assert.That(tapRadius, Is.InRange(sustain.Halo.Sustain.TailRadius, headRadius));

                Rgba32 pixel(float angle, float radius)
                {
                    var p = sustain.ToScreenSpace(SticksPlayfield.PointAt(angle, radius));
                    return frame[(int)p.X, (int)p.Y];
                }

                var press = pixel(180, headRadius);
                var body = pixel(180, (headRadius + tapRadius) / 2);
                var path = pixel(135, headRadius);
                var front = pixel(180, tapRadius);
                var slider = pixel(225, tapRadius);
                var direction = pixel(50, tapRadius);
                Assert.That(press.B, Is.GreaterThan(press.R + 80), $"blue press {press}");
                Assert.That(body.B, Is.GreaterThan(body.R + 5), $"blue body {body}");
                Assert.That(path.R, Is.GreaterThan(path.B + 35), $"red ribbon over blue press {path}");
                Assert.That(front.R, Is.GreaterThan(front.B + 120), $"red tap over blue hold {front}");
                Assert.That(slider.B, Is.GreaterThan(slider.R + 35), $"blue slider over red ring {slider}");
                Assert.That(direction.B, Is.GreaterThan(direction.R + 100), $"blue flick over red ring {direction}");
                // Four units inside the hold's leading edge is on its red path,
                // just beyond the standard stroke and within the dark backing.
                var edge = hold.ToScreenSpace(SticksPlayfield.PointAt(141, markerRadius(hold) - 4));
                edgeX = (int)edge.X;
                edgeY = (int)edge.Y;
                Assert.That(frame[edgeX, edgeY].R, Is.GreaterThan(140), "uncovered red path");
            });
            AddStep("enable dark outlines", () => ((SticksPlayfield)drawable.Playfield).StickNoteStyle = SticksNoteStyle.DarkOutline);
            AddWaitStep("settle outlines", 6);
            AddStep("read outlined crossings", () => capture = host.TakeScreenshotAsync());
            AddUntilStep("outline frame available", () => capture.IsCompleted);
            AddStep("backing covers the path and keeps the coloured stroke", () =>
            {
                using var frame = capture.GetAwaiter().GetResult()!;
                var edge = frame[edgeX, edgeY];
                Assert.That(edge.R, Is.LessThan(100), $"outline over red ribbon {edge}");
                var stroke = hold.ToScreenSpace(SticksPlayfield.PointAt(141, markerRadius(hold)));
                var red = frame[(int)stroke.X, (int)stroke.Y];
                Assert.That(red.R, Is.GreaterThan(red.B + 100), $"red stroke over outline {red}");
            });
        }

        private void createMixedNotes(StickSide side, double clickTimeOffset = 0, bool reverseInsertion = false, double holdDuration = 0, bool withTap = false)
        {
            AddStep("create mixed notes", () =>
            {
                Clear();
                var ruleset = new SticksRuleset();
                var beatmap = new Beatmap<SticksHitObject>
                {
                    BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, new BeatmapDifficulty()),
                };
                SticksHitObject[] objects =
                {
                    holdDuration > 0
                        ? new SticksClickHold { StartTime = hit_time + clickTimeOffset, Side = side, Duration = holdDuration }
                        : new SticksClick { StartTime = hit_time + clickTimeOffset, Side = side },
                    new SticksFlick { StartTime = hit_time + (withTap ? 275 : 0), Side = side, Angle = 45 },
                    new SticksHold { StartTime = hit_time, Duration = 500, Side = withTap ? StickSide.Right : side, Angle = 135 },
                };
                if (withTap)
                    objects = objects.Append(new SticksClick { StartTime = hit_time + 275, Side = SticksPlayfield.OppositeSide(side) })
                                     .Append(new SticksSlider { StartTime = hit_time, Duration = 500, Side = StickSide.Left, Angle = 225 }).ToArray();
                if (reverseInsertion)
                    Array.Reverse(objects);

                // Preserve authored ordering for simultaneous notes while retaining the
                // chronological beatmap order required by the gameplay lifetime manager.
                foreach (SticksHitObject hitObject in objects.OrderBy(o => o.StartTime))
                {
                    hitObject.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);
                    beatmap.HitObjects.Add(hitObject);
                }

                // The drawable ruleset can replace the beatmap's approach duration while
                // loading settings. Start inside every note's visible lifetime, then
                // derive the geometry checkpoints from the loaded click's duration.
                manual = new ManualClock { CurrentTime = hit_time - 100 };
                clock = new FramedClock(manual);
                clock.ProcessFrame();
                drawable = new DrawableSticksRuleset(ruleset, beatmap) { Clock = clock };
                var input = (SticksReplayInputProvider)typeof(DrawableSticksRuleset)
                    .GetField("replayInputProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(drawable)!;
                input.Update(Vector2.Zero, Vector2.Zero);
                Add(drawable);
            });
            AddUntilStep("mixed notes loaded", () => clicks.Count() == (withTap ? 2 : 1)
                                                    && drawable.ChildrenOfType<DrawableSticksFlick>().Count() == 1
                                                    && drawable.ChildrenOfType<DrawableSticksHold>().Count() == 1
                                                    && clicks.All(c => c.IsLoaded) && flick.IsLoaded && hold.IsLoaded);
            AddWaitStep("update mixed notes", 2);
        }

        private static float markerRadius(DrawableHitObject note)
        {
            SticksArcMarker marker = note.ChildrenOfType<SticksArcMarker>().Single();
            CircularProgress arc = marker.ChildrenOfType<CircularProgress>().Single(c => c.Parent == marker && c.Alpha > 0);
            return arc.DrawWidth / 2 * (1 - arc.InnerRadius / 2);
        }
    }
}
