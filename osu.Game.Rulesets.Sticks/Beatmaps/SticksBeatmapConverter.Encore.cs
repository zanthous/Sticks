#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Types;
using osu.Game.Rulesets.Sticks.Objects;

namespace osu.Game.Rulesets.Sticks.Beatmaps
{
    public partial class SticksBeatmapConverter
    {
        private readonly record struct EncoreAccent(SticksHitObject Note, double Beat, double Boundary, int Strength,
                                                     bool CanReplace, bool CanLayer, bool InPhrase, bool Landing)
        {
            public double Time => Note.StartTime;
        }

        private void applyEncoreObjects(Beatmap<SticksHitObject> converted, IBeatmap source, CancellationToken cancellationToken)
        {
            if (converted.HitObjects.Count == 0)
                return;

            // Plan against immutable snapshots. Both mods use the same attacks, and neither can
            // remove half a chord or let an earlier substitution open up the next candidate.
            var notes = converted.HitObjects.OrderBy(n => n.StartTime).ToArray();
            double difficulty = float.IsFinite(source.Difficulty.OverallDifficulty) ? source.Difficulty.OverallDifficulty : 5;
            double intensity = Math.Clamp((difficulty - 2) / 4, 0, 1);
            var accents = encoreAccents(notes, source, difficulty, intensity, cancellationToken);
            var removed = new HashSet<SticksHitObject>();
            var buttons = new List<SticksClick>();
            double last = double.NegativeInfinity;
            double lastDouble = double.NegativeInfinity;
            int balance = 0, run = 0;
            StickSide lastSide = StickSide.Right;
            int previousLength = 0;
            double nextPhrase = double.NegativeInfinity;

            for (int i = 0; i < accents.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var first = accents[i];
                double isolatedGap = Math.Max(8000 - 4000 * intensity, first.Beat * (16 - 8 * intensity));
                if (first.Time < nextPhrase || (!first.InPhrase && first.Time - last < isolatedGap))
                    continue;

                // Repeated downbeats in alternating streams often all land on the same
                // stick. After two presses, prefer a nearby answer from the other hand.
                StickSide preferred = run >= 2 || balance == 0 ? opposite(lastSide)
                    : balance > 0 ? StickSide.Right : StickSide.Left;
                int handBias = run >= 2 ? 6 : Math.Abs(balance) >= 2 ? 2 : 0;
                int priority(EncoreAccent a) => a.Strength + (a.CanReplace || a.Note.Side != preferred ? handBias : 0);
                int best = i;
                for (int j = i + 1; j < accents.Count && accents[j].Time <= first.Time + first.Beat && accents[j].Time < first.Boundary; j++)
                {
                    if (accents[j].InPhrase == first.InPhrase && priority(accents[j]) > priority(accents[best]))
                        best = j;
                }
                i = best;
                first = accents[i];
                bool chord = first.CanLayer && first.CanReplace && difficulty >= 7
                             && (first.Landing || first.Strength >= 4) && first.Time - lastDouble >= 20 * first.Beat;
                StickSide side = first.CanReplace ? preferred : opposite(first.Note.Side);
                press(first, side, first.CanReplace);
                int length = 1;

                if (chord)
                {
                    press(first, opposite(side), false);
                    lastDouble = first.Time;
                    length = 2;
                }
                else if (first.InPhrase && !first.Landing && difficulty >= 6)
                {
                    int answer = findEncoreAnswer(accents, i, side, difficulty, run, previousLength);
                    if (answer >= 0)
                    {
                        var second = accents[answer];
                        StickSide response = second.CanReplace ? opposite(side) : opposite(second.Note.Side);
                        press(second, response, second.CanReplace);
                        length = 2;
                        i = answer;

                        if (difficulty >= 8 && response != side && previousLength != 3)
                        {
                            int third = findEncoreThird(accents, first, i, side);
                            if (third >= 0)
                            {
                                press(accents[third], side, accents[third].CanReplace);
                                i = third;
                                length = 3;
                            }
                        }
                    }
                }

                previousLength = length;
                // Give a longer response room to breathe, especially after two-handed hits.
                double rest = difficulty >= 8 ? 7 : difficulty >= 6 ? 10 : 14;
                if (length == 3 || chord) rest += 2;
                nextPhrase = last + (first.InPhrase ? Math.Max(1900, first.Beat * rest) : 1700);
            }

            if (AddClickHolds)
                addDoubleEncoreHolds(buttons, notes, source, cancellationToken);

            // Slice conversion is temporarily disabled while its gameplay is revisited.
            converted.HitObjects.Clear();
            converted.HitObjects.AddRange(notes.Where(n => !removed.Contains(n)).Concat(buttons).OrderBy(n => n.StartTime).ThenBy(n => n.Side));

            void press(EncoreAccent accent, StickSide hand, bool replace)
            {
                // A layered click shares the existing note's sound. Only transfer samples
                // when replacing the source flick, including the first half of a double.
                var button = new SticksClick { StartTime = accent.Time, Side = hand };
                if (replace)
                {
                    removed.Add(accent.Note);
                    button.Samples = cloneSamples(accent.Note.Samples);
                }
                buttons.Add(button);
                balance += hand == StickSide.Left ? 1 : -1;
                run = hand == lastSide ? run + 1 : 1;
                lastSide = hand;
                last = accent.Time;
            }

            static StickSide opposite(StickSide hand) => hand == StickSide.Left ? StickSide.Right : StickSide.Left;
        }

        // Answer on a real source attack, preferably with the opposite hand on an
        // offbeat. An unsnapped response needs an accent in the map to justify it.
        private static int findEncoreAnswer(List<EncoreAccent> accents, int start, StickSide side, double difficulty, int run, int previousLength)
        {
            var first = accents[start];
            int answer = -1, bestScore = 0;
            for (int j = start + 1; j < accents.Count && j <= start + 12; j++)
            {
                var next = accents[j];
                double gap = next.Time - first.Time;
                if (gap > Math.Min(800, first.Beat * 1.55) || next.Time >= first.Boundary)
                    break;
                if (!next.InPhrase || gap < (difficulty >= 8 ? 155 : 205))
                    continue;

                double beats = gap / first.Beat;
                bool offbeat = Math.Abs(beats - Math.Round(beats)) > 0.08;
                bool pulse = Math.Abs(beats * 2 - Math.Round(beats * 2)) < 0.06
                             || Math.Abs(beats * 3 - Math.Round(beats * 3)) < 0.06;
                if (!pulse && next.Strength < 3)
                    continue;
                bool alternate = next.CanReplace || next.Note.Side == side;
                if (!alternate && (gap < 285 || run >= 2))
                    continue;

                int score = next.Strength + (alternate ? 3 : 0) + (offbeat ? 2 : 0) + (next.CanReplace ? 2 : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    answer = j;
                }
            }

            if (first.Strength < 3 && ((previousLength == 2 && bestScore < 7) || (difficulty < 8 && bestScore < 6)))
                return -1;
            return answer;
        }

        // Only extend an alternating pair if the third attack continues the same
        // pulse. At least one of the three presses must stand on its own.
        private static int findEncoreThird(List<EncoreAccent> accents, EncoreAccent first, int answer, StickSide side)
        {
            var second = accents[answer];
            double interval = second.Time - first.Time;
            if (second.Landing || interval > first.Beat * 0.8)
                return -1;

            for (int j = answer + 1; j < accents.Count && j <= answer + 8; j++)
            {
                var third = accents[j];
                double error = third.Time - second.Time - interval;
                if (error > 6 || third.Time >= first.Boundary)
                    break;
                if (error < -6 || !third.InPhrase)
                    continue;
                if (third.CanReplace || (third.Note.Side != side && (first.CanReplace || second.CanReplace)))
                    return j;
            }
            return -1;
        }

        private List<EncoreAccent> encoreAccents(SticksHitObject[] notes, IBeatmap source, double difficulty,
                                                 double intensity, CancellationToken cancellationToken)
        {
            var accents = new List<EncoreAccent>();
            var groups = source.HitObjects.GroupBy(n => n.StartTime).OrderBy(g => g.Key).ToArray();
            var breaks = source.Breaks.OrderBy(b => b.StartTime).ToArray();
            var timings = source.ControlPointInfo.TimingPoints;
            int nextBreak = 0, nextTiming = 0, index = 0;
            double sourceEnd = double.NegativeInfinity, convertedEnd = double.NegativeInfinity;
            for (int i = 0; i < groups.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var group = groups[i];
                double time = group.Key;
                double previousSourceEnd = sourceEnd;
                sourceEnd = Math.Max(sourceEnd, group.Max(n => n.GetEndTime()));
                while (index < notes.Length && notes[index].StartTime < time - 0.01)
                    convertedEnd = Math.Max(convertedEnd, notes[index++].GetEndTime());
                while (nextBreak < breaks.Length && breaks[nextBreak].EndTime <= time) nextBreak++;
                while (nextTiming < timings.Count && timings[nextTiming].Time <= time) nextTiming++;
                double boundary = Math.Min(nextBreak < breaks.Length ? breaks[nextBreak].StartTime : double.PositiveInfinity,
                    nextTiming < timings.Count ? timings[nextTiming].Time : double.PositiveInfinity);
                if (time >= boundary || group.Count() != 1 || index == notes.Length || Math.Abs(notes[index].StartTime - time) >= 0.01
                    || index + 1 < notes.Length && notes[index + 1].StartTime - time < 0.01)
                    continue;

                HitObject original = group.First();
                if (isNativeHoldSource(original)) continue;
                var note = notes[index];
                var timing = source.ControlPointInfo.TimingPointAt(time);
                double beat = validBeatLength(timing.BeatLength);
                double position = (time - timing.Time) / beat;
                bool onBeat = Math.Abs(position - Math.Round(position)) < 0.055;
                bool downbeat = onBeat && (long)Math.Round(position) % timing.TimeSignature.Numerator == 0;
                var samples = original is IHasRepeats { NodeSamples.Count: > 0 } slider ? slider.NodeSamples[0] : original.Samples;
                bool accent = samples.Any(s => s.Name is HitSampleInfo.HIT_CLAP or HitSampleInfo.HIT_FINISH);
                bool combo = original is IHasCombo { NewCombo: true };
                double before = i > 0 ? time - groups[i - 1].Key : double.PositiveInfinity;
                double after = i + 1 < groups.Length ? groups[i + 1].Key - time : double.PositiveInfinity;
                double minimumGap = Math.Max(500 - 350 * intensity, beat * (1 - 0.55 * intensity));
                double tailGap = time - Math.Max(previousSourceEnd, convertedEnd);
                // Require a locally active phrase. OD alone must not turn sparse maps into
                // constant doubles. Keep fast directional runs intact and accent across hands.
                bool phrase = (difficulty >= 6 || difficulty >= 5 && Math.Min(before, after) <= beat * 0.35) && groups.Length >= 5
                              && Math.Min(before, after) <= beat * 1.05
                              && groups[Math.Min(groups.Length - 1, i + 2)].Key - groups[Math.Max(0, i - 2)].Key <= beat * 5;
                if (phrase && difficulty >= 7)
                    minimumGap = Math.Max(120, beat * 0.43);
                bool replace = note is SticksFlick && !hasDuration(original) && before >= minimumGap && after >= minimumGap
                               && tailGap >= Math.Max(200 - 80 * intensity, beat * (0.5 - 0.25 * intensity))
                               && (index == 0 || time - notes[index - 1].StartTime >= minimumGap)
                               && (index + 1 == notes.Length || notes[index + 1].StartTime - time >= minimumGap);
                bool layer = phrase && !SoloConversion && canIntroduceCoordination(time) && tailGap >= 50
                             && note is SticksFlick or SticksSlider;
                if (!replace && !layer) continue;

                bool landing = phrase && after >= beat * 1.4 && before <= beat * 1.05;
                int strength = (accent ? 3 : 0) + (downbeat ? 2 : onBeat && phrase ? 1 : 0) + (combo ? 1 : 0)
                               + (landing ? 2 : 0) + (phrase && replace ? 1 : 0);
                accents.Add(new EncoreAccent(note, beat, boundary, strength, replace, layer, phrase, landing));
            }
            return accents;
        }

        private void addDoubleEncoreHolds(List<SticksClick> buttons, SticksHitObject[] notes, IBeatmap source, CancellationToken cancellationToken)
        {
            double end = notes.Max(n => n.GetEndTime());
            double[] boundaries = source.Breaks.Select(b => b.StartTime).Concat(source.ControlPointInfo.TimingPoints.Select(t => t.Time))
                .Append(end).Distinct().OrderBy(t => t).ToArray();
            var nextPress = new double[buttons.Count];
            var byHand = new[] { end + 120, end + 120 };
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                var button = buttons[i];
                nextPress[i] = byHand[(int)button.Side] - 120;
                byHand[(int)button.Side] = button.StartTime;
            }

            int index = 0;
            double nextHold = double.NegativeInfinity;
            bool leaveTap = false;
            for (int i = 0; i < buttons.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int start = i;
                var button = buttons[start];
                double time = button.StartTime;
                // Treat a double as one gesture. Both buttons release together, and only
                // when the following space can accommodate the shared tail.
                bool chord = i + 1 < buttons.Count && buttons[i + 1].StartTime == time;
                if (chord) i++;
                if (time < nextHold || leaveTap)
                {
                    leaveTap = false;
                    continue;
                }
                while (index < notes.Length && notes[index].StartTime < time - 0.01) index++;
                double beat = validBeatLength(source.ControlPointInfo.TimingPointAt(time).BeatLength);
                int b = Array.BinarySearch(boundaries, time);
                if (b < 0) b = ~b;
                else b++;
                double limit = Math.Min(Math.Min(nextPress[start], nextPress[i]), b < boundaries.Length ? boundaries[b] : end);
                if (index + 1 < notes.Length)
                {
                    var next = notes[index + 1];
                    if (chord && next is SticksFlick && index + 2 < notes.Length)
                    {
                        // At most one ordinary flick under a two-button hold. A double
                        // or a slider needs both hands free before it starts.
                        limit = Math.Min(limit, notes[index + 2].StartTime - 60);
                    }
                    else if (chord || SoloConversion || !canIntroduceCoordination(time))
                        limit = Math.Min(limit, next.StartTime - 60);
                }

                // If the opposite hand answers, aim half a beat beyond it. Keep a clear
                // release before the next press on this hand or any phrase boundary.
                double beats = chord ? 1 : 2;
                if (!chord && i + 1 < buttons.Count && buttons[i + 1].Side != button.Side)
                {
                    double answer = (buttons[i + 1].StartTime - time) / beat;
                    if (answer is > 0 and < 1.7)
                        beats = Math.Round(answer * 2) / 2 + 0.5;
                }
                double duration = Math.Min(beats, Math.Floor((limit - time) / beat * 2) / 2) * beat;
                if (index < notes.Length && notes[index] is SticksSlider slider)
                    duration = Math.Min(duration, slider.Duration);
                if (duration < 225)
                    continue;
                for (int j = start; j <= i; j++)
                {
                    buttons[j] = new SticksClickHold
                    {
                        StartTime = time, Side = buttons[j].Side, Duration = duration, Samples = buttons[j].Samples,
                    };
                }
                leaveTap = true;
                nextHold = time + Math.Max(2500, 11 * beat);
            }
        }

        /// <summary>
        /// Retained Slice-generation routine, currently excluded from Encore conversion.
        /// </summary>
        internal static void AddEncoreSlices(List<SticksHitObject> notes, IBeatmap source, CancellationToken cancellationToken)
        {
            var ordered = notes.Select((note, index) => (Note: note, Index: index)).OrderBy(entry => entry.Note.StartTime).ToArray();
            // Future objects have not been reassigned yet, so these remain valid during
            // the forward pass. They let us check a run's exit without scanning the map.
            var nextByHand = new int[2, ordered.Length + 1];
            nextByHand[0, ordered.Length] = nextByHand[1, ordered.Length] = ordered.Length;
            for (int i = ordered.Length - 1; i >= 0; i--)
            {
                nextByHand[0, i] = nextByHand[0, i + 1];
                nextByHand[1, i] = nextByHand[1, i + 1];
                nextByHand[ordered[i].Note.Side == StickSide.Left ? 0 : 1, i] = i;
            }
            // New combos are explicit source phrase boundaries, including when the opening
            // note uses the other hand. Breaks also interrupt any preceding gesture.
            double[] phraseStarts = source.HitObjects.Where(note => note is IHasCombo { NewCombo: true })
                .Select(note => note.StartTime).Concat(source.Breaks.Select(period => period.EndTime))
                .Distinct().OrderBy(time => time).ToArray();
            int phrase = 0;
            var previous = new SticksHitObject?[2];
            double lastSlice = double.NegativeInfinity;
            for (int i = 0; i < ordered.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SticksHitObject note = ordered[i].Note;
                while (phrase < phraseStarts.Length && phraseStarts[phrase] <= note.StartTime)
                {
                    Array.Clear(previous);
                    phrase++;
                }
                int hand = note.Side == StickSide.Left ? 0 : 1;
                int count = sliceRunLength(i, hand);

                // Normal conversion alternates rapid flicks. For a Slice, keeping the
                // preceding stick out is the point: let a short connected run use it.
                // Prefer existing same-hand follow-ups and only borrow the other hand
                // from the immediately preceding aimed object in this phrase.
                if (count == 0 && i > 0 && previous[1 - hand] == ordered[i - 1].Note)
                {
                    int alternateCount = sliceRunLength(i, 1 - hand);
                    if (alternateCount > 0)
                    {
                        hand = 1 - hand;
                        count = alternateCount;
                    }
                }

                if (count == 0)
                {
                    previous[hand] = note;
                    continue;
                }

                for (int end = i + count; i < end; i++)
                {
                    var entry = ordered[i];
                    var slice = new SticksSlice
                    {
                        StartTime = entry.Note.StartTime,
                        Side = hand == 0 ? StickSide.Left : StickSide.Right,
                        Angle = entry.Note.Angle,
                        Samples = entry.Note.Samples,
                    };
                    notes[entry.Index] = slice;
                    ordered[i] = (slice, entry.Index);
                    previous[hand] = slice;
                    lastSlice = slice.StartTime;
                }
                i--;
            }

            int sliceRunLength(int start, int hand)
            {
                SticksHitObject? before = previous[hand];
                // Space whole runs across both hands, rather than alternating runs
                // so frequently that nearly every ordinary flick becomes a Slice.
                if (before == null || before is SticksClick || ordered[start].Note.StartTime - lastSlice < 500)
                    return 0;

                int count = 0;
                for (int index = start; index < Math.Min(start + 2, ordered.Length); index++)
                {
                    SticksHitObject candidate = ordered[index].Note;
                    if (candidate is not SticksFlick || (phrase < phraseStarts.Length && phraseStarts[phrase] <= candidate.StartTime))
                        break;

                    double gap = candidate.StartTime - before.GetEndTime();
                    double beatLength = validBeatLength(source.ControlPointInfo.TimingPointAt(candidate.StartTime).BeatLength);
                    float angle = before is SticksSlider slider ? slider.AngleAt(slider.EndTime) : before.Angle;
                    double travel = Math.Abs(SticksHitObject.DeltaAngle(angle, candidate.Angle));
                    bool chord = index > 0 && candidate.StartTime - ordered[index - 1].Note.StartTime < 1
                                 || index + 1 < ordered.Length && ordered[index + 1].Note.StartTime - candidate.StartTime < 1;

                    // Keep the fast-follow-up requirement, jumps and simultaneous heads.
                    // Measuring from the tail also prevents taking an occupied stick.
                    if (chord || gap <= 0 || gap > Math.Min(150, beatLength / 2) || travel < 10 || travel > 80)
                        break;

                    int next = nextByHand[hand, index + 1];
                    // A reassigned final Slice must not steal recovery from the next
                    // flick/slider head. Ending on this hand's original note preserves
                    // its existing recovery; otherwise require the normal safe gap.
                    if ((candidate.Side == StickSide.Left ? 0 : 1) == hand || next == ordered.Length
                        || ordered[next].Note.StartTime - candidate.StartTime >= RAPID_ALTERNATION_THRESHOLD)
                        count = index - start + 1;

                    before = candidate;
                }
                return count;
            }
        }
    }
}
