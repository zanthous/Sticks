using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Beatmaps.Timing;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Sticks.Mods;
using osu.Game.Rulesets.Sticks.Objects;

namespace osu.Game.Rulesets.Sticks.Tests
{
    /// <summary>
    /// Behavioural constraints for the Sticks difficulty model. These intentionally test ordering
    /// rather than exact star values so calibration can evolve without losing the agreed design.
    /// </summary>
    [TestFixture]
    public class SticksDifficultyModelTest
    {
        [Test]
        public void TestLongerBurstsAccumulateDifficulty()
        {
            double triple = rate(clusteredStream(3, 125));
            double sixNotes = rate(clusteredStream(6, 125));
            double twelveNotes = rate(clusteredStream(12, 125));

            Assert.Multiple(() =>
            {
                Assert.That(sixNotes, Is.GreaterThan(triple));
                Assert.That(twelveNotes, Is.GreaterThan(sixNotes));
            });
        }

        [Test]
        public void TestSustainedPatternHasMoreDifficultStrainsForPerformanceMissPenalty()
        {
            SticksDifficultyBreakdown triple = SticksDifficultyCalculator.CalculateDifficulty(clusteredStream(3, 125));
            SticksDifficultyBreakdown twelveNotes = SticksDifficultyCalculator.CalculateDifficulty(clusteredStream(12, 125));

            Assert.Multiple(() =>
            {
                Assert.That(triple.MechanicalDifficultStrainCount, Is.GreaterThan(0));
                Assert.That(twelveNotes.MechanicalDifficultStrainCount, Is.GreaterThan(triple.MechanicalDifficultStrainCount));
                Assert.That(twelveNotes.ReadingDifficultStrainCount, Is.GreaterThan(triple.ReadingDifficultStrainCount));
            });
        }

        [Test]
        public void TestStreamLengthUsesDiminishingGrowth()
        {
            double fiveSeconds = rate(clusteredStream(noteCountFor(5, 125), 125));
            double tenSeconds = rate(clusteredStream(noteCountFor(10, 125), 125));
            double thirtySeconds = rate(clusteredStream(noteCountFor(30, 125), 125));

            Assert.Multiple(() =>
            {
                Assert.That(tenSeconds, Is.GreaterThan(fiveSeconds));
                Assert.That(thirtySeconds, Is.GreaterThan(tenSeconds));

                // Twenty additional seconds must add less difficulty per second than the first
                // five additional seconds. Sustaining a pattern matters, but does not scale linearly.
                Assert.That((thirtySeconds - tenSeconds) / 20,
                    Is.LessThan((tenSeconds - fiveSeconds) / 5));
                Assert.That(thirtySeconds, Is.LessThan(fiveSeconds * 2));
            });
        }

        [Test]
        public void TestFastSameStickResetsAreHarderThanAlternating()
        {
            const int count = 12;
            const double interval = 125;

            double alternating = rate(flicks(count, interval,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                _ => 0));
            double sameStick = rate(flicks(count, interval, _ => StickSide.Left, _ => 0));

            Assert.That(sameStick, Is.GreaterThan(alternating));
        }

        [Test]
        public void TestDenseAlternatingTargetChangesHaveMechanicalDemandWithoutCoordination()
        {
            SticksDifficultyBreakdown sample(double interval, bool moving) => SticksDifficultyCalculator.CalculateDifficulty(
                flicks(80, interval, i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                    i => moving ? (i / 2 * 120) % 360 : 0));

            var slow = sample(250, true);
            var fast = sample(125, true);
            var repeated = sample(125, false);
            Assert.Multiple(() =>
            {
                Assert.That(fast.Coordination, Is.Zero);
                Assert.That(fast.Mechanical, Is.GreaterThan(slow.Mechanical * 1.5),
                    "Rapid target changes must retain their demand when the heads alternate hands.");
                Assert.That(fast.Mechanical, Is.GreaterThan(repeated.Mechanical * 1.5));
                Assert.That(fast.StarRating, Is.GreaterThan(slow.StarRating));
            });
        }

        [Test]
        public void TestReadingDistinguishesOwnStickMovementFromSeparationBetweenSticks()
        {
            const int count = 24;
            const double interval = 180;
            float[] scatteredAngles = { 0, 75, 215, 310, 125, 265, 30, 190, 335, 145, 280, 55 };

            double clustered = SticksDifficultyCalculator.CalculateDifficulty(flicks(count, interval,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                _ => 0)).Reading;
            double repeatedWidePattern = SticksDifficultyCalculator.CalculateDifficulty(flicks(count, interval,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => i % 2 == 0 ? 0 : 180)).Reading;
            double scattered = SticksDifficultyCalculator.CalculateDifficulty(flicks(count, interval,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => scatteredAngles[i % scatteredAngles.Length])).Reading;

            Assert.Multiple(() =>
            {
                Assert.That(repeatedWidePattern, Is.GreaterThan(clustered));

                // Alternating between two fixed targets separates the hands visually but
                // does not require either hand to acquire a new direction.
                Assert.That(scattered, Is.GreaterThan(repeatedWidePattern));
            });
        }

        [Test]
        public void TestCoordinationSpatialWorkRetainsItsCalibration()
        {
            Assert.Multiple(() =>
            {
                Assert.That(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(1, 0.5, 2), Is.GreaterThan(1),
                    "A predictable two-region 180-degree pattern must retain its large-jump cost.");
                Assert.That(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(0, 1, 8), Is.EqualTo(1),
                    "Region coverage alone must not matter without an angular jump.");
                Assert.That(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(0.5, 0.5, 3), Is.GreaterThan(1));
                Assert.That(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(0.5, 0.5, 6),
                    Is.GreaterThan(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(0.5, 0.5, 3)));
                Assert.That(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(1, 1, 8),
                    Is.EqualTo(SticksDifficultyModel.CoordinationSpatialSearchMultiplier(1, 1, 6)),
                    "The search term should saturate once the pattern already covers most of the circle.");
            });
        }

        [Test]
        public void TestLongSlowSliderIsEasyRelativeToFastSliderAndBurst()
        {
            double longSlowSlider = rate(new[]
            {
                slider(1000, 5000, StickSide.Left, 0, 180),
            });
            double fastSlider = rate(new[]
            {
                slider(1000, 1000, StickSide.Left, 0, 180),
            });
            double burst = rate(clusteredStream(6, 125));

            Assert.Multiple(() =>
            {
                Assert.That(longSlowSlider, Is.LessThan(fastSlider));
                Assert.That(longSlowSlider, Is.LessThan(burst));
            });
        }

        [Test]
        public void TestFastSliderControlGrowsWithoutDominatingOtherSkills()
        {
            double control(float speed) => SticksDifficultyCalculator.CalculateDifficulty(
                Enumerable.Range(0, 24).Select(i => slider(1000 + i * 1000, 750,
                    i % 2 == 0 ? StickSide.Left : StickSide.Right, 0, speed * 0.75f))).Control;

            double previous = control(120);
            foreach (float speed in new[] { 240f, 480f, 720f })
            {
                double current = control(speed);
                Assert.That(current, Is.GreaterThan(previous), "Faster tracking must still add control demand.");
                Assert.That(current, Is.LessThan(previous * 1.6),
                    "Doubling tracking speed must not more than double the control skill as the old power curve did.");
                previous = current;
            }
        }

        [Test]
        public void TestReversalAddsModestControlDifficulty()
        {
            var noReversal = slider(1000, 1800, StickSide.Left, 0, 180);
            var reversal = slider(1000, 1800, StickSide.Left, 0, 90);
            reversal.SetCustomSegments(new[] { 90f, -90f });
            var twiceAsFast = slider(1000, 900, StickSide.Left, 0, 180);

            double noReversalStars = rate(new[] { noReversal });
            double reversalStars = rate(new[] { reversal });
            double fastStars = rate(new[] { twiceAsFast });

            Assert.Multiple(() =>
            {
                Assert.That(reversalStars, Is.GreaterThan(noReversalStars));
                Assert.That(reversalStars, Is.LessThan(fastStars));
            });
        }

        [Test]
        public void TestOtherStickActivityDuringSliderAddsCoordinationStrain()
        {
            var overlap = new List<SticksHitObject>
            {
                slider(1000, 2000, StickSide.Left, 0, 180),
            };
            var sequential = new List<SticksHitObject>
            {
                slider(1000, 2000, StickSide.Left, 0, 180),
            };

            for (int i = 0; i < 7; i++)
            {
                overlap.Add(flick(1250 + i * 250, StickSide.Right, 90));
                sequential.Add(flick(3250 + i * 250, StickSide.Right, 90));
            }

            Assert.That(rate(overlap), Is.GreaterThan(rate(sequential)));
        }

        [Test]
        public void TestIsolatedChordHasModestCoordinationCost()
        {
            double single = rate(new[]
            {
                flick(1000, StickSide.Left, 0),
            });
            double chord = rate(new[]
            {
                flick(1000, StickSide.Left, 0),
                flick(1000, StickSide.Right, 0),
            });
            double burst = rate(clusteredStream(6, 125));

            Assert.Multiple(() =>
            {
                Assert.That(chord, Is.GreaterThan(single));
                Assert.That(chord, Is.LessThan(burst));
            });
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(5.4f)]
        [TestCase(9)]
        [TestCase(10)]
        public void TestCircleSizeAdjustmentScalesProportionallyWithPatternDifficulty(float circleSize)
        {
            double easierReference = rate(clusteredStream(12, 250));
            double harderReference = rate(clusteredStream(48, 100));
            double easierAdjusted = rate(clusteredStream(12, 250), circleSize: circleSize);
            double harderAdjusted = rate(clusteredStream(48, 100), circleSize: circleSize);

            Assert.Multiple(() =>
            {
                Assert.That(harderReference, Is.GreaterThan(easierReference));
                Assert.That(harderAdjusted / harderReference, Is.EqualTo(easierAdjusted / easierReference).Within(0.0000001),
                    "Angular precision must scale with the pattern's difficulty instead of reaching a fixed star bonus or reduction.");
                Assert.That(easierAdjusted, circleSize < 4 ? Is.LessThan(easierReference) : Is.GreaterThan(easierReference));
            });
        }

        [Test]
        public void TestCircleSizeContinuesIncreasingDifficultyAcrossTheFullRange()
        {
            float[] circleSizes = { 0, 1, 2, 3, 4, 5, 5.4f, 6, 7, 8, 9, 10 };
            double[] stars = circleSizes.Select(circleSize => rate(
                flicks(120, 160, i => i % 2 == 0 ? StickSide.Left : StickSide.Right, i => i * 47 % 360),
                circleSize: circleSize)).ToArray();

            Assert.Multiple(() =>
            {
                for (int i = 1; i < stars.Length; i++)
                {
                    Assert.That(stars[i], Is.GreaterThan(stars[i - 1]), $"Difficulty must keep increasing at CS {circleSizes[i]}.");
                    Assert.That(double.IsFinite(stars[i]), Is.True);
                    Assert.That(stars[i], Is.LessThan(30));
                }

                Assert.That(stars[10] / stars[6], Is.InRange(1.18, 1.20),
                    "The agreed curve raises CS 9 by about 19% relative to CS 5.4.");
            });
        }

        [TestCase(4)]
        [TestCase(5.4f)]
        public void TestCircleSizeCurveHasNoJumpAtReferenceOrWindowAnchor(float circleSize)
        {
            double below = rate(scatteredStream(), circleSize: circleSize - 0.001f);
            double at = rate(scatteredStream(), circleSize: circleSize);
            double above = rate(scatteredStream(), circleSize: circleSize + 0.001f);

            Assert.Multiple(() =>
            {
                Assert.That(at, Is.GreaterThan(below));
                Assert.That(above, Is.GreaterThan(at));
                Assert.That(above - below, Is.LessThan(at * 0.001),
                    "Crossing a curve branch or interpolation anchor must not abruptly change the rating.");
            });
        }

        [TestCase(0)]
        [TestCase(5.4f)]
        [TestCase(9)]
        [TestCase(10)]
        public void TestCircleSizeChangesPrecisionWithoutChangingUnderlyingSkills(float circleSize)
        {
            SticksHitObject[] pattern() => scatteredStream().Concat(new SticksHitObject[]
            {
                slider(1400, 1000, StickSide.Left, 45, 180),
                flick(1960, StickSide.Left, 270),
            }).ToArray();

            SticksDifficultyBreakdown reference = difficultyFor(pattern());
            SticksDifficultyBreakdown adjusted = difficultyFor(pattern(), circleSize: circleSize);

            Assert.Multiple(() =>
            {
                Assert.That(adjusted.StarRating, Is.Not.EqualTo(reference.StarRating));
                Assert.That(adjusted.AngularPrecision, Is.Not.EqualTo(reference.AngularPrecision));
                Assert.That(adjusted.Mechanical, Is.EqualTo(reference.Mechanical).Within(0.0000001));
                Assert.That(adjusted.Reading, Is.EqualTo(reference.Reading).Within(0.0000001));
                Assert.That(adjusted.Control, Is.EqualTo(reference.Control).Within(0.0000001));
                Assert.That(Math.Sign(adjusted.CoordinatedWork - reference.CoordinatedWork),
                    Is.EqualTo(Math.Sign(adjusted.AngularPrecision - reference.AngularPrecision)),
                    "Shared work must reflect the angular precision required of each hand.");
                Assert.That(adjusted.TimingPrecision, Is.EqualTo(reference.TimingPrecision).Within(0.0000001));
                Assert.That(adjusted.MechanicalDifficultStrainCount, Is.EqualTo(reference.MechanicalDifficultStrainCount).Within(0.0000001));
                Assert.That(adjusted.MechanicalNoteCount, Is.EqualTo(reference.MechanicalNoteCount).Within(0.0000001));
                Assert.That(adjusted.ReadingDifficultStrainCount, Is.EqualTo(reference.ReadingDifficultStrainCount).Within(0.0000001));
                Assert.That(adjusted.ControlDifficultStrainCount, Is.EqualTo(reference.ControlDifficultStrainCount).Within(0.0000001));
                Assert.That(adjusted.CoordinationDifficultStrainCount, Is.EqualTo(reference.CoordinationDifficultStrainCount).Within(0.0000001));
            });
        }

        [Test]
        public void TestExtremeCircleSizeKeepsEmptyAndIsolatedMapsEasy()
        {
            double empty = rate(Array.Empty<SticksHitObject>(), circleSize: 10);
            double isolated = rate(new[] { flick(1000, StickSide.Left, 0) }, circleSize: 10);
            double developed = rate(scatteredStream(), circleSize: 10);

            Assert.Multiple(() =>
            {
                Assert.That(empty, Is.Zero);
                Assert.That(double.IsFinite(isolated), Is.True);
                Assert.That(isolated, Is.InRange(0, 1));
                Assert.That(isolated, Is.LessThan(developed));
            });
        }

        [TestCase(20, 5.4f, 1.16, 1.18)]
        [TestCase(15, 10, 1.47, 1.49)]
        public void TestDifficultyAdjustUsesActualAngularWindows(float primaryHitAngle, float equivalentCircleSize, double minimumRatio, double maximumRatio)
        {
            var ruleset = new SticksRuleset();

            FlatWorkingBeatmap workingBeatmap(float circleSize)
            {
                var source = new Beatmap<SticksHitObject>
                {
                    BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, new BeatmapDifficulty
                    {
                        CircleSize = circleSize,
                        OverallDifficulty = 5,
                    }),
                };
                source.HitObjects.AddRange(scatteredStream());
                return new FlatWorkingBeatmap(source);
            }

            Mod[] mods = { new SticksModDifficultyAdjust { PrimaryHitAngle = { Value = primaryHitAngle } } };
            FlatWorkingBeatmap adjusted = workingBeatmap(4);
            IBeatmap playable = adjusted.GetPlayableBeatmap(ruleset.RulesetInfo, mods, CancellationToken.None);
            double normalStars = new SticksDifficultyCalculator(ruleset.RulesetInfo, workingBeatmap(4)).Calculate().StarRating;
            double equivalentStars = new SticksDifficultyCalculator(ruleset.RulesetInfo, workingBeatmap(equivalentCircleSize)).Calculate().StarRating;
            double adjustedStars = new SticksDifficultyCalculator(ruleset.RulesetInfo, adjusted).Calculate(mods).StarRating;

            Assert.Multiple(() =>
            {
                Assert.That(playable.Difficulty.CircleSize, Is.EqualTo(4), "An angle override does not change the map's nominal CS.");
                Assert.That(playable.HitObjects.Cast<SticksHitObject>(), Has.All.Matches<SticksHitObject>(note =>
                    note.PrimaryHitAngle == primaryHitAngle && note.SecondaryHitAngle == primaryHitAngle / 2));
                Assert.That(adjustedStars, Is.EqualTo(equivalentStars).Within(0.0000001));
                Assert.That(adjustedStars / normalStars, Is.InRange(minimumRatio, maximumRatio));
            });
        }

        [Test]
        public void TestOverallDifficultyAffectsTimingDifficulty()
        {
            double lenientTiming = rate(clusteredStream(24, 125), overallDifficulty: 3);
            double strictTiming = rate(clusteredStream(24, 125), overallDifficulty: 8);

            Assert.That(strictTiming, Is.GreaterThan(lenientTiming));
        }

        [Test]
        public void TestApproachRateIsExcludedFromDifficulty()
        {
            double lowApproachRate = rate(scatteredStream(), approachRate: 0);
            double highApproachRate = rate(scatteredStream(), approachRate: 10);

            Assert.That(highApproachRate, Is.EqualTo(lowApproachRate).Within(0.0000001));
        }

        [Test]
        public void TestDifficultyIsIndependentOfInputOrder()
        {
            SticksHitObject[] ordered = scatteredStream().ToArray();
            SticksHitObject[] reversed = ordered.Reverse().ToArray();

            Assert.That(rate(reversed), Is.EqualTo(rate(ordered)).Within(0.0000001));
        }

        [Test]
        public void TestCalculatorCalculateOrdersUnorderedTopLevelObjects()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 6 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                flick(1540, StickSide.Right, 300),
                flick(1000, StickSide.Left, 0),
                flick(1360, StickSide.Left, 210),
                flick(1180, StickSide.Right, 75),
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var actual = (SticksDifficultyAttributes)new SticksDifficultyCalculator(
                ruleset.RulesetInfo,
                new PassthroughWorkingBeatmap(beatmap)).Calculate();
            SticksDifficultyBreakdown expected = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                beatmap.HitObjects,
                overallDifficulty: difficulty.OverallDifficulty);

            assertDifficultyMatches(actual, expected);
        }

        [Test]
        public void TestTimedDifficultyMatchesIndependentPrefixes()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = 4,
                OverallDifficulty = 6,
                ApproachRate = 5,
                SliderTickRate = 1,
            };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(scatteredStream());

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new SticksDifficultyCalculator(ruleset.RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
            List<TimedDifficultyAttributes> timed = calculator.CalculateTimed();

            Assert.That(timed, Has.Count.EqualTo(beatmap.HitObjects.Count));

            for (int i = 0; i < timed.Count; i++)
            {
                SticksDifficultyBreakdown expected = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                    beatmap.HitObjects.Take(i + 1),
                    overallDifficulty: difficulty.OverallDifficulty);
                var actual = (SticksDifficultyAttributes)timed[i].Attributes;

                Assert.Multiple(() =>
                {
                    Assert.That(actual.StarRating, Is.EqualTo(expected.StarRating).Within(0.0000001));
                    Assert.That(actual.MechanicalDifficulty, Is.EqualTo(expected.Mechanical).Within(0.0000001));
                    Assert.That(actual.ReadingDifficulty, Is.EqualTo(expected.Reading).Within(0.0000001));
                    Assert.That(actual.ControlDifficulty, Is.EqualTo(expected.Control).Within(0.0000001));
                    Assert.That(actual.CoordinationDifficulty, Is.EqualTo(expected.Coordination).Within(0.0000001));
                });
            }
        }

        [TestCase(4)]
        [TestCase(9)]
        public void TestTimedDifficultyMatchesIndependentPrefixesWithChordsAndOverlappingDurations(float circleSize)
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = circleSize,
                OverallDifficulty = 6,
                ApproachRate = 5,
                SliderTickRate = 1,
            };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                flick(1000, StickSide.Left, 0),
                flick(1000, StickSide.Right, 180),
                slider(1300, 1800, StickSide.Left, 45, 180),
                flick(1500, StickSide.Right, 90),
                flick(1750, StickSide.Right, 135),
                slider(2200, 900, StickSide.Left, 225, -90),
                flick(2200, StickSide.Right, 45),
                flick(2600, StickSide.Right, 300),
            });

            // Include overlapping breaks and a break across a head's rhythmic window.
            beatmap.Breaks.Add(new BreakPeriod(1625, 1900));
            beatmap.Breaks.Add(new BreakPeriod(1800, 2000));

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new SticksDifficultyCalculator(ruleset.RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
            List<TimedDifficultyAttributes> timed = calculator.CalculateTimed();
            var fullAttributes = (SticksDifficultyAttributes)new SticksDifficultyCalculator(
                ruleset.RulesetInfo,
                new PassthroughWorkingBeatmap(beatmap)).Calculate();

            Assert.That(timed, Has.Count.EqualTo(beatmap.HitObjects.Count));

            for (int i = 0; i < timed.Count; i++)
            {
                SticksDifficultyBreakdown expected = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                    beatmap.HitObjects.Take(i + 1),
                    overallDifficulty: difficulty.OverallDifficulty, breaks: beatmap.Breaks);
                var actual = (SticksDifficultyAttributes)timed[i].Attributes;

                var prefix = new Beatmap<SticksHitObject>
                {
                    BeatmapInfo = beatmap.BeatmapInfo,
                    HitObjects = beatmap.HitObjects.Take(i + 1).ToList(),
                };
                var prefixAttributes = (SticksDifficultyAttributes)new SticksDifficultyCalculator(
                    ruleset.RulesetInfo, new PassthroughWorkingBeatmap(prefix)).Calculate();

                Assert.Multiple(() =>
                {
                    Assert.That(actual.StarRating, Is.EqualTo(expected.StarRating).Within(0.0000001), $"Prefix {i + 1}");
                    Assert.That(actual.MaxCombo, Is.EqualTo(prefixAttributes.MaxCombo), $"Combo prefix {i + 1}");
                    Assert.That(actual.AccuracyObjectCount, Is.EqualTo(prefixAttributes.AccuracyObjectCount), $"Heads prefix {i + 1}");
                    Assert.That(actual.TrackingObjectCount, Is.EqualTo(prefixAttributes.TrackingObjectCount), $"Tracking prefix {i + 1}");
                    Assert.That(actual.TailObjectCount, Is.EqualTo(prefixAttributes.TailObjectCount), $"Tails prefix {i + 1}");
                    Assert.That(actual.MechanicalDifficulty, Is.EqualTo(expected.Mechanical).Within(0.0000001), $"Mechanical prefix {i + 1}");
                    Assert.That(actual.ReadingDifficulty, Is.EqualTo(expected.Reading).Within(0.0000001), $"Reading prefix {i + 1}");
                    Assert.That(actual.ControlDifficulty, Is.EqualTo(expected.Control).Within(0.0000001), $"Control prefix {i + 1}");
                    Assert.That(actual.CoordinationDifficulty, Is.EqualTo(expected.Coordination).Within(0.0000001), $"Coordination prefix {i + 1}");
                    Assert.That(actual.AngularPrecision, Is.EqualTo(expected.AngularPrecision).Within(0.0000001), $"Angular prefix {i + 1}");
                    Assert.That(actual.TimingPrecision, Is.EqualTo(expected.TimingPrecision).Within(0.0000001), $"Timing prefix {i + 1}");
                    Assert.That(actual.MechanicalNoteCount, Is.EqualTo(expected.MechanicalNoteCount).Within(0.0000001), $"MechNotes prefix {i + 1}");
                });
            }

            // Two two-note chord groups cost 1 + 2 evaluations each; all four other objects
            // are processed once. Completed prefixes are never replayed.
            Assert.Multiple(() =>
            {
                Assert.That(calculator.IncrementalObjectEvaluationCount, Is.EqualTo(10));
                Assert.That(calculator.ProcessedDifficultyCheckpointCount, Is.EqualTo(beatmap.HitObjects.Count));
                Assert.That(((SticksDifficultyAttributes)timed[^1].Attributes).MaxCombo, Is.EqualTo(fullAttributes.MaxCombo));
                Assert.That(timed[^1].Attributes.StarRating, Is.EqualTo(fullAttributes.StarRating).Within(0.0000001));
            });
        }

        [Test]
        public void TestDenseTimedDifficultyProcessesEachCompletedPrefixObjectOnce()
        {
            const int object_count = 512;
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(flicks(object_count, 40,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => i * 47 % 360));

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new SticksDifficultyCalculator(ruleset.RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
            List<TimedDifficultyAttributes> timed = calculator.CalculateTimed();

            Assert.Multiple(() =>
            {
                Assert.That(timed, Has.Count.EqualTo(object_count));
                Assert.That(calculator.IncrementalObjectEvaluationCount, Is.EqualTo(object_count));
                Assert.That(calculator.ProcessedDifficultyCheckpointCount, Is.EqualTo(object_count));
            });
        }

        [Test]
        public void TestDenseTimedDifficultyObservesCancellationAtCheckpoint()
        {
            const int object_count = 512;
            const int cancellation_checkpoint = 32;
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(flicks(object_count, 20,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => i * 53 % 360));

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            using var cancellation = new CancellationTokenSource();
            var calculator = new InstrumentedDifficultyCalculator(
                ruleset.RulesetInfo,
                new PassthroughWorkingBeatmap(beatmap),
                checkpoint =>
                {
                    if (checkpoint == cancellation_checkpoint)
                        cancellation.Cancel();
                });

            Assert.Multiple(() =>
            {
                Assert.Throws<OperationCanceledException>(() => calculator.CalculateTimed(cancellation.Token));
                Assert.That(calculator.ProcessedDifficultyCheckpointCount, Is.EqualTo(cancellation_checkpoint));
            });
        }

        [Test]
        public void TestCancellationBridgeFollowsLazerEndTimeOrderingForOverlappingDurations()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            // The first object ends after every later flick. lazer therefore traverses all bridge
            // checkpoints before requesting the first exact-prefix attribute. This documents why
            // the real incremental model cannot safely live inside Skill.Process().
            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                slider(1000, 5000, StickSide.Left, 0, 180),
                flick(1200, StickSide.Right, 30),
                flick(1400, StickSide.Right, 90),
                flick(1600, StickSide.Right, 150),
                flick(1800, StickSide.Right, 210),
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new InstrumentedDifficultyCalculator(
                ruleset.RulesetInfo,
                new PassthroughWorkingBeatmap(beatmap));

            calculator.CalculateTimed();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.ProcessedDifficultyCheckpointCount, Is.EqualTo(beatmap.HitObjects.Count));
                Assert.That(calculator.ModelObjectCountsAtCheckpoints, Has.Count.EqualTo(beatmap.HitObjects.Count));
                Assert.That(calculator.ModelObjectCountsAtCheckpoints, Is.All.EqualTo(0),
                    "Base end-time ordering consumed overlapping checkpoints before the first exact-prefix attribute.");
            });
        }

        [Test]
        public void TestCancellationAfterRunAheadStopsModelBeforeFirstPrefix()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                slider(1000, 5000, StickSide.Left, 0, 180),
                flick(1200, StickSide.Right, 30),
                flick(1400, StickSide.Right, 90),
                flick(1600, StickSide.Right, 150),
                flick(1800, StickSide.Right, 210),
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            using var cancellation = new CancellationTokenSource();
            var calculator = new InstrumentedDifficultyCalculator(
                ruleset.RulesetInfo,
                new PassthroughWorkingBeatmap(beatmap),
                checkpoint =>
                {
                    if (checkpoint == beatmap.HitObjects.Count)
                        cancellation.Cancel();
                });

            Assert.Multiple(() =>
            {
                Assert.Throws<OperationCanceledException>(() => calculator.CalculateTimed(cancellation.Token));
                Assert.That(calculator.ProcessedDifficultyCheckpointCount, Is.EqualTo(beatmap.HitObjects.Count));
                Assert.That(calculator.IncrementalObjectEvaluationCount, Is.Zero,
                    "Cancellation after the final run-ahead checkpoint must be observed before prefix model work begins.");
            });
        }

        [Test]
        public void TestCalculatorReuseResetsForMutationAndRateMods()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                flick(1000, StickSide.Left, 0),
                flick(1180, StickSide.Right, 20),
                flick(1360, StickSide.Left, 40),
                flick(1540, StickSide.Right, 60),
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new SticksDifficultyCalculator(ruleset.RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
            var original = (SticksDifficultyAttributes)calculator.Calculate();

            beatmap.HitObjects[1].Angle = 200;
            beatmap.HitObjects[2].Angle = 300;
            var afterMutation = (SticksDifficultyAttributes)calculator.Calculate();
            SticksDifficultyBreakdown expectedMutation = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                beatmap.HitObjects,
                overallDifficulty: difficulty.OverallDifficulty);

            var doubleTime = (SticksDifficultyAttributes)calculator.Calculate(new Mod[] { new SticksModDoubleTime() });
            SticksDifficultyBreakdown expectedDoubleTime = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                beatmap.HitObjects,
                clockRate: 1.5,
                overallDifficulty: difficulty.OverallDifficulty);

            Assert.Multiple(() =>
            {
                Assert.That(afterMutation.StarRating, Is.EqualTo(expectedMutation.StarRating).Within(0.0000001));
                Assert.That(afterMutation.ReadingDifficulty, Is.EqualTo(expectedMutation.Reading).Within(0.0000001));
                Assert.That(afterMutation.StarRating, Is.Not.EqualTo(original.StarRating).Within(0.0000001),
                    "A same-count in-place map mutation must invalidate calculator state.");
                Assert.That(doubleTime.StarRating, Is.EqualTo(expectedDoubleTime.StarRating).Within(0.0000001));
                Assert.That(doubleTime.MechanicalDifficulty, Is.EqualTo(expectedDoubleTime.Mechanical).Within(0.0000001));
                Assert.That(calculator.IncrementalObjectEvaluationCount, Is.EqualTo(beatmap.HitObjects.Count));
            });
        }

        [Test]
        public void TestCalculatorReuseResetsWhenProcessedPrefixMutatesBeforeAppend()
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5 };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(new SticksHitObject[]
            {
                flick(1000, StickSide.Left, 0),
                flick(1180, StickSide.Right, 20),
                flick(1360, StickSide.Left, 40),
                flick(1540, StickSide.Right, 60),
            });

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            var calculator = new SticksDifficultyCalculator(ruleset.RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
            calculator.Calculate();

            // Mutate a middle object so boundary-reference checks alone cannot detect the stale
            // prefix, then extend the map before the calculator is queried again.
            beatmap.HitObjects[1].Angle = 245;
            beatmap.HitObjects[1].Side = StickSide.Left;
            SticksFlick appended = flick(1720, StickSide.Right, 315);
            appended.ApplyDefaults(beatmap.ControlPointInfo, difficulty);
            beatmap.HitObjects.Add(appended);

            var actual = (SticksDifficultyAttributes)calculator.Calculate();
            SticksDifficultyBreakdown expected = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                beatmap.HitObjects,
                overallDifficulty: difficulty.OverallDifficulty);

            assertDifficultyMatches(actual, expected);
        }

        [Test]
        public void TestRankedValuesRollbackRestoresDuplicatesAndInsertionOrder()
        {
            SticksDifficultyModel.RollbackableRankedValues values =
                SticksDifficultyModel.RollbackableRankedValues.CreateAscending();

            values.Add(3);
            int checkpoint = values.Checkpoint;

            // Insert below, above, between, and equal to the checkpointed value. This exercises
            // both AVL subtrees and duplicate keys; rollback must remove each logged insertion.
            values.Add(1);
            values.Add(5);
            values.Add(2);
            values.Add(3);
            values.Add(4);

            Assert.That(values.Median(), Is.EqualTo(3));

            values.RollbackTo(checkpoint);

            Assert.Multiple(() =>
            {
                Assert.That(values.Checkpoint, Is.EqualTo(checkpoint));
                Assert.That(values.Median(), Is.EqualTo(3));
            });

            // Reusing a restored collection must not retain stale duplicate keys.
            values.Add(1);
            values.Add(1);
            Assert.That(values.Median(), Is.EqualTo(1));
        }

        [Test]
        public void TestRankedStrainsPreserveDuplicateWeightsAndPositiveFilterAcrossRollback()
        {
            const double harmonic_scale = 5;
            SticksDifficultyModel.RollbackableRankedValues strains =
                SticksDifficultyModel.RollbackableRankedValues.CreateStrains();

            strains.Add(4);
            strains.Add(2);
            int checkpoint = strains.Checkpoint;

            strains.Add(4);
            strains.Add(1);
            strains.Add(4);
            strains.Add(0);
            strains.Add(-3);
            strains.Add(double.NaN);

            Assert.That(strains.HarmonicDifficulty(harmonic_scale),
                Is.EqualTo(referenceHarmonic(new[] { 4d, 2, 4, 1, 4 }, harmonic_scale)));

            strains.RollbackTo(checkpoint);

            Assert.Multiple(() =>
            {
                Assert.That(strains.Checkpoint, Is.EqualTo(checkpoint));
                Assert.That(strains.HarmonicDifficulty(harmonic_scale),
                    Is.EqualTo(referenceHarmonic(new[] { 4d, 2 }, harmonic_scale)));
            });
        }

        [Test]
        public void TestRankedValueMutationWorkIsLogarithmicForAdversarialOrder()
        {
            const int value_count = 8192;
            const int checkpoint_count = value_count / 2;
            int logarithmicBound = 2 * (int)Math.Ceiling(Math.Log2(value_count + 1));
            SticksDifficultyModel.RollbackableRankedValues values =
                SticksDifficultyModel.RollbackableRankedValues.CreateAscending();

            // Sorted insertion is the adversarial case for an unbalanced search tree and caused
            // quadratic element shifts in the former sorted List implementation.
            for (int i = 0; i < checkpoint_count; i++)
                values.Add(i);

            int checkpoint = values.Checkpoint;

            for (int i = checkpoint_count; i < value_count; i++)
                values.Add(i);

            long insertionComparisons = values.MutationComparisonCount;

            Assert.Multiple(() =>
            {
                Assert.That(values.Count, Is.EqualTo(value_count));
                Assert.That(values.TreeHeight, Is.LessThanOrEqualTo(logarithmicBound));
                Assert.That(insertionComparisons, Is.LessThanOrEqualTo((long)value_count * logarithmicBound));
            });

            _ = values.Median();
            Assert.That(values.LastSelectionVisitCount, Is.LessThanOrEqualTo(2 * values.TreeHeight));

            values.RollbackTo(checkpoint);
            long removalComparisons = values.MutationComparisonCount - insertionComparisons;

            Assert.Multiple(() =>
            {
                Assert.That(values.Count, Is.EqualTo(checkpoint_count));
                Assert.That(values.TreeHeight, Is.LessThanOrEqualTo(logarithmicBound));
                Assert.That(removalComparisons, Is.LessThanOrEqualTo((long)(value_count - checkpoint_count) * logarithmicBound));
            });
        }

        [Test]
        public void TestHarmonicScanUsesCachedRankWeightsWithoutAllocationDependentTiming()
        {
            const int value_count = 1024;
            const double harmonic_scale = 5;
            SticksDifficultyModel.RollbackableRankedValues strains =
                SticksDifficultyModel.RollbackableRankedValues.CreateStrains();

            for (int i = 1; i <= value_count; i++)
                strains.Add(i);

            double first = strains.HarmonicDifficulty(harmonic_scale);

            Assert.Multiple(() =>
            {
                Assert.That(strains.LastHarmonicVisitCount, Is.EqualTo(value_count));
                Assert.That(strains.HarmonicWeightComputationCount, Is.EqualTo(value_count));
            });

            double second = strains.HarmonicDifficulty(harmonic_scale);

            Assert.Multiple(() =>
            {
                Assert.That(second, Is.EqualTo(first));
                Assert.That(strains.LastHarmonicVisitCount, Is.EqualTo(value_count));
                Assert.That(strains.HarmonicWeightComputationCount, Is.EqualTo(value_count),
                    "An unchanged prefix should reuse every rank weight.");
            });

            strains.Add(value_count + 1);
            _ = strains.HarmonicDifficulty(harmonic_scale);

            Assert.Multiple(() =>
            {
                Assert.That(strains.LastHarmonicVisitCount, Is.EqualTo(value_count + 1));
                Assert.That(strains.HarmonicWeightComputationCount, Is.EqualTo(value_count + 1),
                    "Growing by one value should calculate exactly one new rank weight.");
            });
        }

        [Test]
        public void TestHarmonicNormalizationAndRelevantObjectCountMatchStandardFormulas()
        {
            var uniform = SticksDifficultyModel.RollbackableRankedValues.CreateStrains();
            const int uniformCount = 200;
            for (int i = 0; i < uniformCount; i++)
                uniform.Add(3.5);

            double mechDiff = uniform.HarmonicDifficulty(20, out double mechWeightSum);
            double readDiff = uniform.HarmonicDifficulty(1, out double readWeightSum);

            // Identical strains must have consistentTopStrain == 3.5 regardless of harmonic scale or note count.
            double expectedDefaultCount = uniformCount * (1.1 / (1 + Math.Exp(10 * (0.88 - 1.0))));
            double expectedReadingCount = uniformCount * (1.1 / (1 + Math.Exp(5 * (1.15 - 1.0))));

            var peaked = SticksDifficultyModel.RollbackableRankedValues.CreateStrains();
            double[] samples = { 10.0, 9.0, 6.0, 5.0, 2.0, 1.0 };
            foreach (double sample in samples)
                peaked.Add(sample);

            double expectedRelevant = samples.Sum(s => 1.0 / (1 + Math.Exp(12.0 * (0.5 - s / 10.0))));

            Assert.Multiple(() =>
            {
                Assert.That(mechWeightSum, Is.GreaterThan(10));
                Assert.That(readWeightSum, Is.LessThan(10));
                Assert.That(uniform.CountTopWeightedStrains(mechDiff, mechWeightSum),
                    Is.EqualTo(expectedDefaultCount).Within(0.0000001));
                Assert.That(uniform.CountTopWeightedStrains(readDiff, readWeightSum, 1.15, 5),
                    Is.EqualTo(expectedReadingCount).Within(0.0000001));
                Assert.That(peaked.RelevantObjectCount(), Is.EqualTo(expectedRelevant).Within(0.0000001));
            });
        }

        [Test]
        public void TestStationaryEquivalentSlidersAndBuzzReversalsCollapseToStationaryFloor()
        {
            SticksSlider stationary = slider(1000, 1000, StickSide.Left, 0, 0);
            SticksSlider kick15 = slider(1000, 86, StickSide.Left, 0, 15);
            SticksSlider holdable34 = slider(1000, 120, StickSide.Left, 0, 34);

            // Oscillating between -13.75 and +13.75 with 12 reversals stays inside the CS 4
            // tracking band when held stationary at 0 degrees.
            SticksSlider buzz = slider(1000, 1000, StickSide.Left, 0, 13.75f);
            var buzzSegments = new List<float> { 13.75f };
            for (int i = 0; i < 12; i++)
                buzzSegments.Add(i % 2 == 0 ? -27.5f : 27.5f);
            buzz.SetCustomSegments(buzzSegments);

            // Micro-wiggles attached after a real move must not inflate velocity or add fake reversals.
            SticksSlider cleanMove = slider(1000, 1000, StickSide.Left, 0, 90);
            SticksSlider wiggledMove = slider(1000, 1000, StickSide.Left, 0, 90);
            wiggledMove.SetCustomSegments(new[] { 90f, -10f, 10f, -10f, 10f });

            // Subdividing a smooth unidirectional arc must preserve its Control rating.
            SticksSlider singleArc = slider(1000, 1000, StickSide.Left, 0, 100);
            SticksSlider subdividedArc = slider(1000, 1000, StickSide.Left, 0, 20);
            subdividedArc.SetCustomSegments(new[] { 20f, 20f, 20f, 20f, 20f });

            double stationaryControl = difficultyFor(new SticksHitObject[] { stationary }).Control;

            Assert.Multiple(() =>
            {
                Assert.That(difficultyFor(new SticksHitObject[] { kick15 }).Control, Is.EqualTo(stationaryControl).Within(1e-7));
                Assert.That(difficultyFor(new SticksHitObject[] { holdable34 }).Control, Is.EqualTo(stationaryControl).Within(1e-7));
                Assert.That(difficultyFor(new SticksHitObject[] { buzz }).Control, Is.EqualTo(stationaryControl).Within(1e-7),
                    "A buzz slider that can be held stationary at a Great head angle must collapse to the stationary sustain floor.");
                Assert.That(difficultyFor(new SticksHitObject[] { wiggledMove }).Control,
                    Is.EqualTo(difficultyFor(new SticksHitObject[] { cleanMove }).Control).Within(1e-7),
                    "Zero-movement wiggles inside the tracking band must not add angular velocity or reversal credit.");
                Assert.That(difficultyFor(new SticksHitObject[] { subdividedArc }).Control,
                    Is.EqualTo(difficultyFor(new SticksHitObject[] { singleArc }).Control).Within(1e-7),
                    "Subdividing a unidirectional arc into equal segments must preserve Control.");
            });
        }

        [Test]
        public void TestSliderReversalContinuityAndSubdivisionInvariance()
        {
            SticksSlider makeTimed(double duration, float[] arcs, double[] weights = null)
            {
                SticksSlider s = slider(1000, duration, StickSide.Left, 0, arcs[0]);
                if (weights != null)
                    s.SetTimedSegments(arcs, weights);
                else
                    s.SetCustomSegments(arcs);
                return s;
            }

            // 1. Reversal threshold continuity: +90 then -41.250 vs -41.251 must not jump.
            double revAtFloor = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -41.250f }) }).Control;
            double revJustPast = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -41.251f }) }).Control;
            double revMidRamp = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -44.6875f }) }).Control;
            double revFullRamp = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -48.125f }) }).Control;
            double revFull90 = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -90f }) }).Control;

            // 2. Leading-leg threshold continuity: +34.375 vs +34.376 before a -90 return.
            double leadAtFloor = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 34.375f, -90f }) }).Control;
            double leadJustPast = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 34.376f, -90f }) }).Control;

            // 3. Middle micro-reversal continuity: +90 / -41.250 / +90 vs +90 / -41.251 / +90.
            double midAtFloor = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -41.250f, 90f }) }).Control;
            double midJustPast = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -41.251f, 90f }) }).Control;

            // 4. Short third leg crossing reversal threshold must not jump existing reversal pace.
            double short3AtFloor = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -90f, 41.250f }, new[] { 0.45, 0.45, 0.10 }) }).Control;
            double short3JustPast = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 90f, -90f, 41.251f }, new[] { 0.45, 0.45, 0.10 }) }).Control;

            // 5. Middle reversal crossing threshold before a larger return must preserve surrounding turn credit and timing
            // (both equal-duration segments and proportional-duration custom segments).
            double[] equalFourWeights = { 1.0, 1.0, 1.0, 1.0 };
            SticksDifficultyBreakdown middleReturnEqualAtFloor = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.250f, 42f, -90f }, equalFourWeights)
            });
            SticksDifficultyBreakdown middleReturnEqualJustPast = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.251f, 42f, -90f }, equalFourWeights)
            });
            SticksDifficultyBreakdown middleReturnAtFloor = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.250f, 42f, -90f })
            });
            SticksDifficultyBreakdown middleReturnJustPast = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.251f, 42f, -90f })
            });
            double middleFastLegAtFloor = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.250f, 50f, -90f }, new[] { 0.25, 0.25, 0.05, 0.45 })
            }).Control;
            double middleFastLegJustPast = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.251f, 50f, -90f }, new[] { 0.25, 0.25, 0.05, 0.45 })
            }).Control;

            // 6. Flat plateau and held-band transitions must not jump reversal pace when forced motion crosses 0 deg.
            double plateauAtZero = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, 0f, -90f }, new[] { 0.50, 0.40, 0.10 })
            }).Control;
            double plateauJustPast = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, 0.001f, -90f }, new[] { 0.50, 0.40, 0.10 })
            }).Control;
            double heldFastAtFloor = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.250f, 41.250f, -90f }, new[] { 0.40, 0.20, 0.05, 0.35 })
            }).Control;
            double heldFastJustPast = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.250f, 41.251f, -90f }, new[] { 0.40, 0.20, 0.05, 0.35 })
            }).Control;

            // 7. A slider at the supported segment limit must stay continuous across the reversal threshold.
            SticksSlider repeatAtFloor = slider(1000, 2500, StickSide.Left, 0, 41.250f);
            repeatAtFloor.RepeatCount = SticksSlider.MAX_SEGMENT_COUNT - 1;
            SticksSlider repeatJustPast = slider(1000, 2500, StickSide.Left, 0, 41.251f);
            repeatJustPast.RepeatCount = SticksSlider.MAX_SEGMENT_COUNT - 1;
            double repeatControlAtFloor = difficultyFor(new SticksHitObject[] { repeatAtFloor }).Control;
            double repeatControlJustPast = difficultyFor(new SticksHitObject[] { repeatJustPast }).Control;

            // 8. Subdivision invariance on +90/-90 (equal 4-way, uneven leading, and split at reversal boundary).
            double splitFourEqual = difficultyFor(new SticksHitObject[] { makeTimed(1000, new[] { 45f, 45f, -45f, -45f }) }).Control;
            double splitUneven = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 20f, 70f, -20f, -70f }, new[] { 20.0, 70.0, 20.0, 70.0 })
            }).Control;
            double splitAtThreshold = difficultyFor(new SticksHitObject[]
            {
                makeTimed(1000, new[] { 90f, -41.251f, -48.749f }, new[] { 90.0, 41.251, 48.749 })
            }).Control;

            Assert.Multiple(() =>
            {
                Assert.That(Math.Abs(revJustPast - revAtFloor), Is.LessThan(0.001),
                    $"Control jumped across reversal threshold: {revAtFloor:F6} -> {revJustPast:F6}");
                Assert.That(revMidRamp, Is.GreaterThan(revAtFloor));
                Assert.That(revFullRamp, Is.GreaterThan(revMidRamp));
                Assert.That(revFull90, Is.GreaterThan(revFullRamp));

                Assert.That(Math.Abs(leadJustPast - leadAtFloor), Is.LessThan(0.001),
                    $"Control jumped across leading-leg threshold: {leadAtFloor:F6} -> {leadJustPast:F6}");
                Assert.That(Math.Abs(midJustPast - midAtFloor), Is.LessThan(0.001),
                    $"Control jumped across middle micro-reversal threshold: {midAtFloor:F6} -> {midJustPast:F6}");
                Assert.That(Math.Abs(short3JustPast - short3AtFloor), Is.LessThan(0.001),
                    $"Control jumped when short 3rd leg crossed reversal threshold: {short3AtFloor:F6} -> {short3JustPast:F6}");

                Assert.That(Math.Abs(middleReturnEqualJustPast.Control - middleReturnEqualAtFloor.Control), Is.LessThan(0.001),
                    $"Equal-segment Control jumped across middle reversal before -90 return: {middleReturnEqualAtFloor.Control:F6} -> {middleReturnEqualJustPast.Control:F6}");
                Assert.That(Math.Abs(middleReturnEqualJustPast.StarRating - middleReturnEqualAtFloor.StarRating), Is.LessThan(0.001),
                    $"Equal-segment SR jumped across middle reversal before -90 return: {middleReturnEqualAtFloor.StarRating:F6} -> {middleReturnEqualJustPast.StarRating:F6}");
                Assert.That(Math.Abs(middleReturnJustPast.Control - middleReturnAtFloor.Control), Is.LessThan(0.001),
                    $"Control jumped across middle reversal before -90 return: {middleReturnAtFloor.Control:F6} -> {middleReturnJustPast.Control:F6}");
                Assert.That(Math.Abs(middleReturnJustPast.StarRating - middleReturnAtFloor.StarRating), Is.LessThan(0.001),
                    $"Single-slider SR jumped across middle reversal before -90 return: {middleReturnAtFloor.StarRating:F6} -> {middleReturnJustPast.StarRating:F6}");
                Assert.That(Math.Abs(middleFastLegJustPast - middleFastLegAtFloor), Is.LessThan(0.001),
                    $"Control jumped across middle reversal with fast 3rd leg: {middleFastLegAtFloor:F6} -> {middleFastLegJustPast:F6}");

                Assert.That(Math.Abs(plateauJustPast - plateauAtZero), Is.LessThan(0.001),
                    $"Control jumped across flat plateau boundary: {plateauAtZero:F6} -> {plateauJustPast:F6}");
                Assert.That(Math.Abs(heldFastJustPast - heldFastAtFloor), Is.LessThan(0.001),
                    $"Control jumped across fast held-band return boundary: {heldFastAtFloor:F6} -> {heldFastJustPast:F6}");
                Assert.That(Math.Abs(repeatControlJustPast - repeatControlAtFloor), Is.LessThan(0.001),
                    $"Control jumped on high-repeat slider across reversal threshold: {repeatControlAtFloor:F6} -> {repeatControlJustPast:F6}");

                Assert.That(splitFourEqual, Is.EqualTo(revFull90).Within(1e-7),
                    "Splitting +90/-90 into four equal segments must preserve Control.");
                Assert.That(splitUneven, Is.EqualTo(revFull90).Within(1e-7),
                    "Unevenly subdividing +90/-90 at constant speed must preserve Control.");
                Assert.That(splitAtThreshold, Is.EqualTo(revFull90).Within(1e-7),
                    "Splitting the return leg at the 41.25 deg boundary must preserve Control.");
            });
        }

        [TestCase(1)]
        [TestCase(36)]
        public void TestVariableSpeedSliderControlIsContinuousAtEqualReturnSpeeds(int sliderCount)
        {
            SticksDifficultyBreakdown rating(double firstReturnDuration) => difficultyFor(Enumerable.Range(0, sliderCount).Select(i =>
            {
                SticksSlider s = slider(1000 + 1250 * i, 1000, i % 2 == 0 ? StickSide.Left : StickSide.Right, i % 2 == 0 ? 0 : 45, 40);
                s.SetTimedSegments(new[] { 40f, 2f, -44f, -44f }, new[] { 30, 490, firstReturnDuration, 480 - firstReturnDuration });
                return s;
            }));

            SticksDifficultyBreakdown equal = rating(240);
            foreach (double duration in new[] { 239.999, 240.001 })
            {
                SticksDifficultyBreakdown shifted = rating(duration);
                Assert.That(shifted.Control, Is.EqualTo(equal.Control).Within(1e-6));
                Assert.That(shifted.StarRating, Is.EqualTo(equal.StarRating).Within(1e-6));
            }
        }

        [Test]
        public void TestSubdividingReturnPreservesControlAfterSpeedChange()
        {
            double control(float[] arcs, double[] durations)
            {
                SticksSlider s = slider(1000, 1000, StickSide.Left, 0, arcs[0]);
                s.SetTimedSegments(arcs, durations);
                return difficultyFor(new[] { s }).Control;
            }

            double whole = control(new[] { 40f, 2f, -88f }, new[] { 30d, 490, 480 });
            double halves = control(new[] { 40f, 2f, -44f, -44f }, new[] { 30d, 490, 240, 240 });
            double uneven = control(new[] { 40f, 2f, -11f, -33f, -44f }, new[] { 30d, 490, 60, 180, 240 });
            Assert.That(halves, Is.EqualTo(whole).Within(1e-8));
            Assert.That(uneven, Is.EqualTo(whole).Within(1e-8));
        }

        [Test]
        public void TestOverallDifficultyScalesReadingUsingRateAdjustedWindowOnly()
        {
            // Wide 350 ms intervals keep Mechanical outside the local high-speed Great-window cap.
            SticksHitObject[] pattern() => flicks(40, 350,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => i * 53 % 360).Concat(new SticksHitObject[]
                {
                    slider(16000, 1000, StickSide.Left, 0, 120),
                }).ToArray();

            SticksDifficultyBreakdown od3 = difficultyFor(pattern(), overallDifficulty: 3);
            SticksDifficultyBreakdown od9 = difficultyFor(pattern(), overallDifficulty: 9);
            SticksDifficultyBreakdown dt = SticksDifficultyCalculator.CalculateDifficulty(pattern(), clockRate: 1.5, overallDifficulty: 5);
            double expectedDtOd = (79.5 - SticksDifficultyScaling.GreatWindowFor(5) / 1.5) / 6;

            Assert.Multiple(() =>
            {
                Assert.That(od9.Reading, Is.GreaterThan(od3.Reading));
                Assert.That(od9.StarRating, Is.GreaterThan(od3.StarRating));
                Assert.That(od9.Mechanical, Is.EqualTo(od3.Mechanical).Within(1e-7));
                Assert.That(od9.Control, Is.EqualTo(od3.Control).Within(1e-7));
                Assert.That(od9.Coordination, Is.EqualTo(od3.Coordination).Within(1e-7));
                Assert.That(dt.TimingPrecision, Is.EqualTo(SticksDifficultyScaling.OverallDifficultyMultiplier(expectedDtOd)).Within(1e-7));
            });
        }

        [Test]
        public void TestMechanicalNoteCountCountsChordHeads()
        {
            const int chordCount = 50;
            var chords = Enumerable.Range(0, chordCount).SelectMany(i => new SticksHitObject[]
            {
                flick(1000 + i * 160, StickSide.Left, (i * 120) % 360),
                flick(1000 + i * 160, StickSide.Right, (i * 120 + 180) % 360),
            }).ToArray();

            SticksDifficultyBreakdown breakdown = difficultyFor(chords);

            Assert.That(breakdown.MechanicalNoteCount, Is.GreaterThan(90),
                "Fifty uniform two-head chords have 100 mechanically relevant heads, not 50.");
        }

        [Test]
        public void TestReorientationSpeedGateSmoothlySeparatesFastAndModerateAlternatingJumps()
        {
            double mechanicalAt(double interval) => difficultyFor(
                flicks(80, interval,
                    i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                    i => (i / 2) % 2 == 0 ? 0f : 180f)).Mechanical;

            double[] intervals = { 100, 125, 130, 150, 171, 200 };
            double[] ratings = intervals.Select(mechanicalAt).ToArray();

            Assert.Multiple(() =>
            {
                for (int i = 1; i < ratings.Length; i++)
                    Assert.That(ratings[i], Is.LessThan(ratings[i - 1]), $"Mechanical must strictly decrease from {intervals[i - 1]} ms to {intervals[i]} ms.");

                // Fast 230 BPM jumps (130 ms) must stay substantially harder than moderate 175 BPM seesaws (171 ms).
                Assert.That(ratings[2], Is.GreaterThan(ratings[4] * 1.4));
            });
        }

        [Test]
        [Explicit("Non-gating Release benchmark for lazer's live-PP timed difficulty path.")]
        public void BenchmarkDenseTimedDifficulty()
        {
            const float overall_difficulty = 5;

            // Warm JIT and framework setup outside the measurements.
            Beatmap<SticksHitObject> warmup = createDenseBenchmarkBeatmap(64, overall_difficulty);
            _ = new SticksDifficultyCalculator(new SticksRuleset().RulesetInfo, new PassthroughWorkingBeatmap(warmup)).CalculateTimed();
            _ = SticksDifficultyCalculator.CalculateDifficultyIndependent(warmup.HitObjects, overallDifficulty: overall_difficulty);

            foreach (int objectCount in new[] { 500, 1000, 2000, 4000 })
            {
                Beatmap<SticksHitObject> beatmap = createDenseBenchmarkBeatmap(objectCount, overall_difficulty);
                var calculator = new SticksDifficultyCalculator(new SticksRuleset().RulesetInfo, new PassthroughWorkingBeatmap(beatmap));
                using var safetyCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var stopwatch = Stopwatch.StartNew();
                List<TimedDifficultyAttributes> timed = calculator.CalculateTimed(safetyCancellation.Token);
                stopwatch.Stop();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

                Assert.That(timed, Has.Count.EqualTo(objectCount));
                TestContext.Progress.WriteLine(
                    $"incremental {objectCount,4} objects: {stopwatch.Elapsed.TotalMilliseconds,8:0.0} ms, " +
                    $"{allocated / 1024d / 1024:0.0} MiB allocated, final {timed[^1].Attributes.StarRating:0.000}★");
            }

            // This reproduces the former timed implementation using the retained independent
            // prefix oracle. Keep it smaller because its purpose is comparison, not a CI budget.
            const int legacy_object_count = 500;
            Beatmap<SticksHitObject> legacyBeatmap = createDenseBenchmarkBeatmap(legacy_object_count, overall_difficulty);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long legacyAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var legacyStopwatch = Stopwatch.StartNew();
            SticksDifficultyBreakdown legacyFinal = default;

            for (int i = 0; i < legacyBeatmap.HitObjects.Count; i++)
            {
                legacyFinal = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                    legacyBeatmap.HitObjects.Take(i + 1),
                    overallDifficulty: overall_difficulty);
            }

            legacyStopwatch.Stop();
            long legacyAllocated = GC.GetAllocatedBytesForCurrentThread() - legacyAllocatedBefore;
            TestContext.Progress.WriteLine(
                $"independent {legacy_object_count,4} prefixes: {legacyStopwatch.Elapsed.TotalMilliseconds,8:0.0} ms, " +
                $"{legacyAllocated / 1024d / 1024:0.0} MiB allocated, final {legacyFinal.StarRating:0.000}★");

            const int full_object_count = 4000;
            Beatmap<SticksHitObject> fullBeatmap = createDenseBenchmarkBeatmap(full_object_count, overall_difficulty);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long fullAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var fullStopwatch = Stopwatch.StartNew();
            SticksDifficultyBreakdown full = SticksDifficultyCalculator.CalculateDifficultyIndependent(
                fullBeatmap.HitObjects,
                overallDifficulty: overall_difficulty);
            fullStopwatch.Stop();
            long fullAllocated = GC.GetAllocatedBytesForCurrentThread() - fullAllocatedBefore;
            TestContext.Progress.WriteLine(
                $"full-map   {full_object_count,4} objects: {fullStopwatch.Elapsed.TotalMilliseconds,8:0.0} ms, " +
                $"{fullAllocated / 1024d / 1024:0.0} MiB allocated, final {full.StarRating:0.000}★");
        }

        private static Beatmap<SticksHitObject> createDenseBenchmarkBeatmap(int objectCount, float overallDifficulty)
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = 4,
                OverallDifficulty = overallDifficulty,
                ApproachRate = 5,
                SliderTickRate = 1,
            };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };

            beatmap.HitObjects.AddRange(flicks(objectCount, 45,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => i * 137 % 360));

            foreach (SticksHitObject hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            return beatmap;
        }

        private static double referenceHarmonic(IEnumerable<double> values, double harmonicScale)
        {
            double difficulty = 0;
            int index = 0;

            foreach (double value in values.Where(value => value > 0).OrderByDescending(value => value))
            {
                double weight = (1 + harmonicScale / (1 + index))
                                / (Math.Pow(index, 0.9) + 1 + harmonicScale / (1 + index));
                difficulty += value * weight;
                index++;
            }

            return difficulty;
        }

        private static void assertDifficultyMatches(SticksDifficultyAttributes actual, SticksDifficultyBreakdown expected)
        {
            Assert.Multiple(() =>
            {
                Assert.That(actual.StarRating, Is.EqualTo(expected.StarRating).Within(0.0000001));
                Assert.That(actual.MechanicalDifficulty, Is.EqualTo(expected.Mechanical).Within(0.0000001));
                Assert.That(actual.ReadingDifficulty, Is.EqualTo(expected.Reading).Within(0.0000001));
                Assert.That(actual.ControlDifficulty, Is.EqualTo(expected.Control).Within(0.0000001));
                Assert.That(actual.CoordinationDifficulty, Is.EqualTo(expected.Coordination).Within(0.0000001));
                Assert.That(actual.AngularPrecision, Is.EqualTo(expected.AngularPrecision).Within(0.0000001));
                Assert.That(actual.TimingPrecision, Is.EqualTo(expected.TimingPrecision).Within(0.0000001));
                Assert.That(actual.MechanicalDifficultStrainCount, Is.EqualTo(expected.MechanicalDifficultStrainCount).Within(0.0000001));
                Assert.That(actual.MechanicalNoteCount, Is.EqualTo(expected.MechanicalNoteCount).Within(0.0000001));
                Assert.That(actual.ReadingDifficultStrainCount, Is.EqualTo(expected.ReadingDifficultStrainCount).Within(0.0000001));
                Assert.That(actual.ControlDifficultStrainCount, Is.EqualTo(expected.ControlDifficultStrainCount).Within(0.0000001));
                Assert.That(actual.CoordinationDifficultStrainCount, Is.EqualTo(expected.CoordinationDifficultStrainCount).Within(0.0000001));
            });
        }

        private static IEnumerable<SticksHitObject> clusteredStream(int count, double interval) =>
            flicks(count, interval,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => new[] { 0f, 10f, 20f }[i % 3]);

        private static IEnumerable<SticksHitObject> scatteredStream()
        {
            float[] angles = { 0, 75, 215, 310, 125, 265, 30, 190, 335, 145, 280, 55 };
            return flicks(angles.Length, 160,
                i => i % 2 == 0 ? StickSide.Left : StickSide.Right,
                i => angles[i]);
        }

        private static IEnumerable<SticksHitObject> flicks(int count, double interval,
                                                           Func<int, StickSide> sideAt, Func<int, float> angleAt)
        {
            for (int i = 0; i < count; i++)
                yield return flick(1000 + i * interval, sideAt(i), angleAt(i));
        }

        private static SticksFlick flick(double time, StickSide side, float angle) => new SticksFlick
        {
            StartTime = time,
            Side = side,
            Angle = angle,
        };

        private static SticksSlider slider(double time, double duration, StickSide side, float angle, float arcAngle) => new SticksSlider
        {
            StartTime = time,
            Duration = duration,
            Side = side,
            Angle = angle,
            ArcAngle = arcAngle,
        };

        private static int noteCountFor(int seconds, double interval) => (int)(seconds * 1000 / interval);

        private static double rate(IEnumerable<SticksHitObject> hitObjects, float circleSize = 4,
                                   float overallDifficulty = 5, float approachRate = 5) =>
            difficultyFor(hitObjects, circleSize, overallDifficulty, approachRate).StarRating;

        private static SticksDifficultyBreakdown difficultyFor(IEnumerable<SticksHitObject> hitObjects, float circleSize = 4,
                                                               float overallDifficulty = 5, float approachRate = 5)
        {
            SticksHitObject[] objects = hitObjects.ToArray();
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = circleSize,
                OverallDifficulty = overallDifficulty,
                ApproachRate = approachRate,
                SliderTickRate = 1,
            };
            var controlPoints = new ControlPointInfo();

            foreach (SticksHitObject hitObject in objects)
                hitObject.ApplyDefaults(controlPoints, difficulty);

            return SticksDifficultyCalculator.CalculateDifficulty(objects, overallDifficulty: overallDifficulty);
        }

        private sealed class PassthroughWorkingBeatmap : FlatWorkingBeatmap
        {
            private readonly IBeatmap beatmap;

            public PassthroughWorkingBeatmap(IBeatmap beatmap)
                : base(beatmap)
            {
                this.beatmap = beatmap;
            }

            public override IBeatmap GetPlayableBeatmap(IRulesetInfo ruleset, IReadOnlyList<Mod> mods, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return beatmap;
            }
        }

        private sealed class InstrumentedDifficultyCalculator : SticksDifficultyCalculator
        {
            private readonly Action<int> checkpointAction;

            public readonly List<int> ModelObjectCountsAtCheckpoints = new List<int>();

            public InstrumentedDifficultyCalculator(IRulesetInfo ruleset, IWorkingBeatmap beatmap, Action<int> checkpointAction = null)
                : base(ruleset, beatmap)
            {
                this.checkpointAction = checkpointAction;
            }

            protected override void OnDifficultyCheckpointProcessed(int checkpoint)
            {
                ModelObjectCountsAtCheckpoints.Add(IncrementalObjectEvaluationCount);
                checkpointAction?.Invoke(checkpoint);
            }
        }
    }
}
