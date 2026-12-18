using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Input.Bindings;
using osu.Game.Input.Handlers;
using osu.Game.Replays;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Sticks.Profiles;
using osu.Game.Rulesets.UI;
using osu.Game.Scoring;
using osu.Game.Screens.Play;

namespace osu.Game.Rulesets.Sticks.UI
{
    [Cached]
    public partial class DrawableSticksRuleset : DrawableRuleset<SticksHitObject>, IKeyBindingHandler<GlobalAction>
    {
        private const float approach_rate_step = 0.5f;
        private const float fine_approach_rate_step = 0.1f;

        protected new SticksRulesetConfigManager Config => (SticksRulesetConfigManager)base.Config;

        internal double PlayerApproachDuration => SticksHitObject.ApproachDurationFor(Config.Get<float>(SticksRulesetSetting.ApproachRate)) * gameplayRate;

        private readonly double gameplayRate = 1;

        // Allow the complete approach even at AR 0 and increased playback speed.
        // The host requests this before loading our player configuration.
        public override double GameplayStartTime => Beatmap.HitObjects.Count == 0
            ? 0
            : Beatmap.HitObjects[0].StartTime - 2000 * Math.Max(1, gameplayRate);

        private readonly BindableFloat approachRate = new BindableFloat();
        private readonly BindableFloat flickActivationThreshold = new BindableFloat();
        private readonly BindableFloat cursorHideRadius = new BindableFloat();
        private readonly BindableFloat playfieldDim = new BindableFloat();
        private readonly BindableFloat perspective = new BindableFloat();
        private readonly BindableBool sliderTrackingSparks = new BindableBool();
        private readonly BindableBool sliderHeadFollowsPath = new BindableBool();
        private readonly Bindable<SticksNoteStyle> stickNoteStyle = new Bindable<SticksNoteStyle>();
        private readonly Bindable<SticksClickNoteStyle> clickNoteStyle = new Bindable<SticksClickNoteStyle>();
        private readonly Bindable<SticksClickHoldDisplay> holdDisplay = new Bindable<SticksClickHoldDisplay>();
        private readonly BindableBool clearClickOverlaps = new BindableBool();
        private readonly Bindable<SticksHitEffectMode> hitEffects = new Bindable<SticksHitEffectMode>(SticksHitEffectMode.Perfect);
        private readonly BindableBool showCursorTrails = new BindableBool();
        private readonly BindableBool useSkinColours = new BindableBool(true);
        private readonly BindableBool saveReplays = new BindableBool(true);
        private readonly Bindable<Colour4> leftStickColour = new Bindable<Colour4>((Colour4)SticksPlayfield.LEFT_COLOUR);
        private readonly Bindable<Colour4> rightStickColour = new Bindable<Colour4>((Colour4)SticksPlayfield.RIGHT_COLOUR);
        private readonly Bindable<Colour4> overlapColour = new Bindable<Colour4>((Colour4)SticksPlayfield.OVERLAP_COLOUR);
        private readonly SticksReplayInputProvider replayInputProvider = new SticksReplayInputProvider();
        private SticksReplayStore replayStore;
        private SticksReplayStore downloadedReplayStore;
        private float replayFlickActivationThreshold = SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD;
        private SticksReplayPersistence replayPersistence;

        [Resolved(CanBeNull = true)]
        private BeatmapManager beatmapManager { get; set; }

        [Resolved(CanBeNull = true)]
        private RealmAccess realm { get; set; }

        [Resolved(CanBeNull = true)]
        private Player player { get; set; }

        [Resolved]
        private GameHost host { get; set; }

        public DrawableSticksRuleset(SticksRuleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod> mods = null)
            : base(ruleset, beatmap, mods)
        {
            foreach (Mod mod in Mods)
            {
                if (mod is IApplicableToRate rateMod)
                    gameplayRate = rateMod.ApplyToRate(0, gameplayRate);
            }
        }

        [BackgroundDependencyLoader]
        private void load(Storage storage)
        {
            replayStore = new SticksReplayStore(storage);
            downloadedReplayStore = SticksReplayStore.Downloads(storage);
            if (realm != null)
            {
                var profile = player is SoloPlayer && beatmapManager != null ? new SticksProfileTracker(storage, beatmapManager) : null;
                replayPersistence = new SticksReplayPersistence(replayStore, realm, profile == null ? null : profile.Record);
            }

            Config.BindWith(SticksRulesetSetting.ApproachRate, approachRate);
            approachRate.BindValueChanged(rate => applyApproachRate(rate.NewValue), true);
            Config.BindWith(SticksRulesetSetting.FlickActivationThreshold, flickActivationThreshold);
            flickActivationThreshold.BindValueChanged(threshold =>
                ((SticksPlayfield)Playfield).FlickActivationThreshold = threshold.NewValue, true);
            Config.BindWith(SticksRulesetSetting.CursorHideRadius, cursorHideRadius);
            cursorHideRadius.BindValueChanged(radius =>
                ((SticksPlayfield)Playfield).CursorHideRadius = radius.NewValue, true);
            Config.BindWith(SticksRulesetSetting.PlayfieldDim, playfieldDim);
            playfieldDim.BindValueChanged(dim =>
                ((SticksPlayfield)Playfield).PlayfieldDim = dim.NewValue, true);
            Config.BindWith(SticksRulesetSetting.Perspective, perspective);
            perspective.BindValueChanged(value =>
                ((SticksPlayfield)Playfield).Perspective = value.NewValue, true);
            Config.BindWith(SticksRulesetSetting.SliderTrackingSparks, sliderTrackingSparks);
            sliderTrackingSparks.BindValueChanged(enabled =>
                ((SticksPlayfield)Playfield).SliderTrackingSparks = enabled.NewValue, true);
            Config.BindWith(SticksRulesetSetting.SliderHeadFollowsPath, sliderHeadFollowsPath);
            sliderHeadFollowsPath.BindValueChanged(enabled =>
                ((SticksPlayfield)Playfield).SliderHeadFollowsPath = enabled.NewValue, true);
            Config.BindWith(SticksRulesetSetting.StickNoteStyle, stickNoteStyle);
            stickNoteStyle.BindValueChanged(style => ((SticksPlayfield)Playfield).StickNoteStyle = style.NewValue, true);
            ((SticksPlayfield)Playfield).ClickColours.Bind(Config);
            Config.BindWith(SticksRulesetSetting.ClickNoteStyle, clickNoteStyle);
            Config.BindWith(SticksRulesetSetting.ClearClickOverlaps, clearClickOverlaps);
            clearClickOverlaps.BindValueChanged(value => ((SticksPlayfield)Playfield).ClearClickOverlaps = value.NewValue, true);
            ((SticksPlayfield)Playfield).BindClickButtons(Config);
            holdDisplay.BindValueChanged(display => ((SticksPlayfield)Playfield).ClickHoldDisplay = display.NewValue);
            clickNoteStyle.BindValueChanged(style =>
            {
                ((SticksPlayfield)Playfield).ClickNoteStyle = style.NewValue;
                holdDisplay.UnbindBindings();
                Config.BindWith(SticksRulesetConfigManager.HoldDisplaySetting(style.NewValue), holdDisplay);
            }, true);
            Config.BindWith(SticksRulesetSetting.HitEffects, hitEffects);
            hitEffects.BindValueChanged(mode =>
                ((SticksPlayfield)Playfield).HitEffects = mode.NewValue, true);
            Config.BindWith(SticksRulesetSetting.ShowCursorTrails, showCursorTrails);
            showCursorTrails.BindValueChanged(enabled =>
                ((SticksPlayfield)Playfield).ShowCursorTrails = enabled.NewValue, true);
            Config.BindWith(SticksRulesetSetting.UseSkinColours, useSkinColours);
            useSkinColours.BindValueChanged(enabled =>
                ((SticksPlayfield)Playfield).UseSkinColours = enabled.NewValue, true);
            Config.BindWith(SticksRulesetSetting.SaveReplays, saveReplays);
            Config.BindWith(SticksRulesetSetting.LeftStickColour, leftStickColour);
            Config.BindWith(SticksRulesetSetting.RightStickColour, rightStickColour);
            Config.BindWith(SticksRulesetSetting.OverlapColour, overlapColour);
            leftStickColour.BindValueChanged(_ => applyColours(), true);
            rightStickColour.BindValueChanged(_ => applyColours(), true);
            overlapColour.BindValueChanged(_ => applyColours(), true);
        }

        public override PlayfieldAdjustmentContainer CreatePlayfieldAdjustmentContainer() => new SticksPlayfieldAdjustmentContainer();

        protected override Playfield CreatePlayfield() => new SticksPlayfield(replayInputProvider);

        protected override ReplayInputHandler CreateReplayInputHandler(Replay replay) => new SticksFramedReplayInputHandler(
            replay,
            replayInputProvider,
            () => ((SticksPlayfield)Playfield).PhysicalStickDistanceAtGameEdge,
            replayFlickActivationThreshold);

        protected override ReplayRecorder CreateReplayRecorder(Score score)
        {
            replayPersistence?.Track(score, flickActivationThreshold.Value, saveReplay: saveReplays.Value);

            // The host scheduler survives the departing gameplay drawable and recorder.
            return new SticksReplayRecorder(score, (SticksPlayfield)Playfield, Config.LockFlickActivationThreshold(host.UpdateThread.Scheduler));
        }

        public override void SetReplayScore(Score replayScore)
        {
            // Unlike a normal player, editor test play can toggle autoplay on and off while the
            // same drawable ruleset remains alive. Do not retain the last bot stick position
            // while lazer replaces or removes its replay handler.
            replayInputProvider.Deactivate();

            replayFlickActivationThreshold = SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD;
            // Another player's downloaded replay is not in the local store; it must still play with its recorded threshold.
            if (replayScore != null && replayStore != null && !replayStore.TryRestore(replayScore, out replayFlickActivationThreshold))
                downloadedReplayStore.TryRestore(replayScore, out replayFlickActivationThreshold);

            base.SetReplayScore(replayScore);
        }

        public override DrawableHitObject<SticksHitObject> CreateDrawableRepresentation(SticksHitObject hitObject)
        {
            hitObject.ApplyPlayerApproachRate(Config.Get<float>(SticksRulesetSetting.ApproachRate), gameplayRate);

            DrawableHitObject<SticksHitObject> drawable = hitObject switch
            {
                SticksSlider slider => new DrawableSticksSlider(slider),
                SticksHold hold => new DrawableSticksHold(hold),
                SticksSlice slice => new DrawableSticksSlice(slice),
                SticksClick click => new DrawableSticksClick(click),
                SticksFlick flick => new DrawableSticksFlick(flick),
                _ => null,
            };

            if (drawable != null)
                drawable.HitObjectApplied += restorePlayerApproachRate;

            return drawable;
        }

        private void restorePlayerApproachRate(DrawableHitObject drawable)
        {
            // Editing reapplies map defaults and rebuilds slider checkpoints without
            // recreating the drawable. Restore the display preference on every apply.
            ((SticksHitObject)drawable.HitObject).ApplyPlayerApproachRate(Config.Get<float>(SticksRulesetSetting.ApproachRate), gameplayRate);
            refreshApproachTransforms(drawable);
        }

        protected override PassThroughInputManager CreateInputManager() => new SticksInputManager(Ruleset?.RulesetInfo);

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            float step = e.CurrentState.Keyboard.ShiftPressed ? fine_approach_rate_step : approach_rate_step;

            switch (e.Action)
            {
                case GlobalAction.IncreaseScrollSpeed:
                    adjustApproachRate(step);
                    return true;

                case GlobalAction.DecreaseScrollSpeed:
                    adjustApproachRate(-step);
                    return true;

                default:
                    return false;
            }
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        private void adjustApproachRate(float amount)
        {
            if (player?.AllowCriticalSettingsAdjustment == false)
                return;

            approachRate.Value += amount;
        }

        private void applyApproachRate(float value)
        {
            foreach (SticksHitObject hitObject in Beatmap.HitObjects)
                hitObject.ApplyPlayerApproachRate(value, gameplayRate);

            foreach (DrawableHitObject drawable in Playfield.AllHitObjects)
                refreshApproachTransforms(drawable);
        }

        private static void refreshApproachTransforms(DrawableHitObject drawable)
        {
            if (drawable is ISticksApproachRateAdjustable adjustable)
                adjustable.RefreshApproachTransforms();

            foreach (DrawableHitObject nested in drawable.NestedHitObjects)
                refreshApproachTransforms(nested);
        }

        private void applyColours() => ((SticksPlayfield)Playfield).SetColours(
            leftStickColour.Value,
            rightStickColour.Value,
            overlapColour.Value);

        protected override void Dispose(bool isDisposing)
        {
            // Dispose before the drawable hierarchy. If an incomplete recorder is detached as part
            // of a retry or quit, it must not begin a new persistence operation while children expire.
            replayPersistence?.Dispose();
            base.Dispose(isDisposing);
        }
    }
}
