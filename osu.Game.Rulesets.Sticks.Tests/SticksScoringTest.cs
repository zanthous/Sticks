using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Input.StateChanges;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Database;
using osu.Game.Replays;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Replays;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.Scoring;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Scoring;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksScoringTest
    {
        [TestCase(0, 79.5, 139.5, 199.5)]
        [TestCase(5, 49.5, 99.5, 149.5)]
        [TestCase(10, 19.5, 59.5, 99.5)]
        public void TestTimingWindowsMatchOsuStandard(double overallDifficulty, double great, double ok, double meh)
        {
            var windows = new SticksHitWindows();
            windows.SetDifficulty(overallDifficulty);

            Assert.Multiple(() =>
            {
                Assert.That(windows.WindowFor(HitResult.Great), Is.EqualTo(great));
                Assert.That(windows.WindowFor(HitResult.Ok), Is.EqualTo(ok));
                Assert.That(windows.WindowFor(HitResult.Meh), Is.EqualTo(meh));
                Assert.That(windows.WindowFor(HitResult.Miss), Is.EqualTo(400));

                Assert.That(windows.ResultFor(great), Is.EqualTo(HitResult.Great));
                Assert.That(windows.ResultFor(great + 0.001), Is.EqualTo(HitResult.Ok));
                Assert.That(windows.ResultFor(ok + 0.001), Is.EqualTo(HitResult.Meh));
                Assert.That(windows.ResultFor(meh + 0.001), Is.EqualTo(HitResult.Miss));
                Assert.That(windows.ResultFor(400.001), Is.EqualTo(HitResult.None));
            });
        }

        [Test]
        public void TestTimingAndAngleHaveEqualAccuracyWeightAndOneCombo()
        {
            var processor = new SticksScoreProcessor(new SticksRuleset());
            var timing = result(new SticksFlick(), HitResult.Great);
            var angle = result(new SticksAngleComponent(), HitResult.Ok);

            processor.ApplyResult(timing);
            Assert.That(processor.Combo.Value, Is.EqualTo(1));

            processor.ApplyResult(angle);
            Assert.Multiple(() =>
            {
                Assert.That(processor.Combo.Value, Is.EqualTo(1));
                Assert.That(processor.HighestCombo.Value, Is.EqualTo(1));
                Assert.That(processor.Accuracy.Value, Is.EqualTo(2.0 / 3).Within(0.000001));
            });

            processor.RevertResult(angle);
            Assert.Multiple(() =>
            {
                Assert.That(processor.Combo.Value, Is.EqualTo(1));
                Assert.That(processor.HighestCombo.Value, Is.EqualTo(1));
                Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            });

            processor.RevertResult(timing);
            Assert.That(processor.Combo.Value, Is.Zero);
        }

        [TestCase(HitResult.Great, HitResult.Great, 300)]
        [TestCase(HitResult.Great, HitResult.Ok, 200)]
        [TestCase(HitResult.Ok, HitResult.Great, 200)]
        [TestCase(HitResult.Meh, HitResult.Great, 175)]
        [TestCase(HitResult.Ok, HitResult.Ok, 100)]
        [TestCase(HitResult.Meh, HitResult.Ok, 75)]
        [TestCase(HitResult.Miss, HitResult.Miss, 0)]
        public void TestHeadWeightsAgainstTicksAndTails(HitResult timing, HitResult aim, int headValue)
        {
            foreach (SticksHitObject head in new SticksHitObject[] { new SticksFlick(), new SticksSliderHead(), new SticksHoldHead() })
            {
                var processor = new SticksScoreProcessor(new SticksRuleset());
                processor.ApplyResult(result(head, timing));
                processor.ApplyResult(result(new SticksAngleComponent(), aim));

                Assert.Multiple(() =>
                {
                    Assert.That(processor.GetScoreProcessorStatistics().MaximumBaseScore, Is.EqualTo(300));
                    Assert.That(processor.GetScoreProcessorStatistics().BaseScore, Is.EqualTo(headValue));
                    Assert.That(processor.Combo.Value, Is.EqualTo(timing == HitResult.Miss ? 0 : 1));
                });

                processor.ApplyResult(result(new SticksSliderTick(), HitResult.LargeTickHit));
                processor.ApplyResult(result(new SticksSliderRepeat(), HitResult.LargeTickHit));
                processor.ApplyResult(result(new SticksSliderTail(), HitResult.SliderTailHit));

                Assert.That(processor.Accuracy.Value, Is.EqualTo((headValue + 210.0) / 510).Within(0.000001),
                    "A head must weigh 300 against each 30-point tracking judgement and 150-point tail.");
            }
        }

        [Test]
        public void TestTimingCarriesWholeHeadComboWeightAndRewinds()
        {
            var processor = new SticksScoreProcessor(new SticksRuleset());
            var timing = result(new SticksFlick(), HitResult.Great);
            var aim = result(new SticksAngleComponent(), HitResult.Ok);
            var tick = result(new SticksSliderTick(), HitResult.LargeTickHit);

            processor.ApplyResult(timing);
            processor.ApplyResult(aim);
            Assert.That(processor.GetScoreProcessorStatistics().ComboPortion, Is.EqualTo(300));

            processor.ApplyResult(tick);
            Assert.That(processor.GetScoreProcessorStatistics().ComboPortion,
                Is.EqualTo(300 + 30 * System.Math.Sqrt(2)).Within(0.000001));

            processor.RevertResult(tick);
            processor.RevertResult(aim);
            processor.RevertResult(timing);
            Assert.Multiple(() =>
            {
                Assert.That(processor.GetScoreProcessorStatistics().ComboPortion, Is.Zero.Within(0.000001));
                Assert.That(processor.GetScoreProcessorStatistics().MaximumBaseScore, Is.Zero);
                Assert.That(processor.Combo.Value, Is.Zero);
            });
        }

        [Test]
        public void TestMixedPartialScoreReconstructsAccuracyFromSavedStatistics()
        {
            Beatmap<SticksHitObject> beatmap = createBeatmap(
                new SticksFlick { StartTime = 1000 },
                new SticksSlider { StartTime = 1500, Duration = 1000, ArcAngle = 120 },
                new SticksHold { StartTime = 2000, Duration = 1000 });
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(beatmap);

            foreach (HitObject hitObject in beatmap.HitObjects.SelectMany(enumerateRecursively).OrderBy(hitObject => hitObject.GetEndTime()))
            {
                HitResult type = hitObject switch
                {
                    ISticksAccuracyComponent { AccuracyComponent: SticksAccuracyComponent.Timing } => HitResult.Meh,
                    ISticksAccuracyComponent { AccuracyComponent: SticksAccuracyComponent.Angle } => HitResult.Ok,
                    SticksSliderTick or SticksHoldTick => HitResult.LargeTickMiss,
                    _ => hitObject.Judgement.MaxResult,
                };
                processor.ApplyResult(new JudgementResult(hitObject, hitObject.Judgement) { Type = type });
            }

            var score = new ScoreInfo();
            processor.PopulateScore(score);
            int tickCount = score.MaximumStatistics.GetValueOrDefault(HitResult.LargeTickHit);
            Assert.Multiple(() =>
            {
                Assert.That(tickCount, Is.GreaterThan(0));
                Assert.That(processor.Accuracy.Value, Is.EqualTo((3 * 75.0 + 2 * 150) / (3 * 300 + tickCount * 30 + 2 * 150)).Within(0.000001));
                Assert.That(StandardisedScoreMigrationTools.ComputeAccuracy(score, processor), Is.EqualTo(processor.Accuracy.Value).Within(0.000001));
            });
        }

        [Test]
        public void TestMaximumStatisticsPreserveEqualAngleWeightWithoutExtraCombo()
        {
            Beatmap<SticksHitObject> beatmap = createBeatmap(
                new SticksFlick { StartTime = 1000, Side = StickSide.Left, Angle = 0 },
                new SticksFlick { StartTime = 1250, Side = StickSide.Right, Angle = 180 });
            var processor = new SticksScoreProcessor(new SticksRuleset());

            processor.ApplyBeatmap(beatmap);
            applyPerfectResultsChronologically(processor, beatmap);

            var score = new ScoreInfo();
            processor.PopulateScore(score);

            Assert.Multiple(() =>
            {
                Assert.That(processor.MaximumStatistics.GetValueOrDefault(HitResult.Great), Is.EqualTo(2),
                    "The two timing components should retain their native maximum result.");
                Assert.That(processor.MaximumStatistics.GetValueOrDefault(HitResult.SmallTickHit), Is.EqualTo(2),
                    "Angle components should use the accuracy-affecting, combo-neutral maximum-statistics carrier.");
                Assert.That(processor.GetBaseScoreForResult(HitResult.SmallTickHit), Is.EqualTo(processor.GetBaseScoreForResult(HitResult.Great)),
                    "The carrier must reconstruct an angle component with the same accuracy weight as timing.");
                Assert.That(score.GetMaximumAchievableCombo(), Is.EqualTo(2),
                    "Angle components must not double the maximum combo reported by lazer.");
                Assert.That(processor.MaximumCombo, Is.EqualTo(2));
                Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
                Assert.That(StandardisedScoreMigrationTools.ComputeAccuracy(score, processor), Is.EqualTo(1),
                    "Persisted perfect Sticks statistics must reconstruct as 100% accuracy.");
            });
        }

        [Test]
        public void TestPerfectChronologicalPlayWithOverlappingDurationObjectsScoresOneMillion()
        {
            Beatmap<SticksHitObject> beatmap = createBeatmap(
                new SticksSlider
                {
                    StartTime = 1000,
                    Duration = 2000,
                    Side = StickSide.Left,
                    Angle = 315,
                    ArcAngle = 120,
                },
                new SticksFlick
                {
                    StartTime = 1250,
                    Side = StickSide.Right,
                    Angle = 90,
                },
                new SticksHold
                {
                    StartTime = 1600,
                    Duration = 800,
                    Side = StickSide.Right,
                    Angle = 210,
                },
                new SticksFlick
                {
                    StartTime = 2350,
                    Side = StickSide.Left,
                    Angle = 30,
                });
            var processor = new SticksScoreProcessor(new SticksRuleset());

            processor.ApplyBeatmap(beatmap);
            applyPerfectResultsChronologically(processor, beatmap);

            Assert.Multiple(() =>
            {
                Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000),
                    "A real perfect play must use the same chronological judgement order as maximum-score simulation.");
                Assert.That(processor.MaximumTotalScore, Is.EqualTo(1_000_000));
                Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
                Assert.That(processor.HighestCombo.Value, Is.EqualTo(processor.MaximumCombo));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestPerfectScoreIsIndependentOfSimultaneousHeadAndCheckpointOrder(bool clickHold)
        {
            SticksHitObject sustain = clickHold
                ? new SticksClickHold { StartTime = 1000, Duration = 1000 }
                : new SticksSlider { StartTime = 1000, Duration = 1000, ArcAngle = 80 };
            var map = createBeatmap(sustain,
                new SticksFlick { StartTime = 1500, Side = StickSide.Right },
                new SticksFlick { StartTime = 2000, Side = StickSide.Right });
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(map);
            // Input can resolve a head before another drawable's tick or tail in the same frame.
            var results = map.HitObjects.SelectMany(enumerateRecursively).OrderBy(n => n.GetEndTime())
                .ThenBy(n => n is SticksHoldTick or SticksSliderTick or SticksHoldTail or SticksSliderTail)
                .Select(n => new JudgementResult(n, n.Judgement) { Type = n.Judgement.MaxResult }).ToArray();
            foreach (var r in results)
                processor.ApplyResult(r);
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            Assert.That(processor.Combo.Value, Is.EqualTo(processor.MaximumCombo));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000));

            var tail = results.Last();
            processor.RevertResult(tail);
            Assert.That(processor.TotalScore.Value, Is.LessThan(1_000_000));
            tail.Type = HitResult.IgnoreMiss;
            processor.ApplyResult(tail);
            Assert.That(processor.TotalScore.Value, Is.LessThan(1_000_000));
            processor.RevertResult(tail);
            tail.Type = HitResult.SliderTailHit;
            processor.ApplyResult(tail);
            Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000));
        }

        [Test]
        public void TestSingleReorderedTailOnALongMapCannotCostOnePoint()
        {
            // 533 heads, 133 ticks, 235 tails. Swap just the 60th combo's tail with the
            // next simultaneous head, keeping every individual grade perfect.
            var notes = new List<SticksHitObject>();
            for (int i = 0; i < 533; i++)
            {
                double time = (i + 1) * 1000;
                notes.Add(i < 235
                    ? new SticksSlider { StartTime = time, Duration = i == 19 ? 1000 : i < 133 ? 800 : 300, Side = (StickSide)(i % 2) }
                    : new SticksFlick { StartTime = time });
            }
            var map = createBeatmap(notes.ToArray());
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(map);
            var results = map.HitObjects.SelectMany(enumerateRecursively).OrderBy(n => n.GetEndTime())
                .ThenBy(n => n is SticksSliderTail)
                .Select(n => new JudgementResult(n, n.Judgement) { Type = n.Judgement.MaxResult }).ToArray();
            foreach (var r in results)
                processor.ApplyResult(r);
            Assert.That(processor.Combo.Value, Is.EqualTo(901));
            Assert.That(processor.Statistics[HitResult.Great], Is.EqualTo(1066));
            Assert.That(processor.Statistics[HitResult.LargeTickHit], Is.EqualTo(133));
            Assert.That(processor.Statistics[HitResult.SliderTailHit], Is.EqualTo(235));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000));
            processor.RevertResult(results.Last());
            results.Last().Type = HitResult.Ok;
            processor.ApplyResult(results.Last());
            Assert.That(processor.TotalScore.Value, Is.LessThan(1_000_000));
        }

        [Test]
        public void TestEitherComponentMissMakesWholeNoteMiss()
        {
            var processor = new SticksScoreProcessor(new SticksRuleset());
            (HitResult timing, HitResult angle) = SticksHitObject.ResolveComponentResults(HitResult.Great, HitResult.Miss);
            processor.ApplyResult(result(new SticksFlick(), timing));
            processor.ApplyResult(result(new SticksAngleComponent(), angle));

            Assert.Multiple(() =>
            {
                Assert.That(processor.Combo.Value, Is.Zero);
                Assert.That(processor.HighestCombo.Value, Is.Zero);
                Assert.That(processor.Accuracy.Value, Is.Zero);
            });
        }

        [TestCase(0.85f)]
        [TestCase(0.95f)]
        public void TestRecordedFlickReplaysWithIdenticalJudgementAndScore(float threshold)
        {
            const double note_time = 1000;
            const float target_angle = 20;
            const float played_angle = 32;

            Vector2 direction = new Vector2(
                System.MathF.Cos(played_angle * System.MathF.PI / 180),
                System.MathF.Sin(played_angle * System.MathF.PI / 180));
            var frames = new List<SticksReplayFrame>
            {
                new SticksReplayFrame(900, Vector2.Zero, Vector2.Zero),
                new SticksReplayFrame(990, direction * 0.75f, Vector2.Zero),
                new SticksReplayFrame(1008, direction * (threshold + 0.01f), Vector2.Zero),
                new SticksReplayFrame(1040, direction * (threshold + 0.01f), Vector2.Zero),
            };

            var originalInput = new SticksInputTracker { ActivationThreshold = threshold };
            foreach (SticksReplayFrame frame in frames)
                originalInput.Update(StickSide.Left, frame.LeftStick, frame.Time);

            var replay = new Replay { Frames = frames.Cast<ReplayFrame>().ToList() };
            var provider = new SticksReplayInputProvider();
            var replayHandler = new SticksFramedReplayInputHandler(replay, provider, flickActivationThreshold: threshold);
            var replayedInput = new SticksInputTracker();

            foreach (double time in new[] { 900d, 990, note_time, 1008, 1040 })
            {
                Assert.That(replayHandler.SetFrameFromTime(time), Is.EqualTo(time));
                replayHandler.CollectPendingInputs(new List<IInput>());
                (Vector2 left, _) = provider.Snapshot();
                replayedInput.ActivationThreshold = provider.FlickActivationThreshold;
                replayedInput.Update(StickSide.Left, left, time);

                if (time == note_time)
                    Assert.That(replayedInput.SequenceFor(StickSide.Left), Is.Zero,
                        "Playback must not interpolate across the activation threshold before the recorded edge sample.");
            }

            SticksInputTracker.FlickEvent originalFlick = originalInput.LastFlickFor(StickSide.Left);
            SticksInputTracker.FlickEvent replayedFlick = replayedInput.LastFlickFor(StickSide.Left);

            SticksFlick hitObject = createFlick(note_time, StickSide.Left, target_angle);
            (HitResult originalTiming, HitResult originalAngle) = resultsFor(hitObject, originalFlick);
            (HitResult replayTiming, HitResult replayAngle) = resultsFor(hitObject, replayedFlick);
            SticksScoreProcessor originalScore = score(hitObject, originalTiming, originalAngle);
            SticksScoreProcessor replayScore = score(hitObject, replayTiming, replayAngle);

            Assert.Multiple(() =>
            {
                Assert.That(replayedFlick.Sequence, Is.EqualTo(originalFlick.Sequence));
                Assert.That(replayedFlick.Time, Is.EqualTo(originalFlick.Time));
                Assert.That(replayedFlick.Angle, Is.EqualTo(originalFlick.Angle).Within(0.0001));
                Assert.That((replayTiming, replayAngle), Is.EqualTo((originalTiming, originalAngle)));
                Assert.That(replayScore.TotalScore.Value, Is.EqualTo(originalScore.TotalScore.Value));
                Assert.That(replayScore.Accuracy.Value, Is.EqualTo(originalScore.Accuracy.Value));
                Assert.That(replayScore.Combo.Value, Is.EqualTo(originalScore.Combo.Value));
            });
        }

        [TestCase(HitResult.Great, HitResult.Great, HitResult.Perfect)]
        [TestCase(HitResult.Great, HitResult.Ok, HitResult.Great)]
        [TestCase(HitResult.Ok, HitResult.Great, HitResult.Great)]
        [TestCase(HitResult.Meh, HitResult.Great, HitResult.Good)]
        [TestCase(HitResult.Ok, HitResult.Ok, HitResult.Ok)]
        [TestCase(HitResult.Meh, HitResult.Ok, HitResult.Meh)]
        [TestCase(HitResult.Great, HitResult.Miss, HitResult.Miss)]
        [TestCase(HitResult.Miss, HitResult.Great, HitResult.Miss)]
        public void TestCombinedJudgementPalette(HitResult timing, HitResult angle, HitResult expected) =>
            Assert.That(SticksJudgementDisplay.CombinedResult(timing, angle), Is.EqualTo(expected));

        [Test]
        public void TestJudgementFeedbackPairsInterleavedNotesIndependently()
        {
            SticksFlick first = createFlick(1000, StickSide.Left, 0);
            SticksFlick second = createFlick(1000, StickSide.Right, 180);
            var firstAngle = (SticksAngleComponent)first.NestedHitObjects.Single();
            var secondAngle = (SticksAngleComponent)second.NestedHitObjects.Single();
            var display = new SticksJudgementDisplay { Clock = new FramedClock(new ManualClock()) };

            // This is the ordering that a simultaneous chord is allowed to produce. A single
            // pending timing slot would overwrite the first note before either angle arrived.
            display.Process(result(first, HitResult.Great));
            display.Process(result(second, HitResult.Ok));
            display.Process(result(firstAngle, HitResult.Ok));

            Assert.That(display.LastResult, Is.EqualTo(HitResult.Great));

            display.Process(result(secondAngle, HitResult.Great));
            Assert.That(display.LastResult, Is.EqualTo(HitResult.Great));
        }

        [Test]
        public void TestJudgementFeedbackClearsPendingPairOnRevert()
        {
            SticksFlick flick = createFlick(1000, StickSide.Left, 0);
            var angle = (SticksAngleComponent)flick.NestedHitObjects.Single();
            var display = new SticksJudgementDisplay();
            JudgementResult timingResult = result(flick, HitResult.Great);

            display.Process(timingResult);
            display.Revert(timingResult);
            display.Process(result(angle, HitResult.Great));

            Assert.That(display.LastResult, Is.Null);
        }

        [Test]
        public void TestJudgementFeedbackUsesBoundedDotPool()
        {
            var display = new SticksJudgementDisplay();

            Assert.Multiple(() =>
            {
                Assert.That(display.Size.X, Is.EqualTo(SticksPlayfield.SIZE));
                Assert.That(display.Size.Y, Is.EqualTo(SticksPlayfield.SIZE));
                Assert.That(display.Children.Count, Is.EqualTo(SticksJudgementDisplay.MAX_DOTS));
                Assert.That(display.Children.All(dot => dot.Alpha == 0), Is.True);
            });
        }

        [Test]
        public void TestJudgementFeedbackDoesNotShowSuccessfulActionCheckpoints()
        {
            var display = new SticksJudgementDisplay();
            (SticksHitObject Object, HitResult Result)[] checkpoints =
            {
                (new SticksSliderTail(), HitResult.SliderTailHit),
                (new SticksHoldTail(), HitResult.SliderTailHit),
                (new SticksSliderRepeat(), HitResult.LargeTickHit),
                (new SticksSliderExtension(), HitResult.LargeTickHit),
            };

            foreach ((SticksHitObject hitObject, HitResult hitResult) in checkpoints)
            {
                display.ResetDisplay();
                display.Process(result(hitObject, hitResult));
                Assert.That(display.LastResult, Is.Null, hitObject.GetType().Name);
                Assert.That(display.Children.All(dot => dot.Alpha == 0), Is.True);
            }
        }

        [Test]
        public void TestJudgementFeedbackDoesNotShowTrackingTicks()
        {
            var display = new SticksJudgementDisplay();

            display.Process(result(new SticksSliderTick(), HitResult.LargeTickHit));
            display.Process(result(new SticksHoldTick(), HitResult.LargeTickHit));

            Assert.That(display.LastResult, Is.Null);
        }

        [Test]
        public void TestJudgementFeedbackDoesNotDrawMisses()
        {
            SticksFlick flick = createFlick(1000, StickSide.Left, 0);
            var angle = (SticksAngleComponent)flick.NestedHitObjects.Single();
            var display = new SticksJudgementDisplay();

            display.Process(result(flick, HitResult.Great));
            display.Process(result(angle, HitResult.Miss));
            display.Process(result(new SticksSliderTail(), HitResult.IgnoreMiss));
            display.Process(result(new SticksSliderRepeat(), HitResult.LargeTickMiss));

            Assert.Multiple(() =>
            {
                Assert.That(display.LastResult, Is.Null);
                Assert.That(display.Alpha, Is.Zero);
            });
        }

        [Test]
        public void TestSliderHasIndependentHeadComponentsAndIgnoreParent()
        {
            var controlPoints = new ControlPointInfo();
            controlPoints.Add(0, new TimingControlPoint { BeatLength = 500 });

            var slider = new SticksSlider
            {
                StartTime = 1000,
                Duration = 1000,
                ArcAngle = 90,
            };

            slider.ApplyDefaults(controlPoints, new BeatmapDifficulty
            {
                OverallDifficulty = 5,
                SliderTickRate = 1,
            });

            SticksSliderHead head = (SticksSliderHead)slider.NestedHitObjects[0];

            Assert.Multiple(() =>
            {
                Assert.That(slider.CreateJudgement().MaxResult, Is.EqualTo(HitResult.IgnoreHit));
                Assert.That(head.AccuracyComponent, Is.EqualTo(SticksAccuracyComponent.Timing));
                Assert.That(head.NestedHitObjects, Has.One.TypeOf<SticksAngleComponent>());
                Assert.That(((SticksAngleComponent)head.NestedHitObjects[0]).AccuracyComponent, Is.EqualTo(SticksAccuracyComponent.Angle));
                Assert.That(slider.NestedHitObjects, Has.One.TypeOf<SticksSliderTail>());
                Assert.That(slider.NestedHitObjects, Has.One.TypeOf<SticksSliderTick>());
            });
        }

        [Test]
        public void TestHoldUsesIndependentSliderStyleCheckpoints()
        {
            var controlPoints = new ControlPointInfo();
            controlPoints.Add(0, new TimingControlPoint { BeatLength = 500 });

            var hold = new SticksHold
            {
                StartTime = 1000,
                Duration = 1600,
                Side = StickSide.Right,
                Angle = 135,
            };

            hold.ApplyDefaults(controlPoints, new BeatmapDifficulty
            {
                OverallDifficulty = 5,
                SliderTickRate = 1,
            });

            SticksHoldHead head = (SticksHoldHead)hold.NestedHitObjects[0];

            Assert.Multiple(() =>
            {
                Assert.That(hold.CreateJudgement().MaxResult, Is.EqualTo(HitResult.IgnoreHit));
                Assert.That(head.AccuracyComponent, Is.EqualTo(SticksAccuracyComponent.Timing));
                Assert.That(head.NestedHitObjects, Has.One.TypeOf<SticksAngleComponent>());
                Assert.That(hold.NestedHitObjects.OfType<SticksHoldTick>().Count(), Is.EqualTo(3));
                Assert.That(hold.NestedHitObjects, Has.One.TypeOf<SticksHoldTail>());
                Assert.That(((SticksHoldTail)hold.NestedHitObjects[hold.NestedHitObjects.Count - 1]).CreateJudgement().MinResult, Is.EqualTo(HitResult.IgnoreMiss));
            });
        }

        private static JudgementResult result(SticksHitObject hitObject, HitResult type) => new JudgementResult(hitObject, hitObject.CreateJudgement())
        {
            Type = type,
        };

        private static (HitResult Timing, HitResult Angle) resultsFor(SticksFlick hitObject, SticksInputTracker.FlickEvent flick)
        {
            HitResult timing = hitObject.HitWindows.ResultFor(flick.Time - hitObject.StartTime);
            HitResult angle = hitObject.ResultForCurrentAngleError(SticksHitObject.DeltaAngle(flick.Angle, hitObject.Angle));
            return SticksHitObject.ResolveComponentResults(timing, angle);
        }

        private static SticksScoreProcessor score(SticksFlick hitObject, HitResult timing, HitResult angle)
        {
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyResult(result(hitObject, timing));
            processor.ApplyResult(result((SticksAngleComponent)hitObject.NestedHitObjects.Single(), angle));
            return processor;
        }

        private static Beatmap<SticksHitObject> createBeatmap(params SticksHitObject[] hitObjects)
        {
            var ruleset = new SticksRuleset();
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = 4,
                OverallDifficulty = 5,
                ApproachRate = 8,
                SliderTickRate = 1,
            };
            var beatmap = new Beatmap<SticksHitObject>
            {
                BeatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, difficulty),
            };
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
            beatmap.HitObjects.AddRange(hitObjects);

            foreach (SticksHitObject hitObject in hitObjects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);

            return beatmap;
        }

        private static void applyPerfectResultsChronologically(SticksScoreProcessor processor, IBeatmap beatmap)
        {
            foreach (HitObject hitObject in beatmap.HitObjects.SelectMany(enumerateRecursively).OrderBy(hitObject => hitObject.GetEndTime()))
                processor.ApplyResult(new JudgementResult(hitObject, hitObject.Judgement) { Type = hitObject.Judgement.MaxResult });
        }

        private static IEnumerable<HitObject> enumerateRecursively(HitObject hitObject)
        {
            foreach (HitObject nested in hitObject.NestedHitObjects.SelectMany(enumerateRecursively))
                yield return nested;

            yield return hitObject;
        }

        private static SticksFlick createFlick(double startTime, StickSide side, float angle)
        {
            var flick = new SticksFlick
            {
                StartTime = startTime,
                Side = side,
                Angle = angle,
            };

            flick.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
            return flick;
        }
    }
}
