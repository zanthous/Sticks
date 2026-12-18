using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Lines;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.StateChanges;
using osu.Framework.Timing;
using osu.Framework.Threading;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Replays;
using osu.Game.Replays.Legacy;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Replays;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Edit;
using osu.Game.Rulesets.Sticks.Edit.Blueprints;
using osu.Game.Rulesets.Sticks.Mods;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.Scoring;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public partial class SticksRulesetTest
    {
        [Test]
        public void TestRulesetIsDiscoverable()
        {
            var assembly = typeof(SticksRuleset).Assembly;
            Type[] rulesets = assembly.GetTypes().Where(type => type.IsPublic && type.IsSubclassOf(typeof(Ruleset))).ToArray();
            var icon = (SticksRulesetIcon)new SticksRuleset().CreateIcon();

            Assert.Multiple(() =>
            {
                Assert.That(rulesets, Has.Length.EqualTo(1));
                Assert.That(Activator.CreateInstance(rulesets.Single()), Is.TypeOf<SticksRuleset>());
                Assert.That(new SticksRuleset().Description, Is.EqualTo("osu!sticks"));
                Assert.That(new SticksRuleset().ShortName, Is.EqualTo("sticks"));
                Assert.That(new SticksRuleset().GetModsFor(ModType.Conversion), Has.Exactly(1).TypeOf<SticksModDifficultyAdjust>());
                Assert.That(new SticksRuleset().GetModsFor(ModType.Fun).Single(), Is.TypeOf<SticksModStrum>());
                Mod[] automationMods = new SticksRuleset().GetModsFor(ModType.Automation).ToArray();
                Assert.That(automationMods, Has.Exactly(1).TypeOf<SticksModAutoplay>());
                Assert.That(automationMods, Has.Exactly(1).TypeOf<SticksModRelax>());
                Assert.That(new SticksRuleset().CreateConfig(null), Is.TypeOf<SticksRulesetConfigManager>());
                Assert.That(new SticksRuleset().CreateSettings(), Is.TypeOf<SticksSettingsSubsection>());
                Assert.That(new SticksRuleset().CreateHitObjectComposer(), Is.TypeOf<SticksHitObjectComposer>());
                Assert.That(icon.RelativeSizeAxes, Is.EqualTo(Axes.None));
                Assert.That(icon.Size, Is.EqualTo(new osuTK.Vector2(32)));
                Assert.That(new SticksJudgement().MaxResult, Is.EqualTo(HitResult.Great));
                Assert.That(new SticksRuleset().GetValidHitResults(), Is.EqualTo(new[]
                {
                    HitResult.Great,
                    HitResult.Ok,
                    HitResult.Meh,
                    HitResult.Miss,
                    HitResult.LargeTickHit,
                    HitResult.LargeTickMiss,
                    HitResult.SliderTailHit,
                    HitResult.IgnoreHit,
                    HitResult.IgnoreMiss,
                }));
            });
        }

        [Test]
        public void TestRulesetTexturesAreEmbedded()
        {
            using var resources = new SticksRuleset().CreateResourceStore();

            Assert.Multiple(() =>
            {
                Assert.That(resources.Get("Textures/Cursors/blue.png"), Is.Not.Null);
                Assert.That(resources.Get("Textures/Cursors/red.png"), Is.Not.Null);
                Assert.That(resources.Get("Textures/Icon/sticks_icon.png"), Is.Not.Null);
                Assert.That(resources.Get("Samples/UI/ruleset-select-sticks.wav"), Is.Not.Null);
            });
        }

        [Test]
        public void TestEditorCircularCoordinates()
        {
            foreach (StickSide side in Enum.GetValues<StickSide>())
            {
                foreach (float angle in new[] { 0f, 45f, 180f, 315f })
                {
                    // Placement still chooses the hand from inside/outside input,
                    // while the resulting notes share the gameplay judgement ring.
                    var position = SticksPlayfield.PointAt(angle, SticksPlayfield.RadiusFor(side));

                    Assert.That(SticksEditorCoordinates.TryGetPlacement(position, out StickSide decodedSide, out float decodedAngle), Is.True);
                    Assert.Multiple(() =>
                    {
                        Assert.That(decodedSide, Is.EqualTo(side));
                        Assert.That(decodedAngle, Is.EqualTo(angle).Within(0.001f));
                        Assert.That((SticksEditorCoordinates.PositionFor(side, angle) - SticksEditorCoordinates.Centre).Length,
                            Is.EqualTo(SticksPlayfield.GUIDE_RADIUS).Within(0.001f));
                    });
                }
            }

            Assert.That(SticksEditorCoordinates.TryGetPlacement(SticksEditorCoordinates.Centre, out _, out _), Is.False);

            Assert.That(SticksEditorCoordinates.TryGetPlacement(SticksPlayfield.PointAt(0, 280), out StickSide outerSide, out _, out bool outerBoth), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(outerSide, Is.EqualTo(StickSide.Left));
                Assert.That(outerBoth, Is.False);
            });

            foreach (float radius in new[] { 281f, 310f, 340f, 360f })
            {
                Assert.That(SticksEditorCoordinates.TryGetPlacement(SticksPlayfield.PointAt(0, radius), out _, out _, out bool bothSticks), Is.True);
                Assert.That(bothSticks, Is.True);
            }

            Assert.That(SticksEditorCoordinates.TryGetPlacement(SticksPlayfield.PointAt(0, 361), out _, out _), Is.False);
        }

        [Test]
        public void TestEditorPlacementPreservesOppositeStickChord()
        {
            var placement = new SticksFlickPlacementBlueprint();
            placement.HitObject.StartTime = 1000;
            placement.HitObject.Side = StickSide.Left;

            Assert.Multiple(() =>
            {
                Assert.That(placement.ReplacesExistingObject(new SticksFlick
                {
                    StartTime = 1000,
                    Side = StickSide.Left,
                }), Is.True);
                Assert.That(placement.ReplacesExistingObject(new SticksFlick
                {
                    StartTime = 1000,
                    Side = StickSide.Right,
                }), Is.False);
            });
        }

        [Test]
        public void TestEditorAdjustmentsClampLogically()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(82, false), Is.EqualTo(82));
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(82, true), Is.EqualTo(75));
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(-82, true), Is.EqualTo(-75));
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(2, true), Is.Zero);
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(-2, true), Is.Zero);
                Assert.That(SticksSelectionBlueprint.AdjustDraggedArcAngle(0.25f, false), Is.EqualTo(0.25f));

                Assert.That(SticksEditorCoordinates.SnapAngle(7.49f), Is.EqualTo(0));
                Assert.That(SticksEditorCoordinates.SnapAngle(7.5f), Is.EqualTo(15));
                Assert.That(SticksEditorCoordinates.SnapAngle(82), Is.EqualTo(75));
                Assert.That(SticksEditorCoordinates.SnapAngle(352.5f), Is.EqualTo(0));
                Assert.That(SticksEditorCoordinates.SnapAngleOffset(22), Is.EqualTo(15));
                Assert.That(SticksEditorCoordinates.SnapAngleOffset(-22), Is.EqualTo(-15));
                Assert.That(SticksEditorCoordinates.SnapAngleOffset(352.5f), Is.EqualTo(360));
                Assert.That(SticksEditorCoordinates.SnapAngleOffset(-352.5f), Is.EqualTo(-360));

                Assert.That(SticksSelectionBlueprint.ReversalArcTo(90, 0, 1, false), Is.EqualTo(-90));
                Assert.That(SticksSelectionBlueprint.ReversalArcTo(90, 180, -1, false), Is.EqualTo(90));
                Assert.That(SticksSelectionBlueprint.ReversalArcTo(90, 2, 1, true), Is.EqualTo(-90));

                Assert.That(SticksSelectionBlueprint.IsAtSliderEndTime(1500, 1500), Is.True);
                Assert.That(SticksSelectionBlueprint.IsAtSliderEndTime(1499.5, 1500), Is.True);
                Assert.That(SticksSelectionBlueprint.IsAtSliderEndTime(1499.49, 1500), Is.False);
                Assert.That(SticksSelectionBlueprint.IsAtSliderEndTime(1500.51, 1500), Is.False);
            });
        }

        [Test]
        public void TestTimedSliderContinuationPreservesSpeedAndExistingReversalTime()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
                ArcAngle = 90,
            };

            Assert.Multiple(() =>
            {
                Assert.That(slider.ContinuationArcAt(2000), Is.Zero);
                Assert.That(slider.ContinuationArcAt(2500), Is.EqualTo(-45).Within(0.001));
                Assert.That(slider.AppendTimedSegmentAtConstantSpeed(2000), Is.False);
                Assert.That(slider.SegmentCount, Is.EqualTo(1), "An invalid preview must not mutate the slider.");
            });

            Assert.That(slider.AppendTimedSegmentAtConstantSpeed(2500), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(slider.SegmentCount, Is.EqualTo(2));
                Assert.That(slider.SegmentArcAngleAt(1), Is.EqualTo(-45).Within(0.001));
                Assert.That(slider.EndTime, Is.EqualTo(2500).Within(0.001));
                Assert.That(slider.SegmentEndTimeAt(0), Is.EqualTo(2000).Within(0.001));
                Assert.That(slider.SegmentEndTimeAt(1), Is.EqualTo(2500).Within(0.001));
                Assert.That(Math.Abs(slider.SegmentArcAngleAt(0)) / slider.SegmentDurationAt(0),
                    Is.EqualTo(Math.Abs(slider.SegmentArcAngleAt(1)) / slider.SegmentDurationAt(1)).Within(0.000001));
            });
        }

        [Test]
        public void TestEditorMarkersRefreshLaneAndDirectionInPlace()
        {
            var arc = new SticksArcMarker(StickSide.Left, SticksPlayfield.LEFT_COLOUR);
            arc.SetLane(StickSide.Right, SticksPlayfield.RIGHT_COLOUR);
            arc.Angle = 135;

            var sliderHead = new SticksSliderHeadMarker(StickSide.Left, 1, SticksPlayfield.LEFT_COLOUR);
            sliderHead.SetLaneAndDirection(StickSide.Right, -1, SticksPlayfield.RIGHT_COLOUR);
            sliderHead.Angle = 225;

            Assert.Multiple(() =>
            {
                Assert.That(arc.Side, Is.EqualTo(StickSide.Right));
                Assert.That(arc.Angle, Is.EqualTo(135));
                Assert.That(sliderHead.Side, Is.EqualTo(StickSide.Right));
                Assert.That(sliderHead.Direction, Is.EqualTo(-1));
                Assert.That(sliderHead.Angle, Is.EqualTo(225));
            });
        }

        [Test]
        public void TestSelectedObjectsOutsideLifetimeDoNotForceBlueprintRendering()
        {
            var blueprint = new TestSticksSelectionBlueprint(new SticksFlick());
            Assert.That(blueprint.ForcesRenderingOutsideLifetime, Is.False);
        }

        [Test]
        public void TestRingLayout()
        {
            var playfield = new SticksPlayfield();

            Assert.Multiple(() =>
            {
                Assert.That(playfield.RelativeSizeAxes, Is.EqualTo(Axes.Both));
                Assert.That(playfield.Size.X, Is.EqualTo(1));
                Assert.That(playfield.Size.Y, Is.EqualTo(1));
                Assert.That(SticksPlayfield.RadiusFor(StickSide.Left), Is.GreaterThan(SticksPlayfield.RadiusFor(StickSide.Right)));
                Assert.That(SticksPlayfield.RadiusFor(StickSide.Left) - SticksPlayfield.GUIDE_RADIUS, Is.EqualTo(SticksPlayfield.LANE_OFFSET));
                Assert.That(SticksPlayfield.GUIDE_RADIUS - SticksPlayfield.RadiusFor(StickSide.Right), Is.EqualTo(SticksPlayfield.LANE_OFFSET));
                Assert.That(SticksPlayfield.PointAt(0, 100).X, Is.EqualTo(SticksPlayfield.SIZE / 2 + 100).Within(0.001));
                Assert.That(SticksPlayfield.PointAt(90, 100).Y, Is.EqualTo(SticksPlayfield.SIZE / 2 + 100).Within(0.001));
                Assert.That(playfield.LeftStickCursor.Size, Is.EqualTo(new osuTK.Vector2(24)));
                Assert.That(playfield.LeftStickCursor.BorderThickness, Is.EqualTo(3));
                Assert.That(playfield.LeftStickCursor.BorderColour.TopLeft.SRGB, Is.EqualTo(osuTK.Graphics.Color4.White));
                Assert.That(playfield.LeftStickCursor.EdgeEffect.Type, Is.EqualTo(EdgeEffectType.Shadow));
            });
        }

        [Test]
        public void TestDifficultyAdjustSettings()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
            };

            var mod = new SticksModDifficultyAdjust
            {
                PrimaryHitAngle = { Value = 30 },
                UseEightyPercentStickTravel = { Value = true },
                SpeedChange = { Value = 1.25 },
            };

            var difficulty = new BeatmapDifficulty { ApproachRate = 5 };
            slider.ApplyDefaults(new ControlPointInfo(), difficulty);
            mod.ApplyToHitObject(slider);

            var drawableRuleset = new DrawableSticksRuleset(new SticksRuleset(), new Beatmap<SticksHitObject>());
            mod.ApplyToDrawableRuleset(drawableRuleset);

            Assert.Multiple(() =>
            {
                Assert.That(slider.PrimaryHitAngle, Is.EqualTo(30));
                Assert.That(slider.SecondaryHitAngle, Is.EqualTo(15));
                Assert.That(slider.PreciseHalfAngle, Is.EqualTo(15));
                Assert.That(slider.LenientHalfAngle, Is.EqualTo(22.5f));
                Assert.That(slider.ResultForCurrentAngleError(15), Is.EqualTo(HitResult.Great));
                Assert.That(slider.ResultForCurrentAngleError(15.01f), Is.EqualTo(HitResult.Ok));
                Assert.That(mod.ApplyToRate(0), Is.EqualTo(1.25));
                Assert.That(mod.ApplyToRate(0, 0.8), Is.EqualTo(1));
                Assert.That(mod.IncompatibleMods, Does.Contain(typeof(ModRateAdjust)));
                Assert.That(mod.IncompatibleMods, Does.Contain(typeof(ModTimeRamp)));
                Assert.That(mod.IncompatibleMods, Does.Contain(typeof(ModAdaptiveSpeed)));
                Assert.That(slider.NestedHitObjects.Cast<SticksHitObject>(), Has.All.Matches<SticksHitObject>(nested =>
                    nested.PrimaryHitAngle == 30 && nested.SecondaryHitAngle == 15));
                Assert.That(((SticksPlayfield)drawableRuleset.Playfield).ShowCursorTrails, Is.False);
                Assert.That(((SticksPlayfield)drawableRuleset.Playfield).PhysicalStickDistanceAtGameEdge, Is.EqualTo(0.8f));
            });
        }

        [Test]
        public void TestTimelineDisplayColourFollowsStickSide()
        {
            var flick = new SticksFlick();

            Assert.That(flick.DisplayColour.Value, Is.EqualTo(SticksPlayfield.LEFT_COLOUR));

            flick.Side = StickSide.Right;
            Assert.That(flick.DisplayColour.Value, Is.EqualTo(SticksPlayfield.RIGHT_COLOUR));

            flick.Side = StickSide.Left;
            Assert.That(flick.DisplayColour.Value, Is.EqualTo(SticksPlayfield.LEFT_COLOUR));
        }

        [Test]
        public void TestEightyPercentStickDistanceMapping()
        {
            Vector2 half = SticksPlayfield.MapStickDistance(new Vector2(0.4f, 0), 0.8f);
            Vector2 atEdge = SticksPlayfield.MapStickDistance(new Vector2(0.8f, 0), 0.8f);
            Vector2 beyondEdge = SticksPlayfield.MapStickDistance(Vector2.UnitX, 0.8f);
            Vector2 unchanged = SticksPlayfield.MapStickDistance(new Vector2(0.6f, 0.8f), 1);

            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.MapStickDistance(Vector2.Zero, 0.8f), Is.EqualTo(Vector2.Zero));
                Assert.That((half - new Vector2(0.5f, 0)).Length, Is.LessThan(0.0001f));
                Assert.That((atEdge - Vector2.UnitX).Length, Is.LessThan(0.0001f));
                Assert.That((beyondEdge - Vector2.UnitX).Length, Is.LessThan(0.0001f));
                Assert.That((unchanged - new Vector2(0.6f, 0.8f)).Length, Is.LessThan(0.0001f));
            });
        }

        [Test]
        public void TestFlickTargetRequiresSuccessfulTiming()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.IsEligibleFlickTarget(HitResult.Great, 0, 20), Is.True);
                Assert.That(SticksPlayfield.IsEligibleFlickTarget(HitResult.Meh, 20, 20), Is.True);
                Assert.That(SticksPlayfield.IsEligibleFlickTarget(HitResult.Miss, 0, 20), Is.False, "A preempted note outside a successful timing window must not steal the flick.");
                Assert.That(SticksPlayfield.IsEligibleFlickTarget(HitResult.Great, 20.01f, 20), Is.False, "A wrong-angle note must not steal the flick.");
            });
        }

        [Test]
        public void TestEveryObjectTypeUsesItsScoredHeadTimingWindow()
        {
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var controlPoints = new ControlPointInfo();
            SticksHitObject[] objects =
            {
                new SticksFlick { StartTime = 1000, Angle = 45 },
                new SticksSlider { StartTime = 1000, Duration = 1000, Angle = 45, ArcAngle = 90 },
                new SticksHold { StartTime = 1000, Duration = 1000, Angle = 45 },
            };

            foreach (SticksHitObject hitObject in objects)
                hitObject.ApplyDefaults(controlPoints, difficulty);

            Assert.Multiple(() =>
            {
                foreach (SticksHitObject hitObject in objects)
                {
                    Assert.That(SticksPlayfield.HeadTimingResultFor(hitObject, 20).IsHit(), Is.True,
                        $"{hitObject.GetType().Name} must accept a human input slightly off the exact beat.");
                    Assert.That(SticksPlayfield.HeadTimingResultFor(hitObject, 250).IsHit(), Is.False,
                        $"{hitObject.GetType().Name} must still respect its scored head timing window.");
                }
            });
        }

        [Test]
        public void TestFlickTargetPrefersEarlierEligibleHead()
        {
            var earlier = new SticksPlayfield.FlickTarget(1000, 0, 20);
            var later = new SticksPlayfield.FlickTarget(1200, 5, 20);

            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.IsBetterFlickTarget(earlier, later, 1175, 5), Is.True);
                Assert.That(SticksPlayfield.IsBetterFlickTarget(later, earlier, 1175, 5), Is.False);
            });
        }

        [Test]
        public void TestSimultaneousFlickTargetUsesClosestAngle()
        {
            var closerAngle = new SticksPlayfield.FlickTarget(1000, 5, 20);
            var fartherAngle = new SticksPlayfield.FlickTarget(1000, 15, 20);

            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.IsBetterFlickTarget(closerAngle, fartherAngle, 1000, 0), Is.True);
                Assert.That(SticksPlayfield.IsBetterFlickTarget(fartherAngle, closerAngle, 1000, 0), Is.False);
            });
        }

        [Test]
        public void TestModernPerStickNoteLockBoundary()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.IsEarlierHeadBlocking(999.99, 1100, 1000), Is.True,
                    "A later matching note must not be hit before the skipped note begins.");
                Assert.That(SticksPlayfield.IsEarlierHeadBlocking(1000, 1100, 1000), Is.False,
                    "At the skipped note's start, modern note lock allows the later note and force-misses the skipped one.");
                Assert.That(SticksPlayfield.IsEarlierHeadBlocking(1050, 1100, 1000), Is.False);
                Assert.That(SticksPlayfield.IsEarlierHeadBlocking(999.99, 1000, 1000), Is.False,
                    "Simultaneous heads must not block each other.");
                Assert.That(SticksPlayfield.IsEarlierHeadBlocking(999.99, 1000, 1100), Is.False,
                    "Only a head preceding the selected target can block it.");
            });
        }

        [Test]
        public void TestDifficultyAdjustLeavesCircleSizeAnglesUntouchedByDefault()
        {
            var flick = new SticksFlick();
            flick.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty { CircleSize = 3 });

            var mod = new SticksModDifficultyAdjust
            {
                SpeedChange = { Value = 1.25 },
            };

            mod.ApplyToHitObject(flick);

            Assert.Multiple(() =>
            {
                Assert.That(mod.PrimaryHitAngle.Value, Is.Null);
                Assert.That(flick.PrimaryHitAngle, Is.EqualTo(35));
                Assert.That(flick.SecondaryHitAngle, Is.EqualTo(17.5f));
            });
        }

        [Test]
        public void TestCircleSizeControlsDefaultHitAngles()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksHitObject.HitAngleForCircleSize(0), Is.EqualTo(45));
                Assert.That(SticksHitObject.HitAngleForCircleSize(3), Is.EqualTo(35));
                Assert.That(SticksHitObject.HitAngleForCircleSize(4), Is.EqualTo(27.5f));
                Assert.That(SticksHitObject.HitAngleForCircleSize(5), Is.EqualTo(22.5f));
                Assert.That(SticksHitObject.HitAngleForCircleSize(5.4f), Is.EqualTo(20));
                Assert.That(SticksHitObject.HitAngleForCircleSize(10), Is.EqualTo(15));
            });

            float previous = SticksHitObject.HitAngleForCircleSize(0);

            for (float circleSize = 0.05f; circleSize <= 10; circleSize += 0.05f)
            {
                float current = SticksHitObject.HitAngleForCircleSize(circleSize);
                Assert.That(current, Is.LessThan(previous), $"CS {circleSize} should produce a tighter angle than the preceding step.");
                previous = current;
            }

            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
            };

            slider.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty
            {
                CircleSize = 4,
                SliderTickRate = 1,
            });

            Assert.Multiple(() =>
            {
                Assert.That(slider.PrimaryHitAngle, Is.EqualTo(27.5f).Within(0.0001f));
                Assert.That(slider.SecondaryHitAngle, Is.EqualTo(13.75f).Within(0.0001f));
                Assert.That(slider.NestedHitObjects.Cast<SticksHitObject>(), Has.All.Matches<SticksHitObject>(nested =>
                    Math.Abs(nested.PrimaryHitAngle - 27.5f) < 0.0001f && Math.Abs(nested.SecondaryHitAngle - 13.75f) < 0.0001f));
            });
        }

        [Test]
        public void TestEasyUsesDifficultyValuesWithoutChangingApproachRate()
        {
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = 5,
                OverallDifficulty = 8,
                DrainRate = 6,
                ApproachRate = 7,
            };

            new SticksModEasy().ApplyToDifficulty(difficulty);

            Assert.Multiple(() =>
            {
                Assert.That(difficulty.CircleSize, Is.EqualTo(2.5f));
                Assert.That(difficulty.OverallDifficulty, Is.EqualTo(4));
                Assert.That(difficulty.DrainRate, Is.EqualTo(3));
                Assert.That(difficulty.ApproachRate, Is.EqualTo(7));
                Assert.That(SticksHitObject.HitAngleForCircleSize(difficulty.CircleSize), Is.EqualTo(36.66667f).Within(0.0001f));
            });
        }

        [Test]
        public void TestPersistentApproachRateOverridesMapForDisplay()
        {
            var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
            };
            slider.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty { ApproachRate = 10 });

            Assert.That(config.Get<float>(SticksRulesetSetting.ApproachRate), Is.EqualTo(7.5f));
            Assert.Multiple(() =>
            {
                Assert.That(SticksHitObject.ApproachDurationFor(0), Is.EqualTo(1800));
                Assert.That(SticksHitObject.ApproachDurationFor(5), Is.EqualTo(1200));
                Assert.That(SticksHitObject.ApproachDurationFor(10), Is.EqualTo(450));
                Assert.That(SticksHitObject.ApproachDurationFor(11), Is.EqualTo(300));
                Assert.That(SticksHitObject.ApproachDurationFor(12), Is.EqualTo(150));
            });

            config.SetValue(SticksRulesetSetting.ApproachRate, 20f);
            Assert.That(config.Get<float>(SticksRulesetSetting.ApproachRate), Is.EqualTo(12), "The player AR control should expose values through AR12 and clamp there.");

            config.SetValue(SticksRulesetSetting.ApproachRate, 8f);
            slider.ApplyPlayerApproachRate(config.Get<float>(SticksRulesetSetting.ApproachRate));

            Assert.Multiple(() =>
            {
                Assert.That(config.Get<float>(SticksRulesetSetting.ApproachRate), Is.EqualTo(8));
                Assert.That(slider.ApproachDuration, Is.EqualTo(750).Within(0.001));
                Assert.That(slider.NestedHitObjects.Cast<SticksHitObject>(), Has.All.Matches<SticksHitObject>(nested =>
                    Math.Abs(nested.ApproachDuration - 750) < 0.001));
            });
        }

        [Test]
        public void TestPersistentFlickActivationRangeAndDerivedRecharge()
        {
            var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);

            Assert.Multiple(() =>
            {
                Assert.That(config.Get<float>(SticksRulesetSetting.FlickActivationThreshold), Is.EqualTo(0.95f));
                Assert.That(SticksInputTracker.RechargeThresholdFor(
                    config.Get<float>(SticksRulesetSetting.FlickActivationThreshold)), Is.EqualTo(0.65f).Within(0.0001));
            });

            config.SetValue(SticksRulesetSetting.FlickActivationThreshold, 0.5f);
            Assert.That(config.Get<float>(SticksRulesetSetting.FlickActivationThreshold), Is.EqualTo(0.85f));

            config.SetValue(SticksRulesetSetting.FlickActivationThreshold, 2f);
            Assert.That(config.Get<float>(SticksRulesetSetting.FlickActivationThreshold), Is.EqualTo(1f));
        }

        [Test]
        public void TestFlickThresholdLockedUntilAllRecordersDisposed()
        {
            var scheduler = new Scheduler();
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var threshold = config.GetBindable<float>(SticksRulesetSetting.FlickActivationThreshold);
            threshold.Value = 0.87f;
            using var first = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));
            Assert.That(threshold.Disabled, Is.True);
            Assert.Throws<InvalidOperationException>(() => threshold.Value = 0.99f);

            using var retry = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));
            first.Dispose();
            Assert.That(threshold.Disabled, Is.True, "Disposing the previous play must not unlock its retry.");
            retry.Dispose();
            Assert.That(threshold.Disabled, Is.False);
            Assert.That(threshold.Value, Is.EqualTo(0.87f));
            threshold.Value = 0.99f;
            using var nextPlay = config.LockFlickActivationThreshold(scheduler);
            Assert.That(threshold.Value, Is.EqualTo(0.99f));
            Assert.That(threshold.Disabled, Is.True);
        }

        [Test]
        public void TestFlickThresholdRetryCleanupIsIdempotent()
        {
            var scheduler = new Scheduler();
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var threshold = config.GetBindable<float>(SticksRulesetSetting.FlickActivationThreshold);
            threshold.Value = 0.87f;
            using var first = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));
            using var retry = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));
            first.Dispose();
            first.Dispose();
            Assert.That(threshold.Disabled, Is.True, "Repeated cleanup must not release the retry's lock.");
            retry.Dispose();
            retry.Dispose();
            Assert.That(threshold.Disabled, Is.False);
            using var nextPlay = config.LockFlickActivationThreshold(scheduler);
            Assert.That(threshold.Disabled, Is.True, "Later plays must still lock the preference.");
            Assert.That(threshold.Value, Is.EqualTo(0.87f));
        }

        [Test]
        public void TestBackgroundThresholdReleaseRunsOnUpdateThreadAndPreservesPendingRetry()
        {
            var scheduler = new Scheduler();
            int updateThread = Environment.CurrentManagedThreadId;
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var threshold = config.GetBindable<float>(SticksRulesetSetting.FlickActivationThreshold);
            var notificationThreads = new List<int>();
            threshold.BindDisabledChanged(_ => notificationThreads.Add(Environment.CurrentManagedThreadId));
            using var first = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));

            Task.Run(() =>
            {
                first.Dispose();
                first.Dispose();
            }).GetAwaiter().GetResult();
            Assert.That(threshold.Disabled, Is.True, "Background cleanup must not notify a loaded settings control.");

            using var retry = new SticksReplayRecorder(new Score(), new SticksPlayfield(), config.LockFlickActivationThreshold(scheduler));
            scheduler.Update();
            Assert.That(threshold.Disabled, Is.True, "The queued release belongs to the first play, not its retry.");
            Task.Run(retry.Dispose).GetAwaiter().GetResult();
            Assert.That(threshold.Disabled, Is.True);
            scheduler.Update();
            Assert.That(threshold.Disabled, Is.False);
            Assert.That(notificationThreads, Is.EqualTo(new[] { updateThread, updateThread }));
            threshold.Value = 0.9f;
            Assert.That(threshold.Value, Is.EqualTo(0.9f));
        }

        [Test]
        public void TestFlickThresholdLockPreservesExistingDisabledState()
        {
            var scheduler = new Scheduler();
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var threshold = config.GetBindable<float>(SticksRulesetSetting.FlickActivationThreshold);
            threshold.Disabled = true;
            using (config.LockFlickActivationThreshold(scheduler))
                Assert.That(threshold.Disabled, Is.True);
            Assert.That(threshold.Disabled, Is.True);
        }

        [Test]
        public void TestReplayThresholdOverridesViewerWithoutChangingPreference()
        {
            var replay = new Replay();
            replay.Frames.Add(new SticksReplayFrame(1000, Vector2.UnitX * 0.9f, Vector2.Zero));
            var provider = new SticksReplayInputProvider();
            var playfield = new SticksPlayfield(provider) { FlickActivationThreshold = 0.99f };

            var handler = new SticksFramedReplayInputHandler(replay, provider, flickActivationThreshold: 0.87f);
            handler.SetFrameFromTime(900);
            handler.CollectPendingInputs(new List<IInput>());
            Assert.That(playfield.FlickActivationThreshold, Is.EqualTo(0.87f));
            Assert.That(playfield.RechargeThreshold, Is.EqualTo(0.57f).Within(0.0001));
            provider.Deactivate();
            Assert.That(playfield.FlickActivationThreshold, Is.EqualTo(0.99f));

            var oldHandler = new SticksFramedReplayInputHandler(replay, provider);
            oldHandler.SetFrameFromTime(900);
            oldHandler.CollectPendingInputs(new List<IInput>());
            Assert.That(playfield.FlickActivationThreshold, Is.EqualTo(0.95f));
            provider.Deactivate();
            Assert.That(playfield.FlickActivationThreshold, Is.EqualTo(0.99f));
        }

        [Test]
        public void TestRelaxRemembersDirectionAndGeneratesFreshGesturesWithoutNeutral()
        {
            float sliderCutoff = SticksInputTracker.RechargeThresholdFor(SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD);
            Vector2 direction = SticksPlayfield.RememberRelaxDirection(Vector2.Zero, new Vector2(0.8f, 0.8f), sliderCutoff);
            Vector2 unchangedBelowSliderCutoff = SticksPlayfield.RememberRelaxDirection(direction, new Vector2(0.6f, 0), sliderCutoff);
            Vector2 unchangedAtSliderCutoff = SticksPlayfield.RememberRelaxDirection(direction, new Vector2(sliderCutoff, 0), sliderCutoff);
            Vector2 changedAboveSliderCutoff = SticksPlayfield.RememberRelaxDirection(direction, new Vector2(sliderCutoff + 0.01f, 0), sliderCutoff);
            Vector2 directionLineEndpoint = SticksPlayfield.RelaxDirectionEndpoint(Vector2.UnitX, StickSide.Left);
            direction = SticksPlayfield.RememberRelaxDirection(unchangedBelowSliderCutoff, Vector2.Zero, sliderCutoff);
            var input = new SticksInputTracker();
            input.UpdateRelaxDirection(StickSide.Left, direction);

            Assert.That(input.TriggerRelaxFlick(StickSide.Left, 1000), Is.True);
            SticksInputTracker.FlickEvent first = input.LastFlickFor(StickSide.Left);
            Assert.That(input.TryConsumeFlick(StickSide.Left, first.Sequence), Is.True);

            // Relax deliberately does not require the physical stick to return to neutral before
            // the next object. The player's only input is the last supplied direction.
            Assert.That(input.TriggerRelaxFlick(StickSide.Left, 1100), Is.True);
            SticksInputTracker.FlickEvent second = input.LastFlickFor(StickSide.Left);

            Assert.Multiple(() =>
            {
                Assert.That(direction.Length, Is.EqualTo(1).Within(0.0001));
                Assert.That(unchangedBelowSliderCutoff, Is.EqualTo(direction));
                Assert.That(unchangedAtSliderCutoff, Is.EqualTo(direction));
                Assert.That(changedAboveSliderCutoff, Is.EqualTo(Vector2.UnitX));
                Assert.That(directionLineEndpoint.X - SticksPlayfield.SIZE / 2,
                    Is.EqualTo(SticksPlayfield.OUTER_RADIUS * 0.25f).Within(0.0001));
                Assert.That(directionLineEndpoint.Y, Is.EqualTo(SticksPlayfield.SIZE / 2));
                Assert.That(input.VectorFor(StickSide.Left).X, Is.EqualTo(direction.X).Within(0.0001));
                Assert.That(input.VectorFor(StickSide.Left).Y, Is.EqualTo(direction.Y).Within(0.0001));
                Assert.That(input.IsBeyondRechargeBoundary(StickSide.Left), Is.True);
                Assert.That(first.Angle, Is.EqualTo(45).Within(0.0001));
                Assert.That(second.Angle, Is.EqualTo(45).Within(0.0001));
                Assert.That(second.Sequence, Is.EqualTo(first.Sequence + 1));
                Assert.That(input.TryConsumeFlick(StickSide.Left, second.Sequence), Is.True);
            });
        }

        [Test]
        public void TestStrumRequiresAimedStickAndDisablesOutwardFlicks()
        {
            var input = new SticksInputTracker { FlickGesturesEnabled = false };

            input.Update(StickSide.Left, Vector2.Zero, Vector2.Zero, 900);
            input.Update(StickSide.Left, Vector2.UnitY, Vector2.UnitY, 1000);

            Assert.That(input.SequenceFor(StickSide.Left), Is.Zero,
                "Moving outward must not create a note gesture while Strum is active.");
            Assert.That(input.TriggerStrum(StickSide.Right, 1000), Is.False,
                "The other trigger cannot strum a stick which has not been aimed outward.");
            Assert.That(input.TriggerStrum(StickSide.Left, 1000), Is.True);

            SticksInputTracker.FlickEvent strum = input.LastFlickFor(StickSide.Left);
            Assert.Multiple(() =>
            {
                Assert.That(strum.Sequence, Is.EqualTo(1));
                Assert.That(strum.Time, Is.EqualTo(1000));
                Assert.That(strum.Angle, Is.EqualTo(90).Within(0.001));
                Assert.That(input.TryConsumeFlick(StickSide.Left, strum.Sequence), Is.True);
            });
        }

        [Test]
        public void TestTriggerAndShoulderStrumsCanBeMixedFreely()
        {
            var trigger = new SticksStrumButtonState();
            var shoulder = new SticksStrumButtonState();

            Assert.Multiple(() =>
            {
                Assert.That(trigger.Update(false), Is.False);
                Assert.That(shoulder.Update(false), Is.False);
                Assert.That(trigger.Update(true), Is.True);
                Assert.That(shoulder.Update(true), Is.True,
                    "Pressing the shoulder while the trigger remains held must create its own strum.");
                Assert.That(trigger.Update(true), Is.False);
                Assert.That(shoulder.Update(true), Is.False);
                Assert.That(trigger.Update(false), Is.False);
                Assert.That(trigger.Update(true), Is.True,
                    "The trigger must be reusable without requiring the shoulder to be released.");
            });
        }

        [Test]
        public void TestConfigurableGameplayColoursHaveOpaqueDerivedHighlights()
        {
            var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);

            Assert.Multiple(() =>
            {
                Assert.That((Color4)config.Get<Colour4>(SticksRulesetSetting.LeftStickColour), Is.EqualTo(SticksPlayfield.LEFT_COLOUR));
                Assert.That((Color4)config.Get<Colour4>(SticksRulesetSetting.RightStickColour), Is.EqualTo(SticksPlayfield.RIGHT_COLOUR));
                Assert.That((Color4)config.Get<Colour4>(SticksRulesetSetting.OverlapColour), Is.EqualTo(SticksPlayfield.OVERLAP_COLOUR));

                Color4 highlight = SticksPlayfield.DeriveHighlight(new Color4(0.2f, 0.4f, 0.8f, 0.2f));
                Assert.That(highlight.R, Is.GreaterThan(0.2f));
                Assert.That(highlight.G, Is.GreaterThan(0.4f));
                Assert.That(highlight.B, Is.GreaterThan(0.8f));
                Assert.That(highlight.A, Is.EqualTo(1));
            });

            var playfield = new SticksPlayfield();
            var customLeft = new Color4(0.1f, 0.3f, 0.8f, 0.2f);
            var customRight = new Color4(0.9f, 0.2f, 0.1f, 0.3f);
            var customOverlap = new Color4(0.6f, 0.1f, 0.9f, 0.4f);
            playfield.SetColours(customLeft, customRight, customOverlap);
            var leftTrail = (SticksCursorTrail)typeof(SticksPlayfield).GetField("leftTrail", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(playfield)!;
            var rightTrail = (SticksCursorTrail)typeof(SticksPlayfield).GetField("rightTrail", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(playfield)!;

            Assert.Multiple(() =>
            {
                Assert.That(playfield.ColourFor(StickSide.Left), Is.EqualTo(new Color4(customLeft.R, customLeft.G, customLeft.B, 1)));
                Assert.That(playfield.ColourFor(StickSide.Right), Is.EqualTo(new Color4(customRight.R, customRight.G, customRight.B, 1)));
                Assert.That(playfield.OverlapColour, Is.EqualTo(new Color4(customOverlap.R, customOverlap.G, customOverlap.B, 1)));
                Assert.That(leftTrail.Colour.AverageColour.SRGB, Is.EqualTo(playfield.ColourFor(StickSide.Left)));
                Assert.That(rightTrail.Colour.AverageColour.SRGB, Is.EqualTo(playfield.ColourFor(StickSide.Right)));
            });

            playfield.SetColours(SticksPlayfield.LEFT_COLOUR, SticksPlayfield.RIGHT_COLOUR, SticksPlayfield.OVERLAP_COLOUR);

            Assert.Multiple(() =>
            {
                Assert.That(leftTrail.Colour.AverageColour.SRGB, Is.EqualTo(Color4.White),
                    "The default blue trail must render its authored sprite without a second tint.");
                Assert.That(rightTrail.Colour.AverageColour.SRGB, Is.EqualTo(Color4.White),
                    "The default red trail must render its authored sprite without a second tint.");
            });

            var storedDefaultLeft = new Color4((byte)51, (byte)158, byte.MaxValue, byte.MaxValue);
            var storedDefaultRight = new Color4(byte.MaxValue, (byte)64, (byte)77, byte.MaxValue);
            playfield.SetColours(storedDefaultLeft, storedDefaultRight, SticksPlayfield.OVERLAP_COLOUR);

            Assert.Multiple(() =>
            {
                Assert.That(leftTrail.Colour.AverageColour.SRGB, Is.EqualTo(Color4.White),
                    "An 8-bit settings round-trip must still select the authored blue trail.");
                Assert.That(rightTrail.Colour.AverageColour.SRGB, Is.EqualTo(Color4.White),
                    "An 8-bit settings round-trip must still select the authored red trail.");
            });
        }

        [Test]
        public void TestCenterOutTimingAndCursorThresholds()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.CenterOutProgressAt(-200, 1000, 1200), Is.Zero);
                Assert.That(SticksPlayfield.CenterOutProgressAt(400, 1000, 1200), Is.EqualTo(0.5f).Within(0.0001));
                Assert.That(SticksPlayfield.CenterOutProgressAt(1000, 1000, 1200), Is.EqualTo(1));
                // At the radius the old on/off setting always used, the cursor shows and hides where it always did.
                const float old_radius = SticksRulesetConfigManager.LEGACY_CURSOR_HIDE_RADIUS;
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.14f, true, old_radius), Is.False);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.19f, false, old_radius), Is.False);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.19f, true, old_radius), Is.True);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.21f, false, old_radius), Is.True);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.21f, true, old_radius), Is.True);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0.9f, false, old_radius), Is.True);
            });
        }

        [TestCase(0.5f)]
        [TestCase(0.08f)]
        [TestCase(SticksPlayfield.MAX_CURSOR_HIDE_RADIUS)]
        public void TestCursorHidesWithinAnyChosenRadius(float radius)
        {
            Assert.Multiple(() =>
            {
                // A hidden cursor shows only once past the radius.
                Assert.That(SticksPlayfield.CenterOutCursorVisible(radius * 0.99f, false, radius), Is.False);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(radius * 1.01f, false, radius), Is.True);
                // A shown cursor stays shown just inside it, and hides once well back inside.
                Assert.That(SticksPlayfield.CenterOutCursorVisible(radius * 0.99f, true, radius), Is.True);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(radius * 0.7f, true, radius), Is.False);
                Assert.That(SticksPlayfield.CenterOutCursorVisible(0, true, radius), Is.False);
            });
        }

        [Test]
        public void TestOldHideCenteredCursorsSettingCarriesOver()
        {
            var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            Assert.That(config.Get<float>(SticksRulesetSetting.CursorHideRadius), Is.Zero, "Off by default.");

            config.SetValue(SticksRulesetSetting.HideInactiveCursors, true);
            config.MigrateLegacySettings();
            Assert.Multiple(() =>
            {
                Assert.That(config.Get<float>(SticksRulesetSetting.CursorHideRadius), Is.EqualTo(SticksRulesetConfigManager.LEGACY_CURSOR_HIDE_RADIUS));
                Assert.That(config.Get<bool>(SticksRulesetSetting.HideInactiveCursors), Is.False, "Carried over once.");
            });

            config.SetValue(SticksRulesetSetting.CursorHideRadius, 0.45f);
            config.MigrateLegacySettings();
            Assert.That(config.Get<float>(SticksRulesetSetting.CursorHideRadius), Is.EqualTo(0.45f), "A chosen radius is kept.");
        }

        [Test]
        public void TestPerspectiveKeepsHitTimingAndRushesIn()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.PerspectiveProgress(0, 4), Is.Zero, "Objects emerge from the centre.");
                Assert.That(SticksPlayfield.PerspectiveProgress(1, 4), Is.EqualTo(1), "Objects still reach the ring at their hit time.");
                Assert.That(SticksPlayfield.PerspectiveProgress(0.5f, 1), Is.EqualTo(0.5f), "No depth is the flat approach.");
                // Halfway through the approach, a note at full depth is only a fifth of the way out.
                Assert.That(SticksPlayfield.PerspectiveProgress(0.5f, 4), Is.EqualTo(0.2f).Within(0.0001));
            });

            float previous = 0, previousStep = 0;
            for (int i = 1; i <= 100; i++)
            {
                float progress = SticksPlayfield.PerspectiveProgress(i / 100f, 2.5f);
                Assert.That(progress, Is.GreaterThan(previous), "Objects never move backwards.");
                Assert.That(progress - previous, Is.GreaterThan(previousStep), "Objects speed up as they approach.");
                previousStep = progress - previous;
                previous = progress;
            }
        }

        [TestCase(0, 20, 0, 20, 350, 20)]
        [TestCase(355, 20, 5, 20, 355, 10)]
        [TestCase(20, 30, 30, 10, 25, 10)]
        public void TestSimultaneousCenterOutNotesFindAngularOverlap(
            float firstAngle,
            float firstSpan,
            float secondAngle,
            float secondSpan,
            float expectedStart,
            float expectedSpan)
        {
            bool overlaps = SticksCenterOutNoteOverlapLayer.TryGetAngularOverlap(
                firstAngle,
                firstSpan,
                secondAngle,
                secondSpan,
                out float start,
                out float span,
                out _,
                out _);

            Assert.Multiple(() =>
            {
                Assert.That(overlaps, Is.True);
                Assert.That(start, Is.EqualTo(expectedStart).Within(0.001));
                Assert.That(span, Is.EqualTo(expectedSpan).Within(0.001));
            });
        }

        [Test]
        public void TestSeparatedCenterOutNotesHaveNoAngularOverlap()
        {
            Assert.That(SticksCenterOutNoteOverlapLayer.TryGetAngularOverlap(
                0,
                20,
                30,
                20,
                out _,
                out _,
                out _,
                out _), Is.False);
        }

        [Test]
        public void TestAutoplayControlsBothSticksAndTracksSliders()
        {
            var beatmap = new Beatmap<SticksHitObject>();
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
            beatmap.HitObjects.Add(new SticksFlick
            {
                StartTime = 1000,
                Side = StickSide.Left,
                Angle = 0,
            });
            beatmap.HitObjects.Add(new SticksFlick
            {
                StartTime = 1000,
                Side = StickSide.Right,
                Angle = 90,
            });

            var slider = new SticksSlider
            {
                StartTime = 2000,
                Duration = 1000,
                Side = StickSide.Left,
                Angle = 0,
                ArcAngle = 90,
            };
            slider.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);
            beatmap.HitObjects.Add(slider);

            var hold = new SticksHold
            {
                StartTime = 4000,
                Duration = 1000,
                Side = StickSide.Right,
                Angle = 180,
            };
            hold.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);
            beatmap.HitObjects.Add(hold);

            SticksReplayFrame[] frames = new SticksAutoGenerator(beatmap).Generate().Frames.Cast<SticksReplayFrame>().ToArray();
            SticksReplayFrame beforeChord = frames.Single(frame => frame.Time == 999);
            SticksReplayFrame chord = frames.Single(frame => frame.Time == 1000);
            SticksReplayFrame beforeSlider = frames.Single(frame => frame.Time == 1999);
            SticksReplayFrame sliderHead = frames.Single(frame => frame.Time == 2000);
            SticksReplayFrame middleTick = frames.Single(frame => frame.Time == 2500);
            SticksReplayFrame beforeHold = frames.Single(frame => frame.Time == 3999);
            SticksReplayFrame holdHead = frames.Single(frame => frame.Time == 4000);
            SticksReplayFrame holdTail = frames.Single(frame => frame.Time == 5000);
            SticksReplayFrame afterHold = frames.Single(frame => frame.Time == 5030);

            Assert.Multiple(() =>
            {
                Assert.That(beforeChord.LeftStick, Is.EqualTo(osuTK.Vector2.Zero));
                Assert.That(beforeChord.RightStick, Is.EqualTo(osuTK.Vector2.Zero));
                Assert.That(chord.LeftStick.X, Is.EqualTo(1).Within(0.001));
                Assert.That(chord.LeftStick.Y, Is.EqualTo(0).Within(0.001));
                Assert.That(chord.RightStick.X, Is.EqualTo(0).Within(0.001));
                Assert.That(chord.RightStick.Y, Is.EqualTo(1).Within(0.001));
                Assert.That(beforeSlider.LeftStick, Is.EqualTo(osuTK.Vector2.Zero));
                Assert.That(sliderHead.LeftStick.X, Is.EqualTo(1).Within(0.001));
                Assert.That(middleTick.LeftStick.Length, Is.EqualTo(1).Within(0.001));
                Assert.That(System.Math.Atan2(middleTick.LeftStick.Y, middleTick.LeftStick.X) * 180 / System.Math.PI, Is.EqualTo(45).Within(0.1));
                Assert.That(beforeHold.RightStick, Is.EqualTo(Vector2.Zero));
                Assert.That(holdHead.RightStick.X, Is.EqualTo(-1).Within(0.001));
                Assert.That(holdHead.RightStick.Y, Is.EqualTo(0).Within(0.001));
                Assert.That(holdTail.RightStick.X, Is.EqualTo(-1).Within(0.001));
                Assert.That(afterHold.RightStick, Is.EqualTo(Vector2.Zero));
            });
        }

        [Test]
        public void TestReplayInputProviderPreservesEveryUpdateWithoutRateLimiting()
        {
            var provider = new SticksReplayInputProvider();

            for (int i = 0; i < 1000; i++)
                provider.Update(new osuTK.Vector2(i / 1000f, 0), new osuTK.Vector2(0, -i / 1000f));

            (osuTK.Vector2 left, osuTK.Vector2 right) = provider.Snapshot();

            Assert.Multiple(() =>
            {
                Assert.That(provider.Active, Is.True);
                Assert.That(left.X, Is.EqualTo(0.999f).Within(0.0001));
                Assert.That(right.Y, Is.EqualTo(-0.999f).Within(0.0001));
            });
        }

        [Test]
        public void TestReplayInputProviderDoesNotRetainAutoplayPositionAfterDeactivation()
        {
            var provider = new SticksReplayInputProvider();
            provider.Update(Vector2.UnitX, -Vector2.UnitY);

            provider.Deactivate();
            (Vector2 left, Vector2 right) = provider.Snapshot();

            Assert.Multiple(() =>
            {
                Assert.That(provider.Active, Is.False);
                Assert.That(left, Is.EqualTo(Vector2.Zero));
                Assert.That(right, Is.EqualTo(Vector2.Zero));
            });

            provider.Update(Vector2.UnitY, Vector2.UnitX);
            Assert.That(provider.Active, Is.True, "A subsequently attached replay must still be able to provide input.");
        }

        [Test]
        public void TestDisabledClickButtonsFilteredInReplayExceptForStrumActions()
        {
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            using var playfield = new SticksPlayfield();
            playfield.BindClickButtons(config);
            foreach (string field in new[] { "leftShoulderPressed", "rightShoulderPressed", "leftStickPressed", "rightStickPressed" })
                setPrivateField(playfield, field, true);
            setPrivateField(playfield, "leftTrigger", 1f);
            setPrivateField(playfield, "rightTrigger", 1f);
            using var recorder = new SticksReplayRecorder(new Score(), playfield);
            var capture = typeof(SticksReplayRecorder).GetMethod("captureFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
            bool[] sample()
            {
                var frame = (SticksReplayFrame)capture.Invoke(recorder, new object[] { 1234d })!;
                return new[] { frame.LeftShoulder, frame.LeftTrigger, frame.LeftStickButton, frame.RightShoulder, frame.RightTrigger, frame.RightStickButton };
            }

            var preferences = new[] { SticksRulesetSetting.ClickL1, SticksRulesetSetting.ClickL2, SticksRulesetSetting.ClickL3,
                SticksRulesetSetting.ClickR1, SticksRulesetSetting.ClickR2, SticksRulesetSetting.ClickR3 };
            for (int mask = 0; mask < 64; mask++)
            {
                bool[] enabled = Enumerable.Range(0, 6).Select(i => (mask & (1 << i)) != 0).ToArray();
                for (int i = 0; i < preferences.Length; i++)
                    config.SetValue(preferences[i], enabled[i]);
                playfield.StrumMode = false;
                Assert.That(sample(), Is.EqualTo(enabled));
                playfield.StrumMode = true;
                Assert.That(sample(), Is.EqualTo(new[] { true, true, enabled[2], true, true, enabled[5] }));
            }
        }

        [Test]
        public void TestReplayRecorderCapturesBothPhysicalSticksWithoutDistanceRemapping()
        {
            var playfield = new SticksPlayfield
            {
                PhysicalStickDistanceAtGameEdge = 0.8f,
            };
            setPrivateField(playfield, "leftX", 0.8f);
            setPrivateField(playfield, "leftY", -0.25f);
            setPrivateField(playfield, "rightX", -0.6f);
            setPrivateField(playfield, "rightY", 0.75f);
            setPrivateField(playfield, "leftTrigger", 1f);
            setPrivateField(playfield, "rightShoulderPressed", true);

            var recorder = new SticksReplayRecorder(new Score(), playfield);
            var frame = (SticksReplayFrame)typeof(SticksReplayRecorder)
                                               .GetMethod("captureFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
                                               .Invoke(recorder, new object[] { 1234d })!;

            Assert.Multiple(() =>
            {
                Assert.That(frame.Time, Is.EqualTo(1234));
                Assert.That(frame.LeftStick, Is.EqualTo(SticksStickResponse.FromRaw(new Vector2(0.8f, -0.25f))),
                    "Replay capture must store stick units; playback applies the 80% distance mapping once.");
                Assert.That(frame.RightStick, Is.EqualTo(new Vector2(-0.6f, 0.75f)), "Stick units are the real position this far out.");
                Assert.That(frame.LeftTrigger, Is.True);
                Assert.That(frame.RightTrigger, Is.False);
                Assert.That(frame.LeftShoulder, Is.False);
                Assert.That(frame.RightShoulder, Is.True);
                Assert.That(playfield.PhysicalStickVector(StickSide.Left), Is.EqualTo(frame.LeftStick));
                Assert.That(playfield.PhysicalStickVector(StickSide.Right), Is.EqualTo(frame.RightStick));
            });
        }

        [Test]
        public void TestReplayLegacyBridgeRoundTripsAllFourAxes()
        {
            const float q15_tolerance = 1f / short.MaxValue + 0.000001f;
            var beatmap = new Beatmap();
            var positions = new[]
            {
                (Left: Vector2.Zero, Right: Vector2.Zero),
                (Left: new Vector2(-1, 1), Right: new Vector2(1, -1)),
                (Left: new Vector2(0.8f, -0.25f), Right: new Vector2(-0.61234f, 0.73456f)),
            };

            foreach ((Vector2 left, Vector2 right) in positions)
            {
                var original = new SticksReplayFrame(1234, left, right);
                LegacyReplayFrame legacy = original.ToLegacy(beatmap);
                var restored = new SticksReplayFrame();
                restored.FromLegacy(legacy, beatmap);

                Assert.Multiple(() =>
                {
                    Assert.That(legacy.ButtonState, Is.Not.EqualTo((ReplayButtonState)int.MinValue),
                        "The legacy parser intentionally rejects int.MinValue.");
                    Assert.That(restored.LeftStick, Is.EqualTo(left));
                    Assert.That(restored.RightStick.X, Is.EqualTo(right.X).Within(q15_tolerance));
                    Assert.That(restored.RightStick.Y, Is.EqualTo(right.Y).Within(q15_tolerance));
                });
            }

            var oldNeutralFrame = new LegacyReplayFrame(2000, 0.25f, -0.5f, ReplayButtonState.None);
            var decodedOldFrame = new SticksReplayFrame();
            decodedOldFrame.FromLegacy(oldNeutralFrame, beatmap);
            Assert.That(decodedOldFrame.RightStick, Is.EqualTo(Vector2.Zero));
        }

        [Test]
        public void TestReplayPlaybackInterpolatesSafeAnaloguePaths()
        {
            var replay = new Replay
            {
                Frames = new List<ReplayFrame>
                {
                    new SticksReplayFrame(0, Vector2.UnitX, -Vector2.UnitY),
                    new SticksReplayFrame(1000, Vector2.UnitY, Vector2.UnitX),
                },
            };
            var provider = new SticksReplayInputProvider();
            var handler = new SticksFramedReplayInputHandler(replay, provider);

            Assert.That(handler.SetFrameFromTime(-100), Is.EqualTo(-100));
            handler.CollectPendingInputs(new List<IInput>());
            Assert.That(provider.Snapshot(), Is.EqualTo((Vector2.UnitX, -Vector2.UnitY)),
                "Pre-first playback must preserve the replay's initial controller state.");

            Assert.That(handler.SetFrameFromTime(0), Is.EqualTo(0));
            Assert.That(handler.SetFrameFromTime(250), Is.EqualTo(250));
            handler.CollectPendingInputs(new List<IInput>());
            (Vector2 left, Vector2 right) = provider.Snapshot();

            Assert.Multiple(() =>
            {
                Assert.That(left.Length, Is.EqualTo(1).Within(0.0001));
                Assert.That(SticksHitObject.NormaliseAngle(System.MathF.Atan2(left.Y, left.X) * 180 / System.MathF.PI), Is.EqualTo(22.5f).Within(0.001));
                Assert.That(right.Length, Is.EqualTo(1).Within(0.0001));
                Assert.That(System.MathF.Atan2(right.Y, right.X) * 180 / System.MathF.PI, Is.EqualTo(-67.5f).Within(0.001));
            });

            Assert.That(handler.SetFrameFromTime(1000), Is.EqualTo(1000));
            handler.CollectPendingInputs(new List<IInput>());
            (left, right) = provider.Snapshot();

            Assert.Multiple(() =>
            {
                Assert.That(left, Is.EqualTo(Vector2.UnitY));
                Assert.That(right, Is.EqualTo(Vector2.UnitX));
            });
        }

        [Test]
        public void TestReplayHeldOutAtStartDoesNotManufactureFirstFlick()
        {
            Vector2 held = Vector2.UnitX;
            var frames = new List<SticksReplayFrame>
            {
                new SticksReplayFrame(1000, held, Vector2.Zero),
                new SticksReplayFrame(1100, held, Vector2.Zero),
            };

            var originalInput = new SticksInputTracker();
            originalInput.Update(StickSide.Left, held, 1000);

            var replay = new Replay { Frames = frames.Cast<ReplayFrame>().ToList() };
            var provider = new SticksReplayInputProvider();
            var handler = new SticksFramedReplayInputHandler(replay, provider);
            var replayedInput = new SticksInputTracker();

            Assert.That(handler.SetFrameFromTime(900), Is.EqualTo(900));
            handler.CollectPendingInputs(new List<IInput>());
            replayedInput.Update(StickSide.Left, provider.Snapshot().Left, 900);

            Assert.That(handler.SetFrameFromTime(1000), Is.EqualTo(1000));
            handler.CollectPendingInputs(new List<IInput>());
            replayedInput.Update(StickSide.Left, provider.Snapshot().Left, 1000);

            Assert.Multiple(() =>
            {
                Assert.That(originalInput.SequenceFor(StickSide.Left), Is.Zero);
                Assert.That(replayedInput.SequenceFor(StickSide.Left), Is.EqualTo(originalInput.SequenceFor(StickSide.Left)),
                    "A held-out initial sample must remain unarmed in both the original play and replay.");
                Assert.That(provider.Snapshot().Left, Is.EqualTo(held));
            });
        }

        [Test]
        public void TestReplayInterpolationDefersGameplayThresholdCrossings()
        {
            Vector2 beforeFlick = Vector2.UnitX * 0.75f;
            Vector2 flick = Vector2.UnitX * 0.78f;
            Vector2 beforeNeutral = Vector2.UnitY * 0.7f;
            Vector2 neutral = Vector2.UnitY * 0.6f;

            // With 80% physical travel mapped to the edge, activation is at 76% physical
            // travel. Interpolation may approach it but must not activate before the end frame.
            Vector2 activationApproach = SticksFramedReplayInputHandler.InterpolateStick(beforeFlick, flick, 999, 0, 1000, 0.8f);
            Vector2 activationEndpoint = SticksFramedReplayInputHandler.InterpolateStick(beforeFlick, flick, 1000, 0, 1000, 0.8f);
            Vector2 neutralApproach = SticksFramedReplayInputHandler.InterpolateStick(beforeNeutral, neutral, 999, 0, 1000);
            Vector2 neutralEndpoint = SticksFramedReplayInputHandler.InterpolateStick(beforeNeutral, neutral, 1000, 0, 1000);
            Vector2 wideRotation = SticksFramedReplayInputHandler.InterpolateStick(Vector2.UnitX, -Vector2.UnitX, 500, 0, 1000);

            Assert.Multiple(() =>
            {
                Assert.That(SticksPlayfield.MapStickDistance(activationApproach, 0.8f).Length, Is.LessThan(SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD));
                Assert.That(SticksPlayfield.MapStickDistance(activationEndpoint, 0.8f).Length, Is.GreaterThanOrEqualTo(SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD));
                Assert.That(neutralApproach.Length, Is.GreaterThan(SticksInputTracker.RechargeThresholdFor(SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD)));
                Assert.That(neutralEndpoint.Length, Is.LessThanOrEqualTo(SticksInputTracker.RechargeThresholdFor(SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD)));
                Assert.That(wideRotation.Length, Is.EqualTo(1).Within(0.0001),
                    "A wide high-magnitude path must rotate around the edge instead of cutting through neutral.");
            });
        }

        [Test]
        public void TestReplayInterpolationFollowsSliderPathBetweenRecordedSamples()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
                Angle = 0,
                ArcAngle = 90,
            };

            foreach (double time in new[] { 1000d, 1125, 1250, 1500, 1750, 1875, 2000 })
            {
                Vector2 replayed = SticksFramedReplayInputHandler.InterpolateStick(Vector2.UnitX, Vector2.UnitY, time, 1000, 2000);
                float replayedAngle = SticksHitObject.NormaliseAngle(System.MathF.Atan2(replayed.Y, replayed.X) * 180 / System.MathF.PI);

                Assert.Multiple(() =>
                {
                    Assert.That(replayed.Length, Is.EqualTo(1).Within(0.0001), $"Magnitude at {time}");
                    Assert.That(SticksHitObject.DeltaAngle(replayedAngle, slider.AngleAt(time)), Is.Zero.Within(0.001), $"Slider angle at {time}");
                });
            }
        }

        [Test]
        public void TestPhysicalAxisChangesArePublishedAsOneCompleteReplaySample()
        {
            var playfield = new SticksPlayfield();
            int notifications = 0;
            bool reportedAsImportant = false;
            Vector2 reportedLeft = Vector2.Zero;
            Vector2 reportedRight = Vector2.Zero;

            playfield.PhysicalStickInputChanged += important =>
            {
                notifications++;
                reportedAsImportant = important;
                reportedLeft = playfield.PhysicalStickVector(StickSide.Left);
                reportedRight = playfield.PhysicalStickVector(StickSide.Right);
            };

            // Framework joystick axes are delivered independently. Neither assignment may
            // publish a half-updated vector; publication happens once in the playfield update.
            setPrivateField(playfield, "leftX", 0.9f);
            setPrivateField(playfield, "leftY", -0.35f);
            setPrivateField(playfield, "rightX", -0.65f);
            setPrivateField(playfield, "rightY", 0.35f);
            Assert.That(notifications, Is.Zero);

            typeof(SticksPlayfield).GetMethod("reportPhysicalStickInput", BindingFlags.Instance | BindingFlags.NonPublic)!
                                  .Invoke(playfield, new object[]
                                  {
                                      playfield.PhysicalStickVector(StickSide.Left),
                                      playfield.PhysicalStickVector(StickSide.Right),
                                      false,
                                      false,
                                      false,
                                      false,
                                      false,
                                      false,
                                  });

            Assert.Multiple(() =>
            {
                Assert.That(notifications, Is.EqualTo(1));
                Assert.That(reportedAsImportant, Is.True, "A flick-threshold crossing must be recorded without the 60 Hz movement limit.");
                Assert.That(reportedLeft, Is.EqualTo(new Vector2(0.9f, -0.35f)));
                Assert.That(reportedRight, Is.EqualTo(SticksStickResponse.FromRaw(new Vector2(-0.65f, 0.35f))));
            });

            typeof(SticksPlayfield).GetMethod("reportPhysicalStickInput", BindingFlags.Instance | BindingFlags.NonPublic)!
                                  .Invoke(playfield, new object[] { reportedLeft, reportedRight, false, false, false, false, false, false });
            Assert.That(notifications, Is.EqualTo(1), "An unchanged controller sample must not generate a duplicate frame.");
        }

        private static void setPrivateField<T>(object target, string name, T value) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

        [Test]
        public void TestDifficultyScalingSeparatesOrdinaryAndImpossibleFlickPatterns()
        {
            var ordinary = new List<SticksHitObject>();
            var impossible = new List<SticksHitObject>();

            for (int i = 0; i < 40; i++)
            {
                ordinary.Add(new SticksFlick
                {
                    StartTime = 1000 + i * 500,
                    Side = i % 2 == 0 ? StickSide.Left : StickSide.Right,
                    Angle = i % 2 == 0 ? 0 : 90,
                });
                impossible.Add(new SticksFlick
                {
                    StartTime = 1000 + i * 50,
                    Side = i % 2 == 0 ? StickSide.Left : StickSide.Right,
                    Angle = i % 2 == 0 ? 0 : 180,
                });
            }

            double ordinaryStars = SticksDifficultyCalculator.CalculateStarRating(ordinary);
            double impossibleStars = SticksDifficultyCalculator.CalculateStarRating(impossible);

            Assert.That(impossibleStars, Is.GreaterThan(ordinaryStars));
        }

        [Test]
        public void TestDifficultyAccountsForAngularReadingComplexity()
        {
            var crossStickClustered = new List<SticksHitObject>();
            var crossStickWide = new List<SticksHitObject>();
            var sameStickClustered = new List<SticksHitObject>();
            var sameStickWide = new List<SticksHitObject>();

            for (int i = 0; i < 40; i++)
            {
                double time = 1000 + i * 200;
                StickSide alternatingSide = i % 2 == 0 ? StickSide.Left : StickSide.Right;
                float wideAngle = i % 2 == 0 ? 0 : 180;

                crossStickClustered.Add(new SticksFlick { StartTime = time, Side = alternatingSide, Angle = 0 });
                crossStickWide.Add(new SticksFlick { StartTime = time, Side = alternatingSide, Angle = wideAngle });
                sameStickClustered.Add(new SticksFlick { StartTime = time, Side = StickSide.Left, Angle = 0 });
                sameStickWide.Add(new SticksFlick { StartTime = time, Side = StickSide.Left, Angle = wideAngle });
            }

            double crossClusteredStars = SticksDifficultyCalculator.CalculateStarRating(crossStickClustered);
            double crossWideStars = SticksDifficultyCalculator.CalculateStarRating(crossStickWide);
            double sameClusteredStars = SticksDifficultyCalculator.CalculateStarRating(sameStickClustered);
            double sameWideStars = SticksDifficultyCalculator.CalculateStarRating(sameStickWide);

            Assert.Multiple(() =>
            {
                Assert.That(crossWideStars, Is.GreaterThan(crossClusteredStars));
                Assert.That(sameWideStars, Is.GreaterThan(sameClusteredStars));
            });
        }

        [Test]
        public void TestDifficultyDoesNotTreatIsolatedChordSpreadAsPhysicalTravel()
        {
            var stackedChord = new SticksHitObject[]
            {
                new SticksFlick { StartTime = 1000, Side = StickSide.Left, Angle = 0 },
                new SticksFlick { StartTime = 1000, Side = StickSide.Right, Angle = 0 },
            };
            var wideChord = new SticksHitObject[]
            {
                new SticksFlick { StartTime = 1000, Side = StickSide.Left, Angle = 0 },
                new SticksFlick { StartTime = 1000, Side = StickSide.Right, Angle = 180 },
            };

            Assert.That(SticksDifficultyCalculator.CalculateStarRating(wideChord),
                Is.EqualTo(SticksDifficultyCalculator.CalculateStarRating(stackedChord)).Within(0.0000001));
        }

        [Test]
        public void TestVeryFastSliderRemainsHighDifficultyAfterCalibration()
        {
            double fastStars = SticksDifficultyCalculator.CalculateStarRating(new[]
            {
                new SticksSlider
                {
                    StartTime = 1000,
                    Duration = 500,
                    Side = StickSide.Left,
                    Angle = 0,
                    ArcAngle = 270,
                },
            });
            double slowStars = SticksDifficultyCalculator.CalculateStarRating(new[]
            {
                new SticksSlider
                {
                    StartTime = 1000,
                    Duration = 2000,
                    Side = StickSide.Left,
                    Angle = 0,
                    ArcAngle = 270,
                },
            });

            Assert.That(fastStars, Is.GreaterThan(slowStars));
        }

        [Test]
        public void TestSliderDrawableCanBeConstructed()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 500,
                Angle = 30,
                ArcAngle = 90,
                Side = StickSide.Left,
            };

            Assert.That(() => new DrawableSticksSlider(slider), Throws.Nothing);
        }

        [Test]
        public void TestSliderContactEffectCanActivateFromZeroAlpha()
        {
            var effect = new SticksSliderContactEffect(Color4.White, 0)
            {
                Alpha = 0,
            };
            var halo = (CircularProgress)typeof(SticksSliderContactEffect)
                                          .GetField("halo", BindingFlags.Instance | BindingFlags.NonPublic)!
                                          .GetValue(effect)!;

            Assert.That(effect.AlwaysPresent, Is.False,
                "Invisible contact effects should sleep until their owning duration object activates them.");

            effect.SetState(true, 1000, 30, 20, Color4.White);
            Assert.Multiple(() =>
            {
                Assert.That(effect.Alpha, Is.GreaterThan(0),
                    "Activation must wake the sleeping effect so its smoothing can begin immediately.");
                Assert.That(halo.Progress, Is.EqualTo(20f / 360).Within(0.0001),
                    "The first activation must initialise the requested arc instead of rendering a zero-length cap at the top of the circle.");
                Assert.That(halo.Rotation, Is.EqualTo(110).Within(0.001));
            });
        }

        [TestCase(15f)]
        [TestCase(20f)]
        [TestCase(35f)]
        public void TestContactEffectsMatchHitArcWidth(float hitSpan)
        {
            Assert.That(SticksSliderContactEffect.ContactSpanFor(hitSpan), Is.EqualTo(hitSpan));
        }

        [Test]
        public void TestHoldHeadRemainsVisibleForEntireDuration()
        {
            Assert.Multiple(() =>
            {
                Assert.That(DrawableSticksHold.HeadMarkerAlphaAt(900, 2000), Is.EqualTo(1));
                Assert.That(DrawableSticksHold.HeadMarkerAlphaAt(1000, 2000), Is.EqualTo(1));
                Assert.That(DrawableSticksHold.HeadMarkerAlphaAt(1121, 2000), Is.EqualTo(1), "Hitting the head must not remove the hold's base arc.");
                Assert.That(DrawableSticksHold.HeadMarkerAlphaAt(1999, 2000), Is.EqualTo(1));
                Assert.That(DrawableSticksHold.HeadMarkerAlphaAt(2001, 2000), Is.Zero);
            });
        }

        [Test]
        public void TestSliderHeadIndicatesInitialDirection()
        {
            var clockwise = new SticksSlider { Angle = 30, ArcAngle = 90, PrimaryHitAngle = 20 };
            var counterClockwise = new SticksSlider { Angle = 30, ArcAngle = -90, PrimaryHitAngle = 20 };
            var clockwiseMarker = new SticksSliderHeadMarker(clockwise.Side, clockwise.InitialDirection, Color4.White);
            var counterClockwiseMarker = new SticksSliderHeadMarker(counterClockwise.Side, counterClockwise.InitialDirection, Color4.White);

            Assert.Multiple(() =>
            {
                Assert.That(clockwise.InitialDirection, Is.EqualTo(1));
                Assert.That(counterClockwise.InitialDirection, Is.EqualTo(-1));
                Assert.That(clockwiseMarker.Direction, Is.EqualTo(1));
                Assert.That(counterClockwiseMarker.Direction, Is.EqualTo(-1));
            });
        }

        [Test]
        public void TestSliderRepeatDrawableUsesPostReversalDirection()
        {
            var repeat = new SticksSliderRepeat
            {
                Angle = 45,
                DirectionAfter = -1,
                PrimaryHitAngle = 20,
                SecondaryHitAngle = 20,
            };

            Assert.Multiple(() =>
            {
                Assert.That(repeat.DirectionAfter, Is.EqualTo(-1));
                Assert.That(() => new DrawableSticksSliderRepeat(repeat), Throws.Nothing);
                Assert.That(SticksSliderRepeat.IsAngleInRange(20, repeat.PrimaryHitAngle, repeat.SecondaryHitAngle), Is.True);
            });
        }

        [Test]
        public void TestSliderExtensionDrawableUsesContinuingDirection()
        {
            var extension = new SticksSliderExtension
            {
                StartTime = 2000,
                SliderStartTime = 1000,
                LoopDuration = 1000,
                Direction = 1,
                Side = StickSide.Left,
                Angle = 30,
            };

            Assert.Multiple(() =>
            {
                Assert.That(extension.PreemptDuration, Is.EqualTo(2200));
                Assert.That(() => new DrawableSticksSliderExtension(extension), Throws.Nothing);
            });
        }

        [Test]
        public void TestNotesSortAboveSliderBodies()
        {
            var container = new TestSticksHitObjectContainer();
            var slider = new DrawableSticksSlider(new SticksSlider { StartTime = 1000, Duration = 1000 });
            var hold = new DrawableSticksHold(new SticksHold { StartTime = 1000, Duration = 1000 });
            var flick = new DrawableSticksFlick(new SticksFlick { StartTime = 1500 });

            Assert.Multiple(() =>
            {
                Assert.That(container.CompareForTest(flick, slider), Is.GreaterThan(0));
                Assert.That(container.CompareForTest(slider, flick), Is.LessThan(0));
                Assert.That(container.CompareForTest(flick, hold), Is.GreaterThan(0));
                Assert.That(container.CompareForTest(hold, flick), Is.LessThan(0));
            });
        }

        [TestCase(0, HitResult.Great)]
        [TestCase(10, HitResult.Great)]
        [TestCase(10.01f, HitResult.Ok)]
        [TestCase(15, HitResult.Ok)]
        [TestCase(15.01f, HitResult.Miss)]
        public void TestArcAngleGrading(float error, HitResult expected)
        {
            Assert.That(new SticksFlick().ResultForCurrentAngleError(error), Is.EqualTo(expected));
        }

        [Test]
        public void TestSliderUsesIndependentStandardStyleCheckpoints()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
            };

            Assert.Multiple(() =>
            {
                Assert.That(slider.CreateJudgement().MaxResult, Is.EqualTo(HitResult.IgnoreHit));
                Assert.That(new SticksSliderTailJudgement().MaxResult, Is.EqualTo(HitResult.SliderTailHit));
                Assert.That(new SticksSliderTailJudgement().MinResult, Is.EqualTo(HitResult.IgnoreMiss));
                Assert.That(new SticksSliderTickJudgement().MaxResult, Is.EqualTo(HitResult.LargeTickHit));
                Assert.That(new SticksSliderTickJudgement().MinResult, Is.EqualTo(HitResult.LargeTickMiss));
                Assert.That(new SticksSliderRepeatJudgement().MaxResult, Is.EqualTo(HitResult.LargeTickHit));
                Assert.That(new SticksSliderRepeatJudgement().MinResult, Is.EqualTo(HitResult.LargeTickMiss));
                Assert.That(SticksSliderRepeat.IsAngleInRange(SticksHitObject.PRECISE_HALF_ANGLE + 1), Is.True);
                Assert.That(SticksSliderRepeat.IsAngleInRange(SticksHitObject.LENIENT_HALF_ANGLE), Is.True);
                Assert.That(SticksSliderRepeat.IsAngleInRange(SticksHitObject.LENIENT_HALF_ANGLE + 0.01f), Is.False);
            });
        }

        [Test]
        public void TestEditorSliderHeadSampleCrossing()
        {
            Assert.Multiple(() =>
            {
                Assert.That(DrawableSticksSlider.CrossedStartTime(999, 1000, 1000), Is.True);
                Assert.That(DrawableSticksSlider.CrossedStartTime(990, 1010, 1000), Is.True);
                Assert.That(DrawableSticksSlider.CrossedStartTime(1000, 1010, 1000), Is.False);
                Assert.That(DrawableSticksSlider.CrossedStartTime(1010, 990, 1000), Is.False);
                Assert.That(DrawableSticksSlider.CrossedStartTime(double.NaN, 1000, 1000), Is.False);
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestEditorDurationRewindClearsCustomGameplayAndAudioState(bool slider)
        {
            object drawable = slider
                ? new DrawableSticksSlider(new SticksSlider { StartTime = 1000, Duration = 1000 })
                : new DrawableSticksHold(new SticksHold { StartTime = 1000, Duration = 1000 });
            Type drawableType = drawable.GetType();

            drawableType.GetMethod("MarkHeadMiss", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(drawable, null);
            drawableType.GetField("headHit", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(drawable, true);
            drawableType.GetField("headSamplePlayed", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(drawable, true);
            var eligibility = (SticksTrackingEligibility)drawableType
                .GetField("trackingEligibility", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(drawable)!;
            eligibility.Authorise();

            drawableType.GetMethod("ResetEditorPreviewState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(drawable, new object[] { 7L });

            bool headJudged = (bool)drawableType
                .GetProperty("HeadJudged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(drawable)!;

            Assert.Multiple(() =>
            {
                Assert.That(headJudged, Is.False);
                Assert.That(drawableType.GetField("headHit", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(drawable), Is.False);
                Assert.That(drawableType.GetField("headSamplePlayed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(drawable), Is.False);
                Assert.That(((ISticksTrackingSource)drawable).TrackingAuthorised, Is.False);
            });
        }

        [Test]
        public void TestMissingDurationHeadsDoNotResolveParentsEarly()
        {
            var slider = new DrawableSticksSlider(new SticksSlider
            {
                StartTime = 1000,
                Duration = 100,
            });
            var hold = new DrawableSticksHold(new SticksHold
            {
                StartTime = 1000,
                Duration = 100,
            });

            typeof(DrawableSticksSlider).GetMethod("MarkHeadMiss", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(slider, null);
            typeof(DrawableSticksHold).GetMethod("MarkHeadMiss", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hold, null);

            bool sliderHeadJudged = (bool)typeof(DrawableSticksSlider).GetProperty("HeadJudged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(slider)!;
            bool sliderHeadHit = (bool)typeof(DrawableSticksSlider).GetProperty("HeadHit", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(slider)!;
            bool sliderHasResult = (bool)typeof(DrawableSticksSlider).GetProperty("HasResult", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(slider)!;
            bool holdHeadJudged = (bool)typeof(DrawableSticksHold).GetProperty("HeadJudged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hold)!;

            Assert.Multiple(() =>
            {
                Assert.That(100, Is.LessThan(SticksHitWindows.MISS_WINDOW), "The regression requires a duration shorter than the open head miss window.");
                Assert.That(sliderHeadJudged, Is.True);
                Assert.That(sliderHeadHit, Is.False);
                Assert.That(sliderHasResult, Is.False);
                Assert.That(holdHeadJudged, Is.True);
                Assert.That(hold.Judged, Is.False);
            });
        }

        [Test]
        public void TestShortDurationParentsCloseUnresolvedHeadsAtEnd()
        {
            var slider = new TestEndpointSlider(new SticksSlider
            {
                StartTime = 1000,
                Duration = 100,
            });
            var hold = new TestEndpointHold(new SticksHold
            {
                StartTime = 1000,
                Duration = 100,
            });

            slider.ResolveAt(1100);
            hold.ResolveAt(1100);

            Assert.Multiple(() =>
            {
                Assert.That(slider.HeadWasJudged, Is.True);
                Assert.That(slider.Judged, Is.True);
                Assert.That(hold.HeadWasJudged, Is.True);
                Assert.That(hold.Judged, Is.True);
            });
        }

        [Test]
        public void TestSegmentedSliderKeepsOneAngularSpeed()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 3500,
                Angle = 10,
            };
            slider.SetCustomSegments(new[] { 90f, -180f, 45f });

            Assert.Multiple(() =>
            {
                Assert.That(slider.TotalAngularDistance, Is.EqualTo(315));
                Assert.That(slider.SegmentDurationAt(0), Is.EqualTo(1000).Within(0.001));
                Assert.That(slider.SegmentDurationAt(1), Is.EqualTo(2000).Within(0.001));
                Assert.That(slider.SegmentDurationAt(2), Is.EqualTo(500).Within(0.001));
                Assert.That(slider.AngleAt(2000), Is.EqualTo(100).Within(0.001));
                Assert.That(slider.AngleAt(4000), Is.EqualTo(-80).Within(0.001));
                Assert.That(slider.AngleAt(4500), Is.EqualTo(-35).Within(0.001));
            });

            double speed = slider.TotalAngularDistance / slider.Duration;
            slider.AppendSegmentAtConstantSpeed(-90);
            Assert.Multiple(() =>
            {
                Assert.That(slider.Duration, Is.EqualTo(4500).Within(0.001));
                Assert.That(slider.TotalAngularDistance / slider.Duration, Is.EqualTo(speed).Within(0.000001));
                Assert.That(slider.RemoveFinalSegmentAtConstantSpeed(), Is.True);
                Assert.That(slider.Duration, Is.EqualTo(3500).Within(0.001));
                Assert.That(slider.TotalAngularDistance / slider.Duration, Is.EqualTo(speed).Within(0.000001));
            });
        }

        [Test]
        public void TestBatchedSliderAngleSamplingMatchesIndividualQueries()
        {
            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 3500,
                Angle = 10,
            };
            slider.SetCustomSegments(new[] { 90f, -180f, 45f });

            var samples = new float[73];
            slider.FillAngleSamples(700, 4800, samples);

            for (int i = 0; i < samples.Length; i++)
            {
                double time = 700 + (4800 - 700) * i / (samples.Length - 1d);
                Assert.That(SticksHitObject.DeltaAngle(samples[i], slider.AngleAt(time)),
                    Is.Zero.Within(0.0001), $"Sample at {time}");
            }
        }

        [Test]
        public void TestStandardDifficultyModsAreAvailable()
        {
            Mod[] reductions = new SticksRuleset().GetModsFor(ModType.DifficultyReduction).ToArray();
            Mod[] increases = new SticksRuleset().GetModsFor(ModType.DifficultyIncrease).ToArray();
            var failModes = (MultiMod)increases.Single(mod => mod is MultiMod);

            Assert.Multiple(() =>
            {
                Assert.That(reductions.Any(mod => mod is SticksModEasy), Is.True);
                Assert.That(reductions.Any(mod => mod is SticksModNoFail), Is.True);
                Assert.That(reductions.Any(mod => mod is SticksModHalfTime), Is.True);
                Assert.That(increases.Any(mod => mod is SticksModHardRock), Is.True);
                Assert.That(increases.Any(mod => mod is SticksModDoubleTime), Is.True);
                Assert.That(failModes.Mods.Any(mod => mod is SticksModSuddenDeath), Is.True);
                Assert.That(failModes.Mods.Any(mod => mod is SticksModPerfect), Is.True);
                Assert.That(new SticksRuleset().CreateHealthProcessor(1234), Is.TypeOf<SticksHealthProcessor>());
            });
        }

        [Test]
        public void TestHardRockDoesNotChangePlayerApproachRate()
        {
            var difficulty = new BeatmapDifficulty
            {
                ApproachRate = 7,
                CircleSize = 4,
                DrainRate = 5,
                OverallDifficulty = 5,
            };

            new SticksModHardRock().ApplyToDifficulty(difficulty);

            Assert.Multiple(() =>
            {
                Assert.That(difficulty.ApproachRate, Is.EqualTo(7));
                Assert.That(difficulty.CircleSize, Is.EqualTo(5.2).Within(0.001));
                Assert.That(difficulty.DrainRate, Is.EqualTo(7));
                Assert.That(difficulty.OverallDifficulty, Is.EqualTo(7));
            });
        }

        [Test]
        public void TestStandardScoreMultipliers()
        {
            var calculator = new SticksScoreMultiplierCalculator(new ScoreMultiplierContext(new BeatmapDifficulty()));

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalculateFor(new Mod[] { new SticksModEasy() }), Is.EqualTo(0.8));
                Assert.That(calculator.CalculateFor(new Mod[] { new SticksModNoFail() }), Is.EqualTo(0.5));
                Assert.That(calculator.CalculateFor(new Mod[] { new SticksModHalfTime() }), Is.EqualTo(0.55).Within(0.001));
                Assert.That(calculator.CalculateFor(new Mod[] { new SticksModHardRock() }), Is.EqualTo(1.09));
                Assert.That(calculator.CalculateFor(new Mod[] { new SticksModDoubleTime() }), Is.EqualTo(1.23).Within(0.001));
            });
        }

        [Test]
        public void TestNoFailSuppressesUnactionableLowHealthWarning()
        {
            var mod = new SticksModNoFail();
            var overlay = new HUDOverlay(null, Array.Empty<Mod>(), new PlayerConfiguration());
            var healthProcessor = new SticksHealthProcessor(0);
            overlay.ShowHealthBar.Value = true;

            ((IApplicableToHUD)mod).ApplyToHUD(overlay);
            ((IApplicableToHealthProcessor)mod).ApplyToHealthProcessor(healthProcessor);
            healthProcessor.Health.Value -= 0.75;

            Assert.Multiple(() =>
            {
                Assert.That(overlay.ShowHealthBar.Value, Is.False);
                Assert.That(healthProcessor.Health.MinValue, Is.EqualTo(1));
                Assert.That(healthProcessor.Health.Value, Is.EqualTo(1), "No Fail must reject every attempted health subtraction.");
                Assert.That(typeof(SticksModNoFail).GetInterfaceMap(typeof(IApplicableToHUD)).TargetMethods,
                    Has.Some.Property("DeclaringType").EqualTo(typeof(SticksModNoFail)),
                    "Sticks must replace lazer's configurable No Fail HUD binding, not inherit it.");
            });
        }

        [Test]
        public void TestHealthCalibrationOrdersOverlappingObjectsChronologically()
        {
            var beatmap = new Beatmap<SticksHitObject>();
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
            beatmap.HitObjects.Add(new SticksSlider
            {
                StartTime = 1000,
                Duration = 3000,
                Side = StickSide.Left,
                Angle = 0,
                ArcAngle = 180,
            });
            beatmap.HitObjects.Add(new SticksFlick
            {
                StartTime = 2000,
                Side = StickSide.Right,
                Angle = 90,
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);

            double[] judgementTimes = new TestSticksHealthProcessor(0).JudgementTimes(beatmap);

            Assert.Multiple(() =>
            {
                Assert.That(judgementTimes, Is.Ordered.Ascending,
                    "Drain calibration must not gain fake health by stepping backwards from a duration tail to an overlapping note.");
                Assert.That(judgementTimes, Does.Contain(2000));
                Assert.That(Array.IndexOf(judgementTimes, 2000), Is.LessThan(Array.IndexOf(judgementTimes, 4000)));
            });
        }

        [Test]
        public void TestHeadHealthIncludesSixNoteRecoveryEquivalent()
        {
            var hitObject = new SticksFlick();
            var healthProcessor = new TestSticksHealthProcessor(0);

            Assert.Multiple(() =>
            {
                Assert.That(healthProcessor.HealthIncrease(hitObject, HitResult.Great) * 2,
                    Is.EqualTo(0.03 + 0.07 / 6).Within(0.0000001));
                Assert.That(healthProcessor.HealthIncrease(hitObject, HitResult.Ok) * 2,
                    Is.EqualTo(0.011 + 0.05 / 6).Within(0.0000001));
                Assert.That(healthProcessor.HealthIncrease(hitObject, HitResult.Meh) * 2,
                    Is.EqualTo(0.002 + 0.03 / 6).Within(0.0000001));
            });
        }

        [Test]
        public void TestAddedHeadRecoveryDoesNotIncreasePassiveDrainCalibration()
        {
            var beatmap = new Beatmap<SticksHitObject>();
            beatmap.HitObjects.Add(new SticksFlick
            {
                StartTime = 1000,
                Side = StickSide.Left,
                Angle = 0,
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, beatmap.Difficulty);

            var healthProcessor = new TestSticksHealthProcessor(0);
            healthProcessor.ApplyBeatmap(beatmap);

            Assert.Multiple(() =>
            {
                Assert.That(healthProcessor.SimulatedGreatIncreases, Has.Count.EqualTo(4),
                    "Health simulation queries each of the two accuracy components while applying and recording it.");
                Assert.That(healthProcessor.SimulatedGreatIncreases,
                    Has.All.EqualTo(0.015).Within(0.0000001),
                    "The two half-weighted accuracy components must calibrate drain from standard's original 3% total gain.");
            });
        }

        private partial class TestSticksHitObjectContainer : SticksHitObjectContainer
        {
            public int CompareForTest(Drawable x, Drawable y) => Compare(x, y);
        }

        private partial class TestSticksHealthProcessor : SticksHealthProcessor
        {
            public readonly List<double> SimulatedGreatIncreases = new List<double>();

            public TestSticksHealthProcessor(double drainStartTime)
                : base(drainStartTime)
            {
            }

            public double[] JudgementTimes(IBeatmap beatmap) =>
                EnumerateHitObjects(beatmap).Select(hitObject => hitObject.GetEndTime()).ToArray();

            public double HealthIncrease(SticksHitObject hitObject, HitResult result) =>
                GetHealthIncreaseFor(new JudgementResult(hitObject, hitObject.CreateJudgement()) { Type = result });

            protected override double GetHealthIncreaseFor(JudgementResult result)
            {
                double increase = base.GetHealthIncreaseFor(result);

                if (IsSimulating && result.Type == HitResult.Great)
                    SimulatedGreatIncreases.Add(increase);

                return increase;
            }
        }

        private partial class TestSticksSelectionBlueprint : SticksSelectionBlueprint
        {
            public bool ForcesRenderingOutsideLifetime => AlwaysShowWhenSelected;

            public TestSticksSelectionBlueprint(SticksHitObject hitObject)
                : base(hitObject)
            {
            }
        }

        private partial class TestEndpointSlider : DrawableSticksSlider
        {
            public bool HeadWasJudged =>
                (bool)typeof(DrawableSticksSlider).GetProperty("HeadJudged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this)!;

            public TestEndpointSlider(SticksSlider hitObject)
                : base(hitObject)
            {
            }

            public void ResolveAt(double time)
            {
                setClock(time);
                base.CheckForResult(false, time - HitObject.EndTime);
            }

            private void setClock(double time)
            {
                var framedClock = new FramedClock(new ManualClock { CurrentTime = time });
                framedClock.ProcessFrame();
                Clock = framedClock;
            }
        }

        private partial class TestEndpointHold : DrawableSticksHold
        {
            public bool HeadWasJudged =>
                (bool)typeof(DrawableSticksHold).GetProperty("HeadJudged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this)!;

            public TestEndpointHold(SticksHold hitObject)
                : base(hitObject)
            {
            }

            public void ResolveAt(double time)
            {
                var framedClock = new FramedClock(new ManualClock { CurrentTime = time });
                framedClock.ProcessFrame();
                Clock = framedClock;
                base.CheckForResult(false, time - HitObject.EndTime);
            }
        }
    }
}
