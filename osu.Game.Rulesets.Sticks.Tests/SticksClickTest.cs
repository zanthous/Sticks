using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Database;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Edit;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.Scoring;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Scoring;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksClickTest
    {
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void EachButtonRequiresFreshPress(bool shoulder, bool trigger, bool stick)
        {
            var input = new SticksClickInput();
            Assert.That(input.Update(shoulder, trigger, stick, false), Is.False, "A pre-held button must not hit.");
            Assert.That(input.Update(false, false, false, false), Is.False);
            Assert.That(input.Update(shoulder, trigger, stick, false), Is.True);
            Assert.That(input.Update(shoulder, trigger, stick, false), Is.False, "Holding must not repeat.");
        }

        [Test]
        public void StrumAcceptsOnlyStickButtonAndKeepsIndependentEdges()
        {
            var input = new SticksClickInput();
            input.Update(false, false, false, true);
            Assert.That(input.Update(true, false, false, true), Is.False);
            Assert.That(input.Update(true, true, false, true), Is.False);
            Assert.That(input.Update(true, true, true, true), Is.True);
            Assert.That(input.Update(true, true, true, false), Is.False, "Changing mode must not create a press.");
            input.Update(true, true, false, false);
            Assert.That(input.Update(true, true, true, false), Is.True, "Held L1/L2 must not swallow L3.");
        }

        [TestCase(0, HitResult.Great, 300)]
        [TestCase(75, HitResult.Ok, 100)]
        [TestCase(-75, HitResult.Ok, 100)]
        [TestCase(125, HitResult.Meh, 50)]
        [TestCase(160, HitResult.Miss, 0)]
        public void TimingGradesHaveFullNoteWeight(double offset, HitResult expected, int points)
        {
            var click = new SticksClick { StartTime = 1000, Angle = 237 };
            var beatmap = map(click);
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(beatmap);
            HitResult grade = click.HitWindows.ResultFor(offset);
            Assert.That(grade, Is.EqualTo(expected));
            Assert.That(click.NestedHitObjects.OfType<SticksAngleComponent>(), Is.Empty, "Click notes must have no aim judgement.");
            var weight = click.NestedHitObjects.Single();
            var weightResult = new JudgementResult(weight, weight.Judgement) { Type = grade };
            var result = new JudgementResult(click, click.Judgement) { Type = grade };
            processor.ApplyResult(result);
            processor.ApplyResult(weightResult);
            Assert.That(processor.GetScoreProcessorStatistics().BaseScore, Is.EqualTo(points));
            Assert.That(processor.Accuracy.Value, Is.EqualTo(points / 300.0).Within(0.000001));
            Assert.That(processor.Combo.Value, Is.EqualTo(points > 0 ? 1 : 0));
            var score = new ScoreInfo();
            processor.PopulateScore(score);
            Assert.That(StandardisedScoreMigrationTools.ComputeAccuracy(score, processor), Is.EqualTo(points / 300.0).Within(0.000001));
            Assert.That(score.Statistics.GetValueOrDefault(expected), Is.EqualTo(2));
            Assert.That(score.Statistics.GetValueOrDefault(HitResult.Perfect), Is.Zero);
            processor.RevertResult(weightResult);
            processor.RevertResult(result);
            Assert.That(processor.Combo.Value, Is.Zero);
            Assert.That(processor.GetScoreProcessorStatistics().BaseScore, Is.Zero);
            Assert.That(processor.GetScoreProcessorStatistics().MaximumBaseScore, Is.Zero);
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
        }

        [Test]
        public void MixedMapPerfectScoreNormalisesToOneMillion()
        {
            var beatmap = map(new SticksClick { StartTime = 1000 },
                new SticksFlick { StartTime = 1500 },
                new SticksHold { StartTime = 2000, Duration = 1000 },
                new SticksClick { StartTime = 2500 },
                new SticksSlice { StartTime = 3500 },
                new SticksSlice { StartTime = 4000, Direction = SticksSliceDirection.Counterclockwise });
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(beatmap);
            foreach (HitObject hitObject in beatmap.HitObjects.SelectMany(flatten).OrderBy(h => h.GetEndTime()))
                processor.ApplyResult(new JudgementResult(hitObject, hitObject.Judgement) { Type = hitObject.Judgement.MaxResult });
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000));
            var score = new ScoreInfo();
            processor.PopulateScore(score);
            Assert.That(StandardisedScoreMigrationTools.ComputeAccuracy(score, processor), Is.EqualTo(1));
        }

        [TestCase(StickSide.Left)]
        [TestCase(StickSide.Right)]
        public void ClickRoundTripsThroughAuthoredCarrier(StickSide side)
        {
            var click = new SticksClick { StartTime = 1234.5, Side = side, Angle = 219 };
            var carrier = SticksAuthoredBeatmapCodec.CreateLegacyProxy(click);
            Assert.That(SticksAuthoredBeatmapCodec.TryDecode(carrier, out SticksHitObject restored), Is.True);
            Assert.That(restored, Is.TypeOf<SticksClick>());
            Assert.That(restored.Side, Is.EqualTo(side));
            Assert.That(restored.StartTime, Is.EqualTo(click.StartTime));
            click.EnsureLegacyEditorMarker();
            click.Side = side == StickSide.Left ? StickSide.Right : StickSide.Left;
            Assert.That(SticksAuthoredBeatmapCodec.TryDecode(click, out restored), Is.True);
            Assert.That(restored.Side, Is.EqualTo(click.Side));
        }

        [Test]
        public void ReplayStoresBothStickButtons()
        {
            using var storage = new TemporaryNativeStorage("sticks-click-replay");
            var store = new SticksReplayStore(storage);
            var score = new Score();
            score.Replay.Frames.Add(new SticksReplayFrame(0, Vector2.Zero, Vector2.Zero));
            score.Replay.Frames.Add(new SticksReplayFrame(1000, Vector2.UnitX, -Vector2.UnitX,
                leftTrigger: true, rightShoulder: true, leftStickButton: true, rightStickButton: true));
            Assert.That(store.Save(score), Is.True);
            var restored = new Score { ScoreInfo = score.ScoreInfo };
            Assert.That(store.TryRestore(restored), Is.True);
            for (int i = 0; i < score.Replay.Frames.Count; i++)
                Assert.That(restored.Replay.Frames[i].IsEquivalentTo(score.Replay.Frames[i]), Is.True);
            var provider = new SticksReplayInputProvider();
            provider.Update(Vector2.Zero, Vector2.Zero, leftStickButton: true, rightStickButton: true);
            Assert.That(provider.SnapshotWithAllButtons().LeftStickButton, Is.True);
            provider.Deactivate();
            Assert.That(provider.SnapshotWithAllButtons().RightStickButton, Is.False);
        }

        [Test]
        public void AutoplayClicksDoNotInterruptSameHandHold()
        {
            var beatmap = map(new SticksHold { StartTime = 1000, Duration = 2000, Angle = 90 },
                new SticksClick { StartTime = 1500 },
                new SticksClick { StartTime = 1500, Side = StickSide.Right },
                new SticksClick { StartTime = 1700 });
            var frames = new SticksAutoGenerator(beatmap).Generate().Frames.Cast<SticksReplayFrame>().ToArray();
            foreach (var frame in frames.Where(frame => frame.Time >= 1499 && frame.Time <= 1701))
                Assert.That(frame.LeftStick.Y, Is.EqualTo(1).Within(0.00001));
            Assert.That(frames.Single(frame => frame.Time == 1500).LeftStickButton, Is.True);
            Assert.That(frames.Single(frame => frame.Time == 1500).RightStickButton, Is.True);
            Assert.That(frames.Single(frame => frame.Time == 1501).LeftStickButton, Is.False);
            Assert.That(frames.Single(frame => frame.Time == 1700).LeftStickButton, Is.True);
        }

        [Test]
        public void ClickDifficultyIgnoresAngleAndCircleSize()
        {
            var clicks = Enumerable.Range(0, 20).Select(i => new SticksClick { StartTime = 1000 + i * 250 }).ToArray();
            var beatmap = map(clicks);
            var first = SticksDifficultyModel.CalculateOrdered(clicks, 1, 5);
            for (int i = 0; i < clicks.Length; i++)
            {
                clicks[i].Angle = i * 37;
                clicks[i].ApplyDefaults(beatmap.ControlPointInfo, new BeatmapDifficulty { CircleSize = 10, OverallDifficulty = 5 });
            }
            Assert.That(SticksDifficultyModel.CalculateOrdered(clicks, 1, 5), Is.EqualTo(first));
        }

        [Test]
        public void ClickHoldScoresExactlyOneFullHeadPlusTicksAndTail()
        {
            var hold = new SticksClickHold { StartTime = 1000, Duration = 1250, Side = StickSide.Right };
            var beatmap = map(hold);
            Assert.That(hold.NestedHitObjects.Select(n => n.StartTime), Is.EqualTo(new[] { 1000d, 1500, 2000, 2250 }));
            Assert.That(hold.NestedHitObjects[0], Is.TypeOf<SticksClick>());
            Assert.That(hold.NestedHitObjects[0].NestedHitObjects.Single(), Is.TypeOf<SticksClick.TimingWeight>());
            Assert.That(hold.NestedHitObjects.OfType<SticksHitObject>().All(n => n.Side == StickSide.Right), Is.True);
            var processor = new SticksScoreProcessor(new SticksRuleset());
            processor.ApplyBeatmap(beatmap);
            foreach (HitObject obj in flatten(hold).OrderBy(h => h.GetEndTime()))
                processor.ApplyResult(new JudgementResult(obj, obj.Judgement) { Type = obj.Judgement.MaxResult });
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(1_000_000));
            var score = new ScoreInfo();
            processor.PopulateScore(score);
            Assert.That(score.Statistics.GetValueOrDefault(HitResult.Great), Is.EqualTo(2));
            Assert.That(score.Statistics.GetValueOrDefault(HitResult.LargeTickHit), Is.EqualTo(2));
            Assert.That(score.Statistics.GetValueOrDefault(HitResult.SliderTailHit), Is.EqualTo(1));
            var attributes = (SticksDifficultyAttributes)new SticksDifficultyCalculator(beatmap.BeatmapInfo.Ruleset,
                new FlatWorkingBeatmap(beatmap)).Calculate();
            Assert.That(attributes.AccuracyObjectCount, Is.EqualTo(1));
            Assert.That(attributes.ClickObjectCount, Is.EqualTo(1));
            Assert.That(attributes.TrackingObjectCount, Is.EqualTo(2));
            Assert.That(attributes.TailObjectCount, Is.EqualTo(1));
            Assert.That(attributes.MaxCombo, Is.EqualTo(processor.HighestCombo.Value));
        }

        [Test]
        public void ClickHoldDifficultyAccountsForDurationWithoutAim()
        {
            var holds = Enumerable.Range(0, 10).Select(i => new SticksClickHold
                { StartTime = 1000 + i * 1000, Duration = 850 }).ToArray();
            var beatmap = map(holds);
            var first = SticksDifficultyModel.CalculateOrdered(holds, 1, 5);
            foreach (var hold in holds)
            {
                hold.Angle = (float)hold.StartTime % 360;
                hold.ApplyDefaults(beatmap.ControlPointInfo, new BeatmapDifficulty { CircleSize = 10, OverallDifficulty = 5 });
            }
            Assert.That(SticksDifficultyModel.CalculateOrdered(holds, 1, 5), Is.EqualTo(first));
            foreach (var hold in holds) hold.Duration = 200;
            Assert.That(SticksDifficultyModel.CalculateOrdered(holds, 1, 5).Mechanical, Is.LessThan(first.Mechanical));
            Assert.That(first.Control, Is.Positive);
        }

        [Test]
        public void ClickHoldInspectorRetainsMarkersAndCopiesBothSides()
        {
            var hold = new SticksClickHold { StartTime = 1200, Duration = 600 };
            SticksHitObject[] selection = { hold };
            hold.EnsureLegacyEditorMarker();
            Assert.That(SticksInspectorEdits.TryPrepare(selection, new SticksInspectorEdit { Duration = 0 }, null, out _, out _), Is.False);
            Assert.That(SticksInspectorEdits.TryPrepare(selection, new SticksInspectorEdit { EndTime = 2100.125 }, 2000, out _, out _), Is.False);
            Assert.That(SticksInspectorEdits.TryPrepare(selection, new SticksInspectorEdit { EndTime = 2100.125 }, null, out var edit, out var error), Is.True, error);
            edit.Single().Apply();
            Assert.That(SticksAuthoredBeatmapCodec.TryDecode(hold, out var restored), Is.True);
            Assert.That(restored, Is.TypeOf<SticksClickHold>());
            Assert.That(((SticksClickHold)restored!).Duration, Is.EqualTo(900.125));
            Assert.That(SticksInspectorStickEdits.TryPrepare(selection, selection, null, out var both, out error), Is.True, error);
            Assert.That(both.Additions.Single(), Is.TypeOf<SticksClickHold>());
            Assert.That(((SticksClickHold)both.Additions.Single()).Duration, Is.EqualTo(hold.Duration));
            Assert.That(SticksInspectorStickEdits.IsBoth(both.Selection), Is.True);
            ((SticksClickHold)both.Additions.Single()).Duration++;
            Assert.That(SticksInspectorStickEdits.IsBoth(both.Selection), Is.False);
            Assert.That(SticksClickSustain.Spans(SticksClickNoteStyle.OpenArc, null), Is.EqualTo((180f, 180f)));
            Assert.That(SticksClickSustain.Spans(SticksClickNoteStyle.OpenArc, StickSide.Left), Is.EqualTo((90f, 90f)));
            Assert.That(SticksClickSustain.Spans(SticksClickNoteStyle.OpenArc, StickSide.Right), Is.EqualTo((90f, 90f)));
        }

        [Test]
        public void AutoplayKeepsButtonDownAcrossSameHandStickAndOtherButton()
        {
            var beatmap = map(new SticksClickHold { StartTime = 1000, Duration = 1100 },
                new SticksFlick { StartTime = 1200, Angle = 90 },
                new SticksClick { StartTime = 1500, Side = StickSide.Right },
                new SticksClick { StartTime = 2200 });
            var frames = new SticksAutoGenerator(beatmap).Generate().Frames.Cast<SticksReplayFrame>().ToArray();
            Assert.That(frames.Where(f => f.Time >= 1000 && f.Time <= 2100).All(f => f.LeftStickButton), Is.True);
            Assert.That(frames.Single(f => f.Time == 1200).LeftStick.Y, Is.EqualTo(1).Within(0.001));
            Assert.That(frames.Single(f => f.Time == 1500).RightStickButton, Is.True);
            Assert.That(frames.Single(f => f.Time == 2100).LeftStickButton, Is.True);
            Assert.That(frames.Single(f => f.Time == 2101).LeftStickButton, Is.False);
            Assert.That(frames.Single(f => f.Time == 2200).LeftStickButton, Is.True);
        }

        private static Beatmap<SticksHitObject> map(params SticksHitObject[] objects)
        {
            var difficulty = new BeatmapDifficulty { OverallDifficulty = 5, CircleSize = 4, SliderTickRate = 1 };
            var beatmap = new Beatmap<SticksHitObject> { BeatmapInfo = new BeatmapInfo(new SticksRuleset().RulesetInfo, difficulty) };
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
            beatmap.HitObjects.AddRange(objects);
            foreach (var hitObject in objects)
                hitObject.ApplyDefaults(beatmap.ControlPointInfo, difficulty);
            return beatmap;
        }

        private static IEnumerable<HitObject> flatten(HitObject hitObject)
        {
            yield return hitObject;
            foreach (var nested in hitObject.NestedHitObjects.SelectMany(flatten))
                yield return nested;
        }
    }
}
