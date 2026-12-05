#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Threading;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Screens;
using osu.Game.Screens.Edit;
using Realms;

namespace osu.Game.Rulesets.Sticks.Edit
{
    /// <summary>
    /// Restores authored Sticks difficulty identities when lazer's "Edit externally" flow reimports
    /// the edited beatmap set as mode-0 (<c>osu!standard</c>) through <c>BeatmapImporter.ImportAsUpdate</c>.
    /// </summary>
    internal sealed class SticksExternalEditRecovery
    {
        private static readonly ConditionalWeakTable<Editor, SticksExternalEditRecovery> attached = new ConditionalWeakTable<Editor, SticksExternalEditRecovery>();

        private readonly Editor editor;
        private readonly EditorLoader? editorLoader;
        private readonly RealmAccess realm;
        private readonly BeatmapManager beatmapManager;
        private readonly RulesetInfo sticksRuleset;
        private readonly GameHost host;
        private readonly Guid originalSetId;
        private readonly DateTimeOffset originalDateAdded;

        // How often to look again for the reimported set once the original is gone, and when to stop. Milliseconds.
        private const double look_again_every = 10;
        private const double stop_looking_after = 10000;

        private IDisposable? setSubscription;
        private ScheduledDelegate? livenessCheck;
        private ScheduledDelegate? lookAgain;
        private Stopwatch? lookingSince;
        private EditorState? stateBeforeEdit;
        private bool triggered;
        private bool recovered;
        private bool disposed;

        private SticksExternalEditRecovery(
            Editor editor,
            EditorLoader? editorLoader,
            RealmAccess realm,
            BeatmapManager beatmapManager,
            RulesetInfo sticksRuleset,
            GameHost host,
            Guid originalSetId,
            DateTimeOffset originalDateAdded)
        {
            this.editor = editor;
            this.editorLoader = editorLoader;
            this.realm = realm;
            this.beatmapManager = beatmapManager;
            this.sticksRuleset = sticksRuleset;
            this.host = host;
            this.originalSetId = originalSetId;
            this.originalDateAdded = originalDateAdded;

            setSubscription = realm.RegisterForNotifications(
                r => r.All<BeatmapSetInfo>().Where(s => s.ID == originalSetId),
                onOriginalSetChanged);

            // Clean up if the editor exits while a different tab (e.g. Timing or Design) is active.
            livenessCheck = host.UpdateThread.Scheduler.AddDelayed(checkEditorLiveness, 1000, repeat: true);
        }

        public static SticksExternalEditRecovery? Attach(
            Editor? editor,
            EditorBeatmap? editorBeatmap,
            RealmAccess? realm,
            BeatmapManager? beatmapManager,
            RulesetStore? rulesetStore,
            GameHost? host)
        {
            if (editor == null || editorBeatmap == null || realm == null || beatmapManager == null || rulesetStore == null || host == null)
                return null;

            if (!string.Equals(editorBeatmap.BeatmapInfo.Ruleset.ShortName, "sticks", StringComparison.Ordinal))
                return null;

            if (attached.TryGetValue(editor, out SticksExternalEditRecovery? existing))
                return existing;

            Guid setId = editorBeatmap.BeatmapInfo.BeatmapSet?.ID ?? Guid.Empty;
            if (setId == Guid.Empty)
                return null;

            RulesetInfo? sticksRuleset = rulesetStore.GetRuleset("sticks");
            if (sticksRuleset == null || sticksRuleset.OnlineID != -1)
                return null;

            DateTimeOffset? dateAdded = realm.Run(r => r.Find<BeatmapSetInfo>(setId) is BeatmapSetInfo set && !set.DeletePending
                ? set.DateAdded
                : (DateTimeOffset?)null);
            if (dateAdded == null)
                return null;

            var loader = editor.GetParentScreen() as EditorLoader;
            var recovery = new SticksExternalEditRecovery(editor, loader, realm, beatmapManager, sticksRuleset, host, setId, dateAdded.Value);
            attached.Add(editor, recovery);
            return recovery;
        }

        /// <summary>
        /// Notifies the recovery watcher that one of the Sticks editor tabs (Compose or Setup) was disposed.
        /// Keeps watching if the parent <see cref="Editor"/> is still alive (tab switch), or checks/cleans up
        /// once the editor itself has exited.
        /// </summary>
        public void NotifyOwnerDisposed()
        {
            if (disposed || triggered)
                return;

            host.UpdateThread.Scheduler.AddOnce(checkEditorLiveness);
        }

        /// <summary>
        /// Finds the replacement beatmap set produced by <c>ImportAsUpdate</c> (matching <paramref name="originalDateAdded"/>
        /// after <paramref name="originalSetId"/> is deleted or marked <c>DeletePending</c>) and restores every intact
        /// mode-0 authored Sticks carrier in that replacement set back to the <c>sticks</c> ruleset.
        /// </summary>
        internal static IReadOnlyList<WorkingBeatmap> RestoreReplacementSet(
            BeatmapManager beatmapManager,
            RealmAccess realm,
            RulesetInfo sticksRuleset,
            Guid originalSetId,
            DateTimeOffset originalDateAdded)
            => RestoreReplacementSet(beatmapManager, realm, sticksRuleset, originalSetId, originalDateAdded, out _);

        /// <param name="replacementFound">Whether the reimported set was there to be looked through. It is not while
        /// the original is still in place, nor in the moment between osu! marking the original deleted and giving
        /// the new set the original's date.</param>
        internal static IReadOnlyList<WorkingBeatmap> RestoreReplacementSet(
            BeatmapManager beatmapManager,
            RealmAccess realm,
            RulesetInfo sticksRuleset,
            Guid originalSetId,
            DateTimeOffset originalDateAdded,
            out bool replacementFound)
        {
            Guid[]? candidateBeatmapIds = realm.Run(r =>
            {
                BeatmapSetInfo? original = r.Find<BeatmapSetInfo>(originalSetId);
                if (original != null && !original.DeletePending)
                    return null;

                // BeatmapImporter.ImportAsUpdate preserves DateAdded on the newly imported replacement set.
                var replacements = r.All<BeatmapSetInfo>()
                                    .Where(s => !s.DeletePending && s.ID != originalSetId)
                                    .AsEnumerable()
                                    .Where(s => s.DateAdded == originalDateAdded)
                                    .ToArray();

                if (replacements.Length == 0)
                    return null;

                return replacements.SelectMany(s => s.Beatmaps)
                                   .Where(b => b.Ruleset.OnlineID == 0)
                                   .Select(b => b.ID)
                                   .ToArray();
            });

            replacementFound = candidateBeatmapIds != null;

            if (candidateBeatmapIds == null || candidateBeatmapIds.Length == 0)
                return Array.Empty<WorkingBeatmap>();

            var restored = new List<WorkingBeatmap>();

            foreach (Guid beatmapId in candidateBeatmapIds)
            {
                BeatmapInfo? candidate = beatmapManager.QueryBeatmap(b => b.ID == beatmapId);
                if (candidate == null || candidate.Ruleset.OnlineID != 0)
                    continue;

                try
                {
                    if (SticksEditorBootstrap.TryRestoreAuthoredDifficulty(beatmapManager, realm, candidate, sticksRuleset, out WorkingBeatmap? working, out _)
                        && working != null)
                    {
                        restored.Add(working);
                    }
                }
                catch (Exception e)
                {
                    Logger.Log($"Skipped automatic Sticks recovery for difficulty {candidate.DifficultyName}: {e.Message}");
                }
            }

            return restored;
        }

        private void onOriginalSetChanged(IRealmCollection<BeatmapSetInfo> sender, ChangeSet? changes)
        {
            if (disposed || triggered)
                return;

            // What osu! sends every watcher when it closes its database for a moment (compacting it, say). The set is not gone.
            if (changes == null && sender.Count == 0)
                return;

            bool originalReplaced = sender.Count == 0 || sender[0].DeletePending;
            if (!originalReplaced)
                return;

            scheduleRecovery();
        }

        private void checkEditorLiveness()
        {
            if (disposed || triggered)
                return;

            // A screen with another on top of it is not alive but is still in the stack, and the editor spends the
            // whole external edit under osu!'s external edit screen. Only one taken out of the stack has closed.
            if (editor.Parent != null)
                return;

            bool originalReplaced = realm.Run(r => r.Find<BeatmapSetInfo>(originalSetId) is not BeatmapSetInfo set || set.DeletePending);
            if (originalReplaced)
            {
                scheduleRecovery();
                return;
            }

            dispose();
        }

        private void scheduleRecovery()
        {
            if (triggered)
                return;

            triggered = true;
            disposeSubscription();
            livenessCheck?.Cancel();
            livenessCheck = null;

            // Where the mapper was, in case the editor has to be opened a second time (see ensureEditorReopensInSticks).
            try
            {
                if (editor.Parent != null)
                    stateBeforeEdit = editor.GetState(sticksRuleset);
            }
            catch (Exception)
            {
                // The editor then opens at the start, as it did before.
            }

            host.UpdateThread.Scheduler.AddOnce(recoverOnUpdateThread);
        }

        private void recoverOnUpdateThread()
        {
            if (recovered)
                return;

            try
            {
                IReadOnlyList<WorkingBeatmap> restored = RestoreReplacementSet(beatmapManager, realm, sticksRuleset, originalSetId, originalDateAdded, out bool replacementFound);

                // For a set with an osu! ID, osu! marks the original deleted in the database write that adds the
                // reimported set, and gives that set the original's date only in a later write. Until then the new
                // set cannot be told from any other, so look again shortly.
                if (!replacementFound && (lookingSince ??= Stopwatch.StartNew()).ElapsedMilliseconds < stop_looking_after)
                {
                    lookAgain ??= host.UpdateThread.Scheduler.AddDelayed(recoverOnUpdateThread, look_again_every, repeat: true);
                    return;
                }

                recovered = true;
                dispose();

                if (restored.Count > 0)
                    ensureEditorReopensInSticks(restored);
            }
            catch (Exception e)
            {
                recovered = true;
                dispose();
                Logger.Log($"Automatic Sticks recovery after external edit failed: {e.Message}");
            }
        }

        private void ensureEditorReopensInSticks(IReadOnlyList<WorkingBeatmap> restored)
        {
            // Not IsAlive: the loader has the editor on top of it, and a screen under another is not alive.
            if (editorLoader == null || editorLoader.Parent == null)
                return;

            // If ExternalEditScreen has not switched yet (or EditorLoader's scheduled switch has not run yet),
            // mutating the live BeatmapInfo in Realm + refreshing WorkingBeatmapCache above is sufficient:
            // EditorLoader will pick up the restored Sticks ruleset on its first switch.
            // If EditorLoader already switched onto the mode-0 import before our callback ran, switch it
            // back to the restored Sticks difficulty once.
            var loaderScreen = (IOsuScreen)editorLoader;
            BeatmapInfo currentBeatmap = loaderScreen.Beatmap.Value.BeatmapInfo;
            RulesetInfo currentRuleset = loaderScreen.Ruleset.Value;

            if (string.Equals(currentRuleset.ShortName, "sticks", StringComparison.Ordinal))
                return;

            WorkingBeatmap? match = restored.FirstOrDefault(w => w.BeatmapInfo.ID == currentBeatmap.ID);
            if (match == null)
                return;

            editorLoader.ScheduleSwitchToExistingDifficulty(match.BeatmapInfo, stateBeforeEdit);
        }

        private void disposeSubscription()
        {
            setSubscription?.Dispose();
            setSubscription = null;
        }

        private void dispose()
        {
            if (disposed)
                return;

            disposed = true;
            disposeSubscription();
            livenessCheck?.Cancel();
            livenessCheck = null;
            lookAgain?.Cancel();
            lookAgain = null;
        }
    }
}
