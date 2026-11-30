using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Difficulty;
using osu.Game.Rulesets.Sticks.Edit.Setup;
using osu.Game.Rulesets.Sticks.Mods;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.Sticks.Scoring;
using osu.Game.Scoring;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksScoreIntegrationTest
    {
        [Test]
        public void TestAngleErrorIsRetainedInHitEventAndRewindsCleanly()
        {
            var processor = new SticksScoreProcessor(new SticksRuleset());
            var angle = new SticksAngleComponent { HitError = 12.5f };
            JudgementResult hit = result(angle, HitResult.Ok);

            processor.ApplyResult(hit);

            Assert.Multiple(() =>
            {
                Assert.That(processor.HitEvents, Has.Count.EqualTo(1));
                Assert.That(processor.HitEvents[0].Position, Is.Not.Null);
                Assert.That(processor.HitEvents[0].Position!.Value.X, Is.EqualTo(12.5f));
            });

            processor.RevertResult(hit);
            Assert.That(processor.HitEvents, Is.Empty);

            angle.HitError = null;
            processor.ApplyResult(result(angle, HitResult.Miss));
            Assert.That(processor.HitEvents.Single().Position, Is.Null,
                "A timeout or otherwise unmeasured miss must not reuse an earlier angle error.");
        }

        [Test]
        public void TestSticksStatisticsSeparateTimingAngleTrackingAndTails()
        {
            var timing = new SticksFlick();
            var angleA = new SticksAngleComponent();
            var angleB = new SticksAngleComponent();

            HitEvent[] events =
            {
                hitEvent(-12, HitResult.Great, timing),
                hitEvent(0, HitResult.Great, angleA, new Vector2(5, 0)),
                hitEvent(0, HitResult.Ok, angleB, new Vector2(15, 0)),
                hitEvent(0, HitResult.LargeTickHit, new SticksSliderTick()),
                hitEvent(0, HitResult.LargeTickMiss, new SticksHoldTick()),
                hitEvent(0, HitResult.SliderTailHit, new SticksSliderTail()),
                hitEvent(0, HitResult.IgnoreMiss, new SticksHoldTail()),
            };

            SticksScoreStatistics.Summary summary = SticksScoreStatistics.Calculate(events);

            Assert.Multiple(() =>
            {
                Assert.That(summary.TimingEvents, Has.Count.EqualTo(1));
                Assert.That(summary.AverageAngleError, Is.EqualTo(10).Within(0.001));
                Assert.That(summary.AngleError95thPercentile, Is.EqualTo(14.5).Within(0.001));
                Assert.That(summary.TrackingHits, Is.EqualTo(1));
                Assert.That(summary.TrackingTotal, Is.EqualTo(2));
                Assert.That(summary.TailHits, Is.EqualTo(1));
                Assert.That(summary.TailTotal, Is.EqualTo(2));
            });
        }

        [Test]
        public void TestPerformanceUsesSeparateStandardStyleComponents()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            var performance = (SticksPerformanceAttributes)calculator.Calculate(perfectScore(), attributes);

            double expectedTotal = Math.Pow(
                Math.Pow(performance.Mechanical, SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT)
                + Math.Pow(performance.Reading, SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT)
                + Math.Pow(performance.Control, SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT)
                + Math.Pow(performance.Coordination, SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT)
                + Math.Pow(performance.Accuracy, SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT),
                1 / SticksPerformanceCalculator.PERFORMANCE_NORM_EXPONENT)
                * SticksPerformanceCalculator.PERFORMANCE_BASE_MULTIPLIER;

            Assert.Multiple(() =>
            {
                Assert.That(performance.Mechanical, Is.GreaterThan(0));
                Assert.That(performance.Reading, Is.GreaterThan(0));
                Assert.That(performance.Control, Is.GreaterThan(0));
                Assert.That(performance.Coordination, Is.GreaterThan(0));
                Assert.That(performance.Accuracy, Is.GreaterThan(0));
                Assert.That(performance.Total, Is.EqualTo(expectedTotal).Within(0.0000001));
                Assert.That(SticksPerformanceCalculator.DifficultyToPerformance(3), Is.EqualTo(108),
                    "Skill difficulty must use osu!standard's 4 * difficulty^3 conversion.");
                Assert.That(new SticksRuleset().CreatePerformanceCalculator(), Is.TypeOf<SticksPerformanceCalculator>());
            });
        }

        [Test]
        public void TestDedicatedAccuracyUsesStandardFormulaAndExcludesTracking()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            ScoreInfo perfect = perfectScore();
            ScoreInfo droppedTracking = perfectScore(trackingHits: 10, trackingMisses: 10, maxCombo: 80);

            var perfectPerformance = (SticksPerformanceAttributes)calculator.Calculate(perfect, attributes);
            var droppedPerformance = (SticksPerformanceAttributes)calculator.Calculate(droppedTracking, attributes);
            double expectedAccuracy = Math.Pow(1.52163, 5) * 2.83 * Math.Pow(100 / 1000.0, 0.3);

            Assert.Multiple(() =>
            {
                Assert.That(perfectPerformance.Accuracy, Is.EqualTo(expectedAccuracy).Within(0.0000001));
                Assert.That(droppedPerformance.Accuracy, Is.EqualTo(perfectPerformance.Accuracy).Within(0.0000001),
                    "Tracking must not be counted once in head accuracy and then penalised a second time.");
                Assert.That(droppedPerformance.Control, Is.LessThan(perfectPerformance.Control));
                Assert.That(droppedPerformance.Total, Is.LessThan(perfectPerformance.Total));
                Assert.That(droppedPerformance.EffectiveMissCount, Is.GreaterThan(0));
            });
        }

        [Test]
        public void TestStoredScoreFallbackRemovesTrackingFromHeadAccuracy()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            var storedScore = new ScoreInfo
            {
                // Deliberately includes the dropped tick. The PP accuracy component must instead
                // reconstruct head-only accuracy from the native head result statistics.
                Accuracy = 0.5,
                MaxCombo = 80,
            };
            storedScore.Statistics[HitResult.Great] = 200;
            storedScore.Statistics[HitResult.LargeTickHit] = 19;
            storedScore.Statistics[HitResult.LargeTickMiss] = 1;
            storedScore.Statistics[HitResult.SliderTailHit] = 10;

            var performance = (SticksPerformanceAttributes)calculator.Calculate(storedScore, attributes);
            double expectedAccuracy = Math.Pow(1.52163, 5) * 2.83 * Math.Pow(100 / 1000.0, 0.3);

            Assert.Multiple(() =>
            {
                Assert.That(performance.Accuracy, Is.EqualTo(expectedAccuracy).Within(0.0000001));
                Assert.That(performance.EffectiveMissCount, Is.GreaterThan(0));
            });
        }

        [Test]
        public void TestHeadAccuracyAffectsSkillsByStandardComponentRules()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            var perfect = (SticksPerformanceAttributes)calculator.Calculate(perfectScore(), attributes);
            var inaccurate = (SticksPerformanceAttributes)calculator.Calculate(
                scoreWithHeadResults(90, 10, 0, 0, 20, 0, 10, 130), attributes);

            Assert.Multiple(() =>
            {
                Assert.That(inaccurate.Mechanical, Is.LessThan(perfect.Mechanical));
                Assert.That(inaccurate.Reading, Is.LessThan(perfect.Reading));
                Assert.That(inaccurate.Control, Is.LessThan(perfect.Control));
                Assert.That(inaccurate.Coordination, Is.LessThan(perfect.Coordination));
                Assert.That(inaccurate.Accuracy, Is.LessThan(perfect.Accuracy));
                Assert.That(inaccurate.Total, Is.LessThan(perfect.Total));
            });
        }

        [Test]
        public void TestComboIsBreakEvidenceRatherThanGlobalMultiplier()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            ScoreInfo fullCombo = perfectScore(maxCombo: 130);
            ScoreInfo lowerComboWithoutRecordedBreak = perfectScore(maxCombo: 65);

            double fullComboPerformance = calculator.Calculate(fullCombo, attributes).Total;
            double lowerComboPerformance = calculator.Calculate(lowerComboWithoutRecordedBreak, attributes).Total;

            Assert.That(lowerComboPerformance, Is.EqualTo(fullComboPerformance).Within(0.0000001),
                "As in current osu!standard, combo may locate recorded breaks but cannot create misses on its own.");
        }

        [Test]
        public void TestMechanicalAllocatesMistakesWorstCaseOntoRelevantNotes()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes concentrated = performanceAttributes();
            concentrated.MechanicalNoteCount = 15;

            SticksDifficultyAttributes sustained = performanceAttributes();
            sustained.MechanicalNoteCount = 80;

            ScoreInfo imperfectWithMisses = scoreWithHeadResults(80, 10, 0, 10, 20, 0, 10, 60);

            var concentratedPerf = (SticksPerformanceAttributes)calculator.Calculate(imperfectWithMisses, concentrated);
            var sustainedPerf = (SticksPerformanceAttributes)calculator.Calculate(imperfectWithMisses, sustained);

            // Exhausting all relevant mechanical notes (15 + (100 - 15) * 0.1 = 23.5) must zero Mechanical PP,
            // matching osu!standard's Speed calculation rather than falling back to TimingAccuracy.
            ScoreInfo exhaustedRelevantNotes = scoreWithHeadResults(75, 0, 0, 25, 20, 0, 10, 40);
            var exhaustedPerf = (SticksPerformanceAttributes)calculator.Calculate(exhaustedRelevantNotes, concentrated);

            Assert.Multiple(() =>
            {
                Assert.That(concentratedPerf.Mechanical, Is.LessThan(sustainedPerf.Mechanical),
                    "Concentrating timing mistakes onto fewer mechanically relevant notes must lower Mechanical PP.");
                Assert.That(exhaustedPerf.Mechanical, Is.Zero,
                    "Missing at least as many heads as the relevant mechanical note pool must zero Mechanical PP.");
                Assert.That(exhaustedPerf.Reading, Is.GreaterThan(0));
            });
        }

        [Test]
        public void TestPartialScoreCannotManufactureUnrecordedGreatsInMechanical()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            attributes.AccuracyObjectCount = 100;
            attributes.MechanicalNoteCount = 30;

            // Only 20 timing judgements recorded on a 100-object map, all missed: must zero Mechanical
            // rather than padding up to 100 and filling unrecorded slots with Greats.
            ScoreInfo partialAllMiss = scoreWithHeadResults(0, 0, 0, 20, 0, 0, 0, 0);
            var partialAllMissPerf = (SticksPerformanceAttributes)calculator.Calculate(partialAllMiss, attributes);

            // Partial record with 10 Greats and 10 Misses must not exceed a 20-note map with the same counts.
            ScoreInfo partialHalfMiss = scoreWithHeadResults(10, 0, 0, 10, 0, 0, 0, 10);
            SticksDifficultyAttributes twentyNoteMap = performanceAttributes();
            twentyNoteMap.AccuracyObjectCount = 20;
            twentyNoteMap.MechanicalNoteCount = 20;
            var partialHalfPerf = (SticksPerformanceAttributes)calculator.Calculate(partialHalfMiss, attributes);
            var fullTwentyPerf = (SticksPerformanceAttributes)calculator.Calculate(partialHalfMiss, twentyNoteMap);

            Assert.Multiple(() =>
            {
                Assert.That(partialAllMissPerf.Mechanical, Is.Zero);
                Assert.That(partialHalfPerf.Mechanical, Is.EqualTo(fullTwentyPerf.Mechanical).Within(1e-7));
            });
        }

        [Test]
        public void TestStoredScoreAggregateFallbackAppliesDeviationAndPreservesDirectionalMeh()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes directionalAttrs = performanceAttributes();
            directionalAttrs.StarRating = 10;
            directionalAttrs.MechanicalDifficulty = 12;
            directionalAttrs.ReadingDifficulty = 4.5;
            directionalAttrs.ControlDifficulty = 7;
            directionalAttrs.CoordinationDifficulty = 7;
            directionalAttrs.AccuracyObjectCount = 39;
            directionalAttrs.ClickObjectCount = 0;
            directionalAttrs.MechanicalNoteCount = 12;
            directionalAttrs.MechanicalDifficultStrainCount = 12;
            directionalAttrs.MaxCombo = 149;
            directionalAttrs.TrackingObjectCount = 76;
            directionalAttrs.TailObjectCount = 34;
            directionalAttrs.OverallDifficulty = 9;

            // Stored Realm score without HitEvents: 39 directional heads (78 raw head judgements),
            // 26 raw misses = 13 missed heads, 2 raw Mehs = 2 timing Mehs (angle cannot be Meh).
            var storedScore = new ScoreInfo
            {
                MaxCombo = 9,
                Accuracy = 0.5136,
                Statistics = new Dictionary<HitResult, int>
                {
                    [HitResult.Great] = 38,
                    [HitResult.Ok] = 12,
                    [HitResult.Meh] = 2,
                    [HitResult.Miss] = 26,
                    [HitResult.LargeTickHit] = 50,
                    [HitResult.LargeTickMiss] = 26,
                    [HitResult.SliderTailHit] = 13,
                },
                MaximumStatistics = new Dictionary<HitResult, int>
                {
                    [HitResult.Great] = 39,
                    [HitResult.SmallTickHit] = 39,
                    [HitResult.LargeTickHit] = 76,
                    [HitResult.SliderTailHit] = 34,
                },
            };

            // Compare against a live HitEvents score with identical totals (18G/6Ok/2Meh/13Miss timing, 20G/6Ok/0Meh/13Miss angle).
            var liveEvents = new List<HitEvent>();
            for (int i = 0; i < 18; i++) liveEvents.Add(hitEvent(0, HitResult.Great, new SticksFlick()));
            for (int i = 0; i < 6; i++) liveEvents.Add(hitEvent(0, HitResult.Ok, new SticksFlick()));
            for (int i = 0; i < 2; i++) liveEvents.Add(hitEvent(0, HitResult.Meh, new SticksFlick()));
            for (int i = 0; i < 13; i++) liveEvents.Add(hitEvent(0, HitResult.Miss, new SticksFlick()));
            for (int i = 0; i < 20; i++) liveEvents.Add(hitEvent(0, HitResult.Great, new SticksAngleComponent()));
            for (int i = 0; i < 6; i++) liveEvents.Add(hitEvent(0, HitResult.Ok, new SticksAngleComponent()));
            for (int i = 0; i < 13; i++) liveEvents.Add(hitEvent(0, HitResult.Miss, new SticksAngleComponent()));
            for (int i = 0; i < 50; i++) liveEvents.Add(hitEvent(0, HitResult.LargeTickHit, new SticksSliderTick()));
            for (int i = 0; i < 26; i++) liveEvents.Add(hitEvent(0, HitResult.LargeTickMiss, new SticksSliderTick()));
            for (int i = 0; i < 13; i++) liveEvents.Add(hitEvent(0, HitResult.SliderTailHit, new SticksSliderTail()));

            var liveScore = new ScoreInfo
            {
                MaxCombo = 9,
                Accuracy = 0.5136,
                HitEvents = liveEvents,
            };

            var storedPerf = (SticksPerformanceAttributes)calculator.Calculate(storedScore, directionalAttrs);
            var livePerf = (SticksPerformanceAttributes)calculator.Calculate(liveScore, directionalAttrs);

            // On an all-click map, 2 raw Mehs represent 1 timing Meh (clicks record timing twice),
            // giving slightly better deviation than 2 timing Mehs on a directional-only map.
            SticksDifficultyAttributes clickOnlyAttrs = performanceAttributes();
            clickOnlyAttrs.StarRating = directionalAttrs.StarRating;
            clickOnlyAttrs.MechanicalDifficulty = directionalAttrs.MechanicalDifficulty;
            clickOnlyAttrs.ReadingDifficulty = directionalAttrs.ReadingDifficulty;
            clickOnlyAttrs.ControlDifficulty = directionalAttrs.ControlDifficulty;
            clickOnlyAttrs.CoordinationDifficulty = directionalAttrs.CoordinationDifficulty;
            clickOnlyAttrs.AccuracyObjectCount = 39;
            clickOnlyAttrs.ClickObjectCount = 39;
            clickOnlyAttrs.MechanicalNoteCount = 12;
            clickOnlyAttrs.MechanicalDifficultStrainCount = 12;
            clickOnlyAttrs.MaxCombo = 149;
            clickOnlyAttrs.TrackingObjectCount = 76;
            clickOnlyAttrs.TailObjectCount = 34;
            clickOnlyAttrs.OverallDifficulty = 9;
            var clickOnlyPerf = (SticksPerformanceAttributes)calculator.Calculate(storedScore, clickOnlyAttrs);

            Assert.Multiple(() =>
            {
                Assert.That(storedPerf.Mechanical, Is.LessThan(20),
                    "Stored score must apply worst-case relevant-note allocation instead of linear TimingAccuracy.");
                Assert.That(Math.Abs(storedPerf.Total - livePerf.Total), Is.LessThan(3),
                    "Stored aggregate fallback should closely track the exact live HitEvents score.");
                Assert.That(storedPerf.Mechanical, Is.LessThan(clickOnlyPerf.Mechanical),
                    "Directional-only maps assign all raw Mehs to timing, unlike click-only maps where Meh is recorded twice.");
            });
        }

        [Test]
        public void TestProfileScoreCalculationReproducesLiveHitEventPerformance()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            attributes.AccuracyObjectCount = 110;
            attributes.ClickObjectCount = 10;

            var events = new List<HitEvent>();
            // 100 directional heads: asymmetrical timing vs angle splits.
            for (int i = 0; i < 82; i++) events.Add(hitEvent(0, HitResult.Great, new SticksFlick()));
            for (int i = 0; i < 10; i++) events.Add(hitEvent(0, HitResult.Ok, new SticksFlick()));
            for (int i = 0; i < 3; i++) events.Add(hitEvent(0, HitResult.Meh, new SticksFlick()));
            for (int i = 0; i < 5; i++) events.Add(hitEvent(0, HitResult.Miss, new SticksFlick()));
            for (int i = 0; i < 90; i++) events.Add(hitEvent(0, HitResult.Great, new SticksAngleComponent()));
            for (int i = 0; i < 5; i++) events.Add(hitEvent(0, HitResult.Ok, new SticksAngleComponent()));
            for (int i = 0; i < 5; i++) events.Add(hitEvent(0, HitResult.Miss, new SticksAngleComponent()));
            // 10 clicks.
            for (int i = 0; i < 7; i++) events.Add(hitEvent(0, HitResult.Great, new SticksClick()));
            for (int i = 0; i < 2; i++) events.Add(hitEvent(0, HitResult.Ok, new SticksClick()));
            events.Add(hitEvent(0, HitResult.Miss, new SticksClick()));
            // Tracking and tails.
            for (int i = 0; i < 17; i++) events.Add(hitEvent(0, HitResult.LargeTickHit, new SticksSliderTick()));
            for (int i = 0; i < 3; i++) events.Add(hitEvent(0, HitResult.LargeTickMiss, new SticksSliderTick()));
            for (int i = 0; i < 8; i++) events.Add(hitEvent(0, HitResult.SliderTailHit, new SticksSliderTail()));
            for (int i = 0; i < 2; i++) events.Add(hitEvent(0, HitResult.IgnoreMiss, new SticksSliderTail()));

            var liveScore = new ScoreInfo
            {
                MaxCombo = 55,
                Accuracy = 0.91,
                HitEvents = events,
            };

            var profileScore = new SticksProfileScore
            {
                MaxCombo = 55,
                Accuracy = 0.91,
                Judgements = new[] { 82, 10, 3, 5, 90, 5, 0, 5, 7, 2, 0, 1, 17, 3, 8, 2 },
            };

            var livePerf = (SticksPerformanceAttributes)calculator.Calculate(liveScore, attributes);
            SticksPerformanceAttributes profilePerf = calculator.Calculate(profileScore, attributes);

            Assert.Multiple(() =>
            {
                Assert.That(profilePerf.Mechanical, Is.EqualTo(livePerf.Mechanical).Within(1e-9));
                Assert.That(profilePerf.Reading, Is.EqualTo(livePerf.Reading).Within(1e-9));
                Assert.That(profilePerf.Control, Is.EqualTo(livePerf.Control).Within(1e-9));
                Assert.That(profilePerf.Coordination, Is.EqualTo(livePerf.Coordination).Within(1e-9));
                Assert.That(profilePerf.Accuracy, Is.EqualTo(livePerf.Accuracy).Within(1e-9));
                Assert.That(profilePerf.EffectiveMissCount, Is.EqualTo(livePerf.EffectiveMissCount).Within(1e-9));
                Assert.That(profilePerf.Total, Is.EqualTo(livePerf.Total).Within(1e-9));
            });
        }

        [Test]
        public void TestNoFailDoesNotChangePerformance()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();
            ScoreInfo score = scoreWithHeadResults(98, 0, 0, 2, 18, 2, 10, 60);
            double withoutNoFail = calculator.Calculate(score, attributes).Total;

            score.Mods = new Mod[] { new SticksModNoFail() };
            double withNoFail = calculator.Calculate(score, attributes).Total;

            Assert.That(withNoFail, Is.EqualTo(withoutNoFail).Within(0.0000001));
        }

        [Test]
        public void TestBeatmapAttributesOmitMapApproachRate()
        {
            var ruleset = new SticksRuleset();
            var beatmapInfo = new BeatmapInfo(ruleset.RulesetInfo, new BeatmapDifficulty
            {
                CircleSize = 4,
                ApproachRate = 10,
                OverallDifficulty = 5,
                DrainRate = 5,
            });

            var attributes = ruleset.GetBeatmapAttributesForDisplay(beatmapInfo, []).ToArray();

            Assert.Multiple(() =>
            {
                Assert.That(attributes.Select(attribute => attribute.Acronym), Is.EqualTo(new[] { "CS", "OD", "HP" }));
                Assert.That(attributes, Has.None.Matches<osu.Game.Rulesets.Difficulty.RulesetBeatmapAttribute>(attribute => attribute.Acronym == "AR"));
                Assert.That(attributes.Single(attribute => attribute.Acronym == "CS").AdditionalMetrics
                                      .Select(metric => metric.Name.ToString()),
                    Does.Contain("Primary hit angle"));
                Assert.That(attributes.Single(attribute => attribute.Acronym == "OD").AdditionalMetrics, Is.Not.Empty);
            });
        }

        [Test]
        public void TestEditorUsesSticksDifficultySection()
        {
            var sections = new SticksRuleset().CreateEditorSetupSections().ToArray();

            Assert.That(sections, Has.One.TypeOf<SticksDifficultySection>());
            Assert.That(sections, Has.None.TypeOf<osu.Game.Screens.Edit.Setup.DifficultySection>());
        }

        private static SticksDifficultyAttributes performanceAttributes() => new SticksDifficultyAttributes
        {
            StarRating = 5,
            MaxCombo = 130,
            MechanicalDifficulty = 2.5,
            ReadingDifficulty = 2,
            ControlDifficulty = 1.8,
            CoordinationDifficulty = 1.5,
            MechanicalDifficultStrainCount = 25,
            MechanicalNoteCount = 30,
            ReadingDifficultStrainCount = 20,
            ControlDifficultStrainCount = 15,
            CoordinationDifficultStrainCount = 12,
            AccuracyObjectCount = 100,
            TrackingObjectCount = 20,
            TailObjectCount = 10,
            OverallDifficulty = 5,
            ClockRate = 1,
        };

        [Test]
        public void TestSimulatedPerfectScoreFromMaximumStatisticsMatchesLiveSS()
        {
            var calculator = new SticksPerformanceCalculator();
            SticksDifficultyAttributes attributes = performanceAttributes();

            // Matches osu.Game.Beatmaps.BeatmapDifficultyCache.computeDifficulty, which builds a
            // simulated perfect score for the post-song PerformanceBreakdownChart by copying
            // ScoreProcessor.MaximumStatistics into Statistics with empty HitEvents.
            var maximumStatistics = new Dictionary<HitResult, int>
            {
                [HitResult.Great] = attributes.AccuracyObjectCount,
                [HitResult.SmallTickHit] = attributes.AccuracyObjectCount,
                [HitResult.LargeTickHit] = attributes.TrackingObjectCount,
                [HitResult.SliderTailHit] = attributes.TailObjectCount,
            };

            var simulatedPerfect = new ScoreInfo
            {
                Passed = true,
                Accuracy = 1,
                MaxCombo = attributes.MaxCombo,
                Statistics = new Dictionary<HitResult, int>(maximumStatistics),
                MaximumStatistics = maximumStatistics,
            };

            var simulated = (SticksPerformanceAttributes)calculator.Calculate(simulatedPerfect, attributes);
            var liveSS = (SticksPerformanceAttributes)calculator.Calculate(perfectScore(attributes.TrackingObjectCount, 0, attributes.MaxCombo), attributes);

            Assert.Multiple(() =>
            {
                Assert.That(simulated.Total, Is.EqualTo(liveSS.Total).Within(1e-7));
                Assert.That(simulated.Mechanical, Is.EqualTo(liveSS.Mechanical).Within(1e-7));
                Assert.That(simulated.Reading, Is.EqualTo(liveSS.Reading).Within(1e-7));
                Assert.That(simulated.Control, Is.EqualTo(liveSS.Control).Within(1e-7));
                Assert.That(simulated.Coordination, Is.EqualTo(liveSS.Coordination).Within(1e-7));
                Assert.That(simulated.Accuracy, Is.EqualTo(liveSS.Accuracy).Within(1e-7));
            });
        }

        private static ScoreInfo perfectScore(int trackingHits = 20, int trackingMisses = 0, int maxCombo = 130) =>
            scoreWithHeadResults(100, 0, 0, 0, trackingHits, trackingMisses, 10, maxCombo);

        private static ScoreInfo scoreWithHeadResults(int great, int ok, int meh, int miss,
                                                      int trackingHits, int trackingMisses, int tailHits, int maxCombo)
        {
            var events = new List<HitEvent>();

            addHeadEvents(events, great, HitResult.Great);
            addHeadEvents(events, ok, HitResult.Ok);
            addHeadEvents(events, meh, HitResult.Meh);
            addHeadEvents(events, miss, HitResult.Miss);

            for (int i = 0; i < trackingHits; i++)
                events.Add(hitEvent(0, HitResult.LargeTickHit, new SticksSliderTick()));

            for (int i = 0; i < trackingMisses; i++)
                events.Add(hitEvent(0, HitResult.LargeTickMiss, new SticksSliderTick()));

            for (int i = 0; i < tailHits; i++)
                events.Add(hitEvent(0, HitResult.SliderTailHit, new SticksSliderTail()));

            return new ScoreInfo
            {
                MaxCombo = maxCombo,
                HitEvents = events,
            };
        }

        private static void addHeadEvents(ICollection<HitEvent> events, int count, HitResult result)
        {
            for (int i = 0; i < count; i++)
            {
                events.Add(hitEvent(0, result, new SticksFlick()));
                events.Add(hitEvent(0, result, new SticksAngleComponent()));
            }
        }

        private static JudgementResult result(SticksHitObject hitObject, HitResult type) => new JudgementResult(hitObject, hitObject.CreateJudgement())
        {
            Type = type,
        };

        private static HitEvent hitEvent(double timeOffset, HitResult result, SticksHitObject hitObject, Vector2? position = null) =>
            new HitEvent(timeOffset, 1, result, hitObject, null!, position);
    }
}
