#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Threading;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Screens;
using osu.Game.Screens.Select;

namespace osu.Game.Rulesets.Sticks.Beatmaps
{
    /// <summary>
    /// Creates a database-backed Sticks difficulty from the currently selected osu!standard map.
    /// This bypasses lazer's pre-editor custom-difficulty save, which otherwise attempts to encode
    /// an external ruleset directly before its composer can be loaded.
    /// </summary>
    public static class SticksEditorBootstrap
    {
        /// <summary>
        /// Restores the custom-ruleset database identity of a mode-0 authored carrier which was
        /// reimported as osu!standard by lazer's external-edit flow.
        /// </summary>
        public static WorkingBeatmap RestoreAuthoredDifficulty(BeatmapManager beatmapManager, RealmAccess realmAccess, WorkingBeatmap selectedBeatmap,
                                                               RulesetInfo sticksRuleset)
        {
            ArgumentNullException.ThrowIfNull(beatmapManager);
            ArgumentNullException.ThrowIfNull(realmAccess);
            ArgumentNullException.ThrowIfNull(selectedBeatmap);
            ArgumentNullException.ThrowIfNull(sticksRuleset);

            if (!TryRestoreAuthoredDifficulty(beatmapManager, realmAccess, selectedBeatmap.BeatmapInfo, sticksRuleset, out WorkingBeatmap? restored, out string? failureReason))
                throw new InvalidOperationException(failureReason ?? "Could not restore the Sticks difficulty.");

            return restored!;
        }

        internal static bool TryRestoreAuthoredDifficulty(BeatmapManager beatmapManager, RealmAccess realmAccess, BeatmapInfo candidateBeatmap,
                                                          RulesetInfo sticksRuleset, out WorkingBeatmap? restored, out string? failureReason)
        {
            restored = null;
            failureReason = null;

            if (candidateBeatmap.Ruleset.OnlineID != 0)
            {
                failureReason = "Select the osu!standard difficulty produced by the external-edit import.";
                return false;
            }

            if (sticksRuleset.ShortName != "sticks" || sticksRuleset.OnlineID != -1)
            {
                failureReason = "The installed Sticks ruleset does not have a valid custom-ruleset identity.";
                return false;
            }

            BeatmapInfo? selectedInfo = beatmapManager.QueryBeatmap(info => info.ID == candidateBeatmap.ID);
            if (selectedInfo == null)
            {
                failureReason = "The selected difficulty is not available in the local database.";
                return false;
            }

            WorkingBeatmap fresh = beatmapManager.GetWorkingBeatmap(selectedInfo, refetch: true);
            Ruleset? rulesetInstance = sticksRuleset.CreateInstance();
            if (rulesetInstance == null)
            {
                failureReason = "Creating the Sticks ruleset instance failed.";
                return false;
            }

            var converter = new SticksBeatmapConverter(fresh.Beatmap, rulesetInstance);

            if (!converter.IsAuthoredCarrier)
            {
                failureReason = "The selected difficulty contains no authored Sticks carrier data. The external editor may have removed it.";
                return false;
            }

            if (!converter.CanConvert())
            {
                failureReason = converter.AuthoredCarrierError ?? "The authored Sticks carrier is damaged.";
                return false;
            }

            // Decode every object before mutating identity. This catches any marker data which
            // passed preflight but cannot produce a playable authored object.
            converter.Convert(CancellationToken.None);

            realmAccess.Write(realm =>
            {
                BeatmapInfo liveBeatmap = realm.Find<BeatmapInfo>(selectedInfo.ID)
                                           ?? throw new InvalidOperationException("The selected difficulty disappeared before its Sticks identity could be restored.");
                RulesetInfo liveRuleset = realm.Find<RulesetInfo>(sticksRuleset.ShortName)
                                           ?? throw new InvalidOperationException("The installed Sticks ruleset is missing from the database.");

                liveBeatmap.Ruleset = liveRuleset;
                liveBeatmap.StarRating = -1;
            });

            BeatmapInfo? restoredInfo = beatmapManager.QueryBeatmap(info => info.ID == selectedInfo.ID);
            if (restoredInfo == null)
            {
                failureReason = "The restored Sticks difficulty could not be reopened.";
                return false;
            }

            WorkingBeatmap reopened = beatmapManager.GetWorkingBeatmap(restoredInfo, refetch: true);

            if (reopened.BeatmapInfo.Ruleset.ShortName != "sticks" || reopened.BeatmapInfo.Ruleset.OnlineID != -1)
            {
                failureReason = "The Sticks difficulty identity was not persisted.";
                return false;
            }

            restored = reopened;
            return true;
        }

        /// <summary>
        /// What <see cref="CreateConvertedDifficultiesForSet"/> made.
        /// </summary>
        /// <param name="Created">The new Sticks difficulties, in the order of the difficulties they were made from.</param>
        /// <param name="ForSelected">The one made from the selected difficulty, or null if that one was not converted.</param>
        /// <param name="Failed">Difficulties which could not be converted, each with its reason.</param>
        public sealed record ConvertedSet(IReadOnlyList<WorkingBeatmap> Created, WorkingBeatmap? ForSelected, IReadOnlyList<string> Failed)
        {
            public string Describe()
            {
                string text = Created.Count == 1 ? "Converted 1 difficulty to Sticks." : $"Converted {Created.Count} difficulties to Sticks.";

                if (Failed.Count > 0)
                    text += $" Could not convert: {string.Join("; ", Failed)}";

                return text;
            }
        }

        /// <summary>
        /// Does for every osu!standard difficulty of the selected beatmap's set what <see cref="CreateDifficulty"/> does
        /// for one with its converted objects retained: each gets a new editable Sticks difficulty in the same set,
        /// named after the difficulty it was made from. One that fails is reported and does not stop the rest.
        /// </summary>
        /// <remarks>
        /// After every save osu! rates every difficulty of the set again. A new difficulty takes two saves and the
        /// set grows as it goes, so five difficulties cost eighty ratings where ten are needed, which was most of
        /// several seconds on the game's main thread. Given the game's <paramref name="beatmapUpdater"/>, the
        /// ratings for this set are held back while the difficulties are made and done once at the end.
        /// </remarks>
        public static ConvertedSet CreateConvertedDifficultiesForSet(BeatmapManager beatmapManager, RealmAccess realmAccess, WorkingBeatmap selectedBeatmap,
                                                                     RulesetInfo standardRuleset, RulesetInfo sticksRuleset, IBeatmapUpdater? beatmapUpdater = null)
        {
            ArgumentNullException.ThrowIfNull(beatmapManager);
            ArgumentNullException.ThrowIfNull(realmAccess);
            ArgumentNullException.ThrowIfNull(selectedBeatmap);
            ArgumentNullException.ThrowIfNull(standardRuleset);
            ArgumentNullException.ThrowIfNull(sticksRuleset);

            Guid selectedID = selectedBeatmap.BeatmapInfo.ID;
            BeatmapInfo selectedInfo = beatmapManager.QueryBeatmap(info => info.ID == selectedID)
                                       ?? throw new InvalidOperationException("The selected beatmap is not available in the local database.");
            BeatmapSetInfo set = selectedInfo.BeatmapSet
                                 ?? throw new InvalidOperationException("The selected difficulty has no beatmap set.");

            // Listed before anything is made, so a new Sticks difficulty is never itself taken as a source.
            BeatmapInfo[] sources = set.Beatmaps.Where(info => info.Ruleset.OnlineID == 0).ToArray();
            if (sources.Length == 0)
                throw new InvalidOperationException("This set has no osu!standard difficulty to convert.");

            var created = new List<WorkingBeatmap>();
            var failed = new List<string>();
            WorkingBeatmap? forSelected = null;
            Guid setID = set.ID;

            // Other sets, such as one that finishes importing meanwhile, are still seen to as they are saved.
            if (beatmapUpdater != null)
            {
                beatmapManager.ProcessBeatmap = (processed, scope) =>
                {
                    if (processed.ID != setID)
                        beatmapUpdater.Process(processed, scope);
                };
            }

            try
            {
                foreach (BeatmapInfo source in sources)
                {
                    try
                    {
                        WorkingBeatmap made = CreateDifficulty(beatmapManager, realmAccess, beatmapManager.GetWorkingBeatmap(source), standardRuleset, sticksRuleset,
                            retainConvertedObjects: true, difficultyName: $"{source.DifficultyName} (Sticks Converted)");

                        created.Add(made);
                        if (source.ID == selectedID)
                            forSelected = made;
                    }
                    catch (Exception exception)
                    {
                        failed.Add($"{source.DifficultyName} ({exception.Message})");
                    }
                }
            }
            finally
            {
                if (beatmapUpdater != null)
                {
                    // What the game itself sets this to when it starts (OsuGameBase).
                    beatmapManager.ProcessBeatmap = (processed, scope) => beatmapUpdater.Process(processed, scope);

                    realmAccess.Write(realm =>
                    {
                        if (realm.Find<BeatmapSetInfo>(setID) is BeatmapSetInfo live)
                            beatmapUpdater.Process(live, MetadataLookupScope.None);
                    });
                }
            }

            // The single rating pass reads each difficulty afresh, so hand back what the database now holds.
            if (beatmapUpdater != null)
            {
                for (int i = 0; i < created.Count; i++)
                {
                    Guid id = created[i].BeatmapInfo.ID;
                    bool wasForSelected = ReferenceEquals(created[i], forSelected);

                    if (beatmapManager.QueryBeatmap(info => info.ID == id) is BeatmapInfo rated)
                    {
                        created[i] = beatmapManager.GetWorkingBeatmap(rated, refetch: true);
                        if (wasForSelected)
                            forSelected = created[i];
                    }
                }
            }

            if (created.Count == 0)
                throw new InvalidOperationException($"No difficulty could be converted: {string.Join("; ", failed)}");

            return new ConvertedSet(created, forSelected, failed);
        }

        /// <summary>
        /// The "Create converted Sticks difficulties for the selected set" button: runs
        /// <see cref="CreateConvertedDifficultiesForSet"/> on the set of the screen's selected beatmap, then shows the one
        /// made from the selected difficulty under osu!sticks. Unlike the single-difficulty button it does not open
        /// the editor, as there is more than one new difficulty.
        /// </summary>
        public static ConvertedSet ConvertSelectedSet(IOsuScreen screen, BeatmapManager beatmapManager, RealmAccess realmAccess, RulesetStore rulesets,
                                                      Scheduler scheduler, IBeatmapUpdater? beatmapUpdater = null)
        {
            ArgumentNullException.ThrowIfNull(screen);
            ArgumentNullException.ThrowIfNull(rulesets);
            ArgumentNullException.ThrowIfNull(scheduler);

            RulesetInfo standardRuleset = rulesets.GetRuleset(0)
                                          ?? throw new InvalidOperationException("osu!standard is unavailable.");
            RulesetInfo sticksRuleset = rulesets.GetRuleset("sticks")
                                        ?? throw new InvalidOperationException("Sticks is unavailable.");
            ConvertedSet converted = CreateConvertedDifficultiesForSet(beatmapManager, realmAccess, screen.Beatmap.Value, standardRuleset, sticksRuleset, beatmapUpdater);

            selectOnceListed(screen, (converted.ForSelected ?? converted.Created[0]).BeatmapInfo, sticksRuleset, beatmapManager, scheduler);
            return converted;
        }

        /// <summary>
        /// The "Import selected difficulty as osu!sticks map" button: runs <see cref="RestoreAuthoredDifficulty"/> on the
        /// screen's selected beatmap, then shows it under osu!sticks.
        /// </summary>
        public static WorkingBeatmap ImportSelectedDifficulty(IOsuScreen screen, BeatmapManager beatmapManager, RealmAccess realmAccess, RulesetStore rulesets,
                                                              Scheduler scheduler)
        {
            ArgumentNullException.ThrowIfNull(screen);
            ArgumentNullException.ThrowIfNull(rulesets);
            ArgumentNullException.ThrowIfNull(scheduler);

            RulesetInfo sticksRuleset = rulesets.GetRuleset("sticks")
                                        ?? throw new InvalidOperationException("Sticks is unavailable.");
            WorkingBeatmap restored = RestoreAuthoredDifficulty(beatmapManager, realmAccess, screen.Beatmap.Value, sticksRuleset);

            selectOnceListed(screen, restored.BeatmapInfo, sticksRuleset, beatmapManager, scheduler);
            return restored;
        }

        // How long song select is left to itself after an import before the difficulty is selected, how long the
        // difficulty must then have stayed selected before it is left alone, and when to stop trying. Milliseconds.
        private const double wait_before_selecting = 80;
        private const double settled_after = 600;
        private const double give_up_after = 6000;

        private static BeatmapCarousel? listOf(IOsuScreen screen) => (screen as Drawable)?.ChildrenOfType<BeatmapCarousel>().FirstOrDefault();

        /// <summary>
        /// Selects a difficulty which has only just become an osu!sticks one, under osu!sticks, and sees to it
        /// that it stays selected.
        /// </summary>
        /// <remarks>
        /// Song select's list hears of a change to a difficulty a moment after the database has it. Changing the
        /// ruleset makes the list put itself together again, and while it still knows the difficulty as an osu!
        /// one it selects another difficulty of the same song in its place. Song select also acts on a selection
        /// only after a short wait, and a choice it queued up in the meantime replaces whatever is selected when
        /// the wait is over. So the difficulty is selected once the list has had time to hear of the change, and
        /// selected again for as long as something else takes its place.
        /// </remarks>
        private static void selectOnceListed(IOsuScreen screen, BeatmapInfo target, RulesetInfo sticksRuleset, BeatmapManager beatmapManager, Scheduler scheduler)
        {
            Guid id = target.ID;
            var elapsed = Stopwatch.StartNew();
            double selectedSince = -1;
            BeatmapCarousel? list = null;
            ScheduledDelegate? watch = null;

            void check()
            {
                if (!screen.IsCurrentScreen() || elapsed.ElapsedMilliseconds > give_up_after)
                {
                    watch?.Cancel();
                    return;
                }

                if (elapsed.ElapsedMilliseconds < wait_before_selecting)
                    return;

                list ??= listOf(screen);

                // While the list is being put together again it can find nothing. Wait for it.
                if (list != null && (!list.IsLoaded || list.IsFiltering))
                    return;

                bool current = screen.Beatmap.Value.BeatmapInfo.ID == id && screen.Ruleset.Value.ShortName == "sticks";
                bool highlighted = list == null || list.CurrentBeatmap?.ID == id;

                if (current && highlighted)
                {
                    if (selectedSince < 0)
                        selectedSince = elapsed.ElapsedMilliseconds;

                    if (elapsed.ElapsedMilliseconds - selectedSince > settled_after)
                        watch?.Cancel();

                    return;
                }

                selectedSince = -1;

                if (!current)
                {
                    if (screen.Ruleset.Value.ShortName != "sticks")
                        screen.Ruleset.Value = sticksRuleset;

                    screen.Beatmap.Value = beatmapManager.GetWorkingBeatmap(target, true);
                }
                else if (list != null)
                    // The game has it but the list does not show it: the list had not heard of the change when it was asked.
                    list.CurrentBeatmap = screen.Beatmap.Value.BeatmapInfo;
            }

            watch = scheduler.AddDelayed(check, 0, true);
        }

        // difficultyName: the new difficulty's name, or null for "Sticks Converted" or "Sticks". Made unique within the set either way.
        public static WorkingBeatmap CreateDifficulty(BeatmapManager beatmapManager, RealmAccess realmAccess, WorkingBeatmap referenceBeatmap, RulesetInfo standardRuleset,
                                                      RulesetInfo sticksRuleset, bool retainConvertedObjects, string? difficultyName = null)
        {
            ArgumentNullException.ThrowIfNull(beatmapManager);
            ArgumentNullException.ThrowIfNull(realmAccess);
            ArgumentNullException.ThrowIfNull(referenceBeatmap);
            ArgumentNullException.ThrowIfNull(standardRuleset);
            ArgumentNullException.ThrowIfNull(sticksRuleset);

            if (referenceBeatmap.BeatmapInfo.Ruleset.OnlineID != 0)
                throw new InvalidOperationException("Select an osu!standard difficulty before creating a Sticks difficulty.");
            if (standardRuleset.OnlineID != 0 || standardRuleset.ShortName != "osu")
                throw new InvalidOperationException("osu!standard is unavailable.");
            if (sticksRuleset.ShortName != "sticks" || sticksRuleset.OnlineID != -1)
                throw new InvalidOperationException("The installed Sticks ruleset does not have a valid custom-ruleset identity.");

            Guid referenceID = referenceBeatmap.BeatmapInfo.ID;
            BeatmapInfo referenceInfo = beatmapManager.QueryBeatmap(info => info.ID == referenceID)
                                        ?? throw new InvalidOperationException("The selected beatmap is not available in the local database.");
            BeatmapSetInfo targetSet = referenceInfo.BeatmapSet
                                       ?? throw new InvalidOperationException("The selected difficulty has no beatmap set.");
            WorkingBeatmap freshReference = beatmapManager.GetWorkingBeatmap(referenceInfo);
            const string buildIdentifier = "editor-conversion-063";
            string stage = "procedurally converting the selected osu!standard difficulty";
            WorkingBeatmap? copied = null;

            try
            {
                IBeatmap authored = convertStandardSource(freshReference, sticksRuleset);
                if (!retainConvertedObjects)
                {
                    if (authored is not Beatmap<SticksHitObject> sticksBeatmap)
                        throw new InvalidOperationException("Sticks conversion returned an unexpected beatmap type.");

                    sticksBeatmap.HitObjects.Clear();
                }

                stage = "creating the database-backed difficulty shell";

                // Create only the database-backed shell here. CopyExistingDifficulty() asks stock
                // lazer to create a playable copy first, which re-enters ruleset conversion before
                // this explicit standard-to-Sticks operation can force procedural conversion.
                copied = beatmapManager.CreateNewDifficulty(targetSet, freshReference, standardRuleset);
                BeatmapInfo copiedInfo = copied.BeatmapInfo;
                BeatmapSetInfo copiedSet = copiedInfo.BeatmapSet
                                           ?? throw new InvalidOperationException("The copied difficulty has no beatmap set.");

                copiedInfo.DifficultyName = uniqueDifficultyName(copiedSet, copiedInfo.ID, difficultyName ?? (retainConvertedObjects ? "Sticks Converted" : "Sticks"));

                // Save the complete carrier once while the database shell is still mode 0.
                // BeatmapManager invokes post-save processing synchronously; switching identity
                // before this write makes that processor reopen the pre-save standard source as
                // Sticks and mistake its arbitrary samples for damaged authored carrier data.
                stage = "writing the complete mode-0 carrier";
                IBeatmap carrier = SticksEditorCarrierBeatmap.Create(authored, standardRuleset);
                beatmapManager.Save(copiedInfo, carrier, copied.Skin, copied.Storyboard);

                // The first save replaced the shell file. Discard its decoded working-beatmap
                // cache before the second save asks post-processing to open it as Sticks.
                beatmapManager.GetWorkingBeatmap(copiedInfo, refetch: true);

                stage = "assigning and persisting the Sticks difficulty identity";
                copiedInfo.Ruleset = sticksRuleset.Clone();
                copiedInfo.StarRating = -1;

                int copiedIndex = copiedSet.Beatmaps.IndexOf(copiedSet.Beatmaps.Single(info => info.ID == copiedInfo.ID));
                if (!ReferenceEquals(copiedSet.Beatmaps[copiedIndex], copiedInfo))
                    copiedSet.Beatmaps[copiedIndex] = copiedInfo;
                copiedInfo.BeatmapSet = copiedSet;

                // The carrier file is already complete. Change only the database identity here;
                // a second BeatmapManager.Save() would synchronously reprocess the whole set and
                // can reopen stale pre-save source data before this bootstrap returns.
                realmAccess.Write(realm =>
                {
                    BeatmapInfo liveBeatmap = realm.Find<BeatmapInfo>(copiedInfo.ID)
                                                   ?? throw new InvalidOperationException("The saved difficulty disappeared before its Sticks identity could be assigned.");
                    RulesetInfo liveRuleset = realm.Find<RulesetInfo>(sticksRuleset.ShortName)
                                                   ?? throw new InvalidOperationException("The installed Sticks ruleset is missing from the database.");

                    liveBeatmap.Ruleset = liveRuleset;
                    liveBeatmap.StarRating = -1;
                });

                stage = "reopening the saved Sticks difficulty";
                WorkingBeatmap saved = beatmapManager.GetWorkingBeatmap(copiedInfo, refetch: true);
                if (saved.BeatmapInfo.Ruleset.ShortName != "sticks" || saved.BeatmapInfo.Ruleset.OnlineID != -1)
                    throw new InvalidOperationException("The new difficulty was not persisted with the Sticks custom-ruleset identity.");

                return saved;
            }
            catch (Exception exception)
            {
                if (copied != null)
                {
                    // CreateNewDifficulty has already persisted a temporary mode-0 shell. Never
                    // leave that orphan behind if conversion or carrier persistence fails.
                    beatmapManager.DeleteDifficultyImmediately(copied.BeatmapInfo);
                }

                throw new InvalidOperationException($"[{buildIdentifier}] Failed while {stage}: {exception.Message}", exception);
            }
        }

        private static IBeatmap convertStandardSource(WorkingBeatmap source, RulesetInfo sticksRuleset)
        {
            Ruleset rulesetInstance = sticksRuleset.CreateInstance()
                                      ?? throw new InvalidOperationException("Creating the Sticks ruleset instance failed.");

            // This command is only exposed for a source difficulty already verified as mode 0.
            // Force procedural conversion so arbitrary osu!standard sample filenames cannot be
            // mistaken for the hidden carrier data used when reopening an authored Sticks map.
            var converter = new SticksBeatmapConverter(source.Beatmap, rulesetInstance, forceProceduralConversion: true)
            {
                DisableBeatmapHitsounds = SticksRulesetConfigManager.DisableBeatmapHitsoundsForConversion,
            };
            IBeatmap converted = converter.Convert(CancellationToken.None);

            IBeatmapProcessor? processor = rulesetInstance.CreateBeatmapProcessor(converted);
            processor?.PreProcess();

            foreach (var hitObject in converted.HitObjects)
                hitObject.ApplyDefaults(converted.ControlPointInfo, converted.Difficulty, CancellationToken.None);

            processor?.PostProcess();
            return converted;
        }

        private static string uniqueDifficultyName(BeatmapSetInfo set, Guid currentID, string baseName)
        {
            string candidate = baseName;
            int suffix = 2;

            while (set.Beatmaps.Any(info => info.ID != currentID && string.Equals(info.DifficultyName, candidate, StringComparison.OrdinalIgnoreCase)))
                candidate = $"{baseName} ({suffix++})";

            return candidate;
        }
    }
}
