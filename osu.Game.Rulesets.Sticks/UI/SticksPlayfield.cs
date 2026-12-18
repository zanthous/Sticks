using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Lines;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders.Types;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Replays;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Skinning;
using osu.Game.Rulesets.UI;
using osu.Game.Skinning;
using osu.Game.Screens.Edit;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.UI
{
    [Cached]
    public partial class SticksPlayfield : Playfield
    {
        public const float SIZE = 640;
        public const float GUIDE_RADIUS = 230;
        public const float LANE_OFFSET = 16;
        public const float OUTER_RADIUS = GUIDE_RADIUS + LANE_OFFSET;
        public const float INNER_RADIUS = GUIDE_RADIUS - LANE_OFFSET;
        public const float RELAX_DIRECTION_LENGTH_FRACTION = 0.25f;

        /// <summary>The largest <see cref="CursorHideRadius"/> that can be chosen. Any larger and a cursor would rarely show.</summary>
        public const float MAX_CURSOR_HIDE_RADIUS = 0.9f;

        // How far back inside the hiding radius a shown cursor must come before it hides, so a stick resting on
        // the edge does not flicker. Never more than a quarter of the radius, so a small radius still hides.
        private const float cursor_hide_margin = 0.05f;

        private const float guide_ring_thickness = 2;
        private const float max_perspective_depth = 4;
        public static readonly Color4 LEFT_COLOUR = SticksHitObject.LEFT_DISPLAY_COLOUR;
        public static readonly Color4 RIGHT_COLOUR = SticksHitObject.RIGHT_DISPLAY_COLOUR;
        public static readonly Color4 OVERLAP_COLOUR = Color4Extensions.FromHex("C05CFF");

        private readonly Circle playfieldDim;
        private readonly SticksStickCursor leftCursor;
        private readonly SticksStickCursor rightCursor;
        private readonly SticksCursorTrail leftTrail;
        private readonly SticksCursorTrail rightTrail;
        private readonly SmoothPath leftRelaxDirectionLine;
        private readonly SmoothPath rightRelaxDirectionLine;
        internal readonly ClickLayer ClickHoldBodies;
        internal readonly ClickLayer ClickHoldPresses;
        internal readonly ClickLayer ClickTaps;
        private readonly Container radialPathLayer;
        private readonly SticksRibbonBuffer radialPathBuffer;
        private readonly SticksCenterOutNoteOverlapLayer noteOverlapLayer;
        private readonly SticksContactBurstLayer contactBurstLayer;
        private readonly SticksPerfectContactLayer perfectContactLayer;
        private readonly SticksPerfectHitTracker perfectHitTracker = new SticksPerfectHitTracker();
        private readonly SticksJudgementDisplay judgementDisplay;
        private readonly SticksInputTracker input = new SticksInputTracker();
        private readonly SticksReplayInputProvider replayInputProvider;
        private bool leftTrailWasVisible;
        private bool rightTrailWasVisible;
        // Exactly as the controller reports them. See SticksRawStickInput.
        private float leftX;
        private float leftY;
        private float rightX;
        private float rightY;
        private float leftTrigger;
        private float rightTrigger;
        private bool leftShoulderPressed;
        private bool rightShoulderPressed;
        private bool leftStickPressed;
        private bool rightStickPressed;
        private bool lastReportedLeftStickPressed;
        private bool lastReportedRightStickPressed;
        private readonly SticksClickInput leftClickInput = new SticksClickInput();
        private readonly SticksClickInput rightClickInput = new SticksClickInput();
        private readonly SticksRimLight leftRimLight;
        private readonly SticksRimLight rightRimLight;
        private bool showingReplayInput;
        private readonly SticksStrumButtonState leftTriggerButton = new SticksStrumButtonState();
        private readonly SticksStrumButtonState rightTriggerButton = new SticksStrumButtonState();
        private readonly SticksStrumButtonState leftShoulderButton = new SticksStrumButtonState();
        private readonly SticksStrumButtonState rightShoulderButton = new SticksStrumButtonState();
        private Vector2 lastReportedPhysicalLeft;
        private Vector2 lastReportedPhysicalRight;
        private bool lastReportedLeftTrigger;
        private bool lastReportedRightTrigger;
        private bool lastReportedLeftShoulder;
        private bool lastReportedRightShoulder;
        private Vector2 relaxedLeftDirection;
        private Vector2 relaxedRightDirection;
        private bool leftCursorAwayFromCenter;
        private bool rightCursorAwayFromCenter;
        private Color4 leftColour = LEFT_COLOUR;
        private Color4 rightColour = RIGHT_COLOUR;
        private Color4 overlapColour = OVERLAP_COLOUR;
        private Color4 configuredLeftColour = LEFT_COLOUR;
        private Color4 configuredRightColour = RIGHT_COLOUR;
        private Color4 configuredOverlapColour = OVERLAP_COLOUR;
        private Color4? skinLeftColour;
        private Color4? skinRightColour;
        private Color4? skinOverlapColour;
        private bool useSkinColours = true;
        private SticksHitEffectMode hitEffects = SticksHitEffectMode.Perfect;

        public bool UseSkinColours
        {
            get => useSkinColours;
            set
            {
                if (useSkinColours == value)
                    return;

                useSkinColours = value;
                applyColours();
            }
        }

        [Resolved(CanBeNull = true)]
        private EditorClock editorClock { get; set; }

        [Resolved(CanBeNull = true)]
        private Player player { get; set; }

        [Resolved(CanBeNull = true)]
        private DrawableRuleset drawableRuleset { get; set; }

        internal bool IsPausedEditorPreview => editorClock != null && player == null && !editorClock.IsRunning;

        public int ColourVersion { get; private set; }

        public event Action<bool> PhysicalStickInputChanged;

        public bool ShowCursorTrails { get; set; }

        /// <summary>
        /// How close to the center a stick's cursor is hidden, as a fraction of the way to the hit ring. 0 never
        /// hides it. A hidden cursor shows once it is past this and hides again only once it is back inside it by a
        /// small margin, so a stick resting on the edge does not flicker.
        /// </summary>
        public float CursorHideRadius { get; set; }

        public float PlayfieldDim
        {
            get => playfieldDim.Alpha;
            set => playfieldDim.Alpha = Math.Clamp(value, 0, 1);
        }

        /// <summary>
        /// Shows the playfield as a tunnel during gameplay, from 0 (flat) to 1 (deepest).
        /// Display only: objects still reach the hit ring at their hit time.
        /// </summary>
        public float Perspective { get; set; }

        /// <summary>
        /// How many times farther away than the hit ring objects appear from. The editor stays flat,
        /// because its placement tools convert playfield positions back into times.
        /// </summary>
        internal float PerspectiveDepth => player == null ? 1 : 1 + Math.Clamp(Perspective, 0, 1) * (max_perspective_depth - 1);

        /// <summary>
        /// The radius an object is drawn at during its approach.
        /// </summary>
        internal float ApproachRadiusAt(double time, double hitTime, double approachDuration) =>
            GUIDE_RADIUS * PerspectiveProgress(CenterOutProgressAt(time, hitTime, approachDuration), PerspectiveDepth);

        /// <summary>
        /// Shows restrained contact feedback while objects are successfully played.
        /// </summary>
        public bool SliderTrackingSparks { get; set; }

        public bool SliderHeadFollowsPath { get; set; }

        public SticksNoteStyle StickNoteStyle { get; set; }
        internal readonly SticksClickPalette ClickColours = new SticksClickPalette();
        public SticksClickNoteStyle ClickNoteStyle { get; set; } = SticksRulesetConfigManager.DEFAULT_CLICK_NOTE_STYLE;
        public SticksClickHoldDisplay ClickHoldDisplay { get; set; }
        public bool ClearClickOverlaps { get; set; }

        public SticksHitEffectMode HitEffects
        {
            get => hitEffects;
            set
            {
                if (hitEffects == value)
                    return;

                hitEffects = value;
                perfectHitTracker.Clear();
                if (value == SticksHitEffectMode.Never)
                    perfectContactLayer.Clear();
            }
        }

        /// <summary>
        /// When active, each stick retains its latest direction supplied beyond the normal slider
        /// tracking cutoff, and gestures are generated when that direction can play an object.
        /// </summary>
        public bool RelaxMode { get; set; }

        public bool EitherStick { get; set; }
        private readonly WeakReference<ISticksTrackingSource>[] trackingOwners = new WeakReference<ISticksTrackingSource>[2];
        private readonly double[] lastSliderTickContact = { double.NegativeInfinity, double.NegativeInfinity };
        private readonly double[] lastAimContact = { double.NegativeInfinity, double.NegativeInfinity };
        private double previousContactFrame = double.NaN;
        public static StickSide OppositeSide(StickSide side) => side == StickSide.Left ? StickSide.Right : StickSide.Left;
        private static int handIndex(StickSide side) => side == StickSide.Left ? 0 : 1;
        internal void ClaimTracking(ISticksTrackingSource source, StickSide side)
        {
            if (EitherStick)
            {
                ReleaseTracking(source);
                trackingOwners[handIndex(side)] = new WeakReference<ISticksTrackingSource>(source);
            }
        }
        internal bool IsTrackingOwner(ISticksTrackingSource source, StickSide side) =>
            trackingOwners[handIndex(side)]?.TryGetTarget(out var owner) == true && ReferenceEquals(owner, source);
        internal bool CanTrackSliderTicks(ISticksTrackingSource source, StickSide side) =>
            !EitherStick || trackingOwners[handIndex(side)]?.TryGetTarget(out var owner) != true
            || ReferenceEquals(owner, source) || !owner.TrackingAuthorised;

        internal bool TryClaimSliderTick(StickSide side, double time)
        {
            if (!EitherStick)
                return true;

            int hand = handIndex(side);
            if (Math.Abs(lastSliderTickContact[hand] - time) < 0.01)
                return false;

            lastSliderTickContact[hand] = time;
            return true;
        }

        internal void ReleaseTracking(ISticksTrackingSource source)
        {
            for (int i = 0; i < trackingOwners.Length; i++)
                if (trackingOwners[i]?.TryGetTarget(out var owner) == true && ReferenceEquals(owner, source))
                    trackingOwners[i] = null;
        }
        internal bool TryClaimAimContact(StickSide side, double time)
        {
            int hand = handIndex(side);
            if (Math.Abs(lastAimContact[hand] - time) < 0.01)
                return false;
            lastAimContact[hand] = time;
            return true;
        }

        /// <summary>
        /// Replaces outward flick detection with a trigger press made while the corresponding
        /// stick is already aimed beyond the activation boundary.
        /// </summary>
        public bool StrumMode
        {
            get => !input.FlickGesturesEnabled;
            set => input.FlickGesturesEnabled = !value;
        }

        /// <summary>
        /// The physical stick magnitude represented as full distance for gameplay, gesture detection,
        /// and the cursor.
        /// </summary>
        public float PhysicalStickDistanceAtGameEdge { get; set; } = 1;

        private float configuredFlickActivationThreshold = SticksInputTracker.DEFAULT_ACTIVATION_THRESHOLD;

        /// <summary>
        /// Mapped gameplay radius which an armed stick must cross to create a flick.
        /// Recharge is derived thirty percentage points below this value in physical space.
        /// </summary>
        public float FlickActivationThreshold
        {
            get => replayInputProvider.Active ? replayInputProvider.FlickActivationThreshold : configuredFlickActivationThreshold;
            set
            {
                configuredFlickActivationThreshold = Math.Clamp(value, SticksInputTracker.MIN_ACTIVATION_THRESHOLD, SticksInputTracker.MAX_ACTIVATION_THRESHOLD);
                input.ActivationThreshold = FlickActivationThreshold;
            }
        }

        public float RechargeThreshold => SticksInputTracker.RechargeThresholdFor(FlickActivationThreshold);

        public CircularContainer LeftStickCursor => leftCursor;

        public CircularContainer RightStickCursor => rightCursor;

        public Color4 ColourFor(StickSide side) => side == StickSide.Left ? leftColour : rightColour;

        internal Color4 ClickColourFor(StickSide? side) => ClickColours.ColourFor(side, side.HasValue ? ColourFor(side.Value) : OverlapColour);

        public Color4 SliceColourFor(SticksSlice note)
        {
            foreach (DrawableHitObject drawable in HitObjectContainer.AliveObjects)
            {
                if (drawable is DrawableSticksSlice other && !other.Judged && other.HitObject != note
                    && other.HitObject.Side != note.Side && other.HitObject.Direction == note.Direction
                    && Math.Abs(other.HitObject.StartTime - note.StartTime) < 0.01
                    && Math.Abs(SticksHitObject.DeltaAngle(other.HitObject.Angle, note.Angle)) < 0.01)
                    return OverlapColour;
            }
            return ColourFor(note.Side);
        }

        public Color4 OverlapColour => overlapColour;

        public Color4 HighlightColourFor(StickSide side) => DeriveHighlight(ColourFor(side));

        public Color4 OverlapHighlightColour => DeriveHighlight(overlapColour);

        public static Color4 DeriveHighlight(Color4 colour)
        {
            const float brightness = 1.25f;
            const float whiteMix = 0.15f;
            float r = Math.Min(1, colour.R * brightness);
            float g = Math.Min(1, colour.G * brightness);
            float b = Math.Min(1, colour.B * brightness);
            return new Color4(
                r + (1 - r) * whiteMix,
                g + (1 - g) * whiteMix,
                b + (1 - b) * whiteMix,
                1);
        }

        public void SetColours(Color4 left, Color4 right, Color4 overlap)
        {
            configuredLeftColour = left.Opacity(1f);
            configuredRightColour = right.Opacity(1f);
            configuredOverlapColour = overlap.Opacity(1f);
            applyColours();
        }

        private void skinChanged(ISkinSource skin)
        {
            skinLeftColour = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksLeft"))?.Value;
            skinRightColour = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksRight"))?.Value;
            skinOverlapColour = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksOverlap"))?.Value;
            applyColours();
        }

        private void applyColours()
        {
            Color4 left = (useSkinColours ? skinLeftColour ?? configuredLeftColour : configuredLeftColour).Opacity(1f);
            Color4 right = (useSkinColours ? skinRightColour ?? configuredRightColour : configuredRightColour).Opacity(1f);
            Color4 overlap = (useSkinColours ? skinOverlapColour ?? configuredOverlapColour : configuredOverlapColour).Opacity(1f);

            if (leftColour == left && rightColour == right && overlapColour == overlap)
                return;

            leftColour = left;
            rightColour = right;
            overlapColour = overlap;
            ColourVersion++;

            leftCursor.SetPaletteColour(leftColour);
            rightCursor.SetPaletteColour(rightColour);
            leftTrail.SetPaletteColour(leftColour, coloursMatchAtSettingsPrecision(leftColour, LEFT_COLOUR));
            rightTrail.SetPaletteColour(rightColour, coloursMatchAtSettingsPrecision(rightColour, RIGHT_COLOUR));
            leftRelaxDirectionLine.Colour = leftColour;
            rightRelaxDirectionLine.Colour = rightColour;
            noteOverlapLayer.SetColour(overlapColour);
            radialPathBuffer.SetPalette(leftColour, rightColour, overlapColour);
        }

        private static bool coloursMatchAtSettingsPrecision(Color4 first, Color4 second)
        {
            // Colour settings are serialised through 8-bit hexadecimal values. Defaults such as
            // 0.62 therefore return as 158/255 and must still select the untouched authored trail.
            const float tolerance = 1f / byte.MaxValue + 0.000001f;
            return Math.Abs(first.R - second.R) <= tolerance
                   && Math.Abs(first.G - second.G) <= tolerance
                   && Math.Abs(first.B - second.B) <= tolerance;
        }

        /// <summary>
        /// Returns the controller position in stick units, before any gameplay distance mapping.
        /// Replays must store this rather than <see cref="StickVector"/>, because that mapping is
        /// reapplied during playback.
        /// </summary>
        public Vector2 PhysicalStickVector(StickSide side) => SticksStickResponse.FromRaw(side == StickSide.Left
            ? new Vector2(leftX, leftY)
            : new Vector2(rightX, rightY));

        internal void BindClickButtons(SticksRulesetConfigManager config)
        {
            config.BindWith(SticksRulesetSetting.ClickL1, leftClickInput.ShoulderEnabled);
            config.BindWith(SticksRulesetSetting.ClickL2, leftClickInput.TriggerEnabled);
            config.BindWith(SticksRulesetSetting.ClickL3, leftClickInput.StickEnabled);
            config.BindWith(SticksRulesetSetting.ClickR1, rightClickInput.ShoulderEnabled);
            config.BindWith(SticksRulesetSetting.ClickR2, rightClickInput.TriggerEnabled);
            config.BindWith(SticksRulesetSetting.ClickR3, rightClickInput.StickEnabled);
        }

        // Filter the physical sample shared by gameplay and recording. Playback supplies
        // the recorded buttons afterwards, independent of the viewer's preferences.
        public bool TriggerPressed(StickSide side) => side == StickSide.Left
            ? (StrumMode || leftClickInput.TriggerEnabled.Value) && isTriggerPressed(leftTrigger)
            : (StrumMode || rightClickInput.TriggerEnabled.Value) && isTriggerPressed(rightTrigger);

        public bool StickPressed(StickSide side) => side == StickSide.Left
            ? leftClickInput.StickEnabled.Value && leftStickPressed
            : rightClickInput.StickEnabled.Value && rightStickPressed;

        public bool ShoulderPressed(StickSide side) => side == StickSide.Left
            ? (StrumMode || leftClickInput.ShoulderEnabled.Value) && leftShoulderPressed
            : (StrumMode || rightClickInput.ShoulderEnabled.Value) && rightShoulderPressed;

        /// <summary>
        /// Duration objects remain trackable only while the physical stick is strictly outside
        /// the recharge boundary. Entering the boundary both drops tracking and rearms a flick.
        /// </summary>
        public bool IsStickBeyondRechargeBoundary(StickSide side) =>
            input.IsBeyondRechargeBoundary(side);

        public SticksPlayfield(SticksReplayInputProvider replayInputProvider = null)
        {
            this.replayInputProvider = replayInputProvider ?? new SticksReplayInputProvider();
            Anchor = Anchor.Centre;
            Origin = Anchor.Centre;

            AddRangeInternal(new Drawable[]
            {
                new SticksSkinnedSprite("sticks-playfield-background")
                {
                    Size = new Vector2(SIZE),
                    Depth = 30,
                },
                playfieldDim = new Circle
                {
                    Name = "Playfield dim",
                    Position = new Vector2(SIZE / 2),
                    Origin = Anchor.Centre,
                    Size = new Vector2(GUIDE_RADIUS * 2),
                    Colour = Color4.Black,
                    Alpha = 0.7f,
                    Depth = 25,
                },
                leftRimLight = new SticksRimLight(StickSide.Left),
                rightRimLight = new SticksRimLight(StickSide.Right),
                new SticksSkinnedSprite("sticks-playfield", ring(GUIDE_RADIUS, Color4.White.Opacity(0.55f)))
                {
                    Size = new Vector2(SIZE),
                },
                new PlayfieldSkinObserver(skinChanged),
                leftRelaxDirectionLine = relaxDirectionLine(LEFT_COLOUR),
                rightRelaxDirectionLine = relaxDirectionLine(RIGHT_COLOUR),
                // Larger depth draws first. Even a tap's full circle must sit behind
                // the ribbons, which are outside the normal hit object container.
                ClickHoldBodies = new ClickLayer { Depth = 8 },
                ClickHoldPresses = new ClickLayer { Depth = 7 },
                ClickTaps = new ClickLayer { Depth = 6 },
                radialPathBuffer = new SticksRibbonBuffer()
                {
                    RelativeSizeAxes = Axes.Both,
                    Depth = 5,
                    // Max-blended ribbon colours require zero RGB in transparent pixels.
                    // Color4.Transparent is transparent white, which wins a component-wise
                    // maximum and washes every isolated ribbon fill to white.
                    BackgroundColour = new Color4(0, 0, 0, 0),
                    Child = radialPathLayer = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                },
                // Note markers deliberately live outside the max-blended ribbon buffer. They
                // therefore replace slider colour normally and remain fully opaque when the two
                // overlap, while ribbon intersections use the configured overlap colour below.
                HitObjectContainer,
                noteOverlapLayer = new SticksCenterOutNoteOverlapLayer(this),
                contactBurstLayer = new SticksContactBurstLayer(),
                perfectContactLayer = new SticksPerfectContactLayer(),
                judgementDisplay = new SticksJudgementDisplay(),
                leftTrail = new SticksCursorTrail("Cursors/blue", "sticks-cursortrail-left"),
                rightTrail = new SticksCursorTrail("Cursors/red", "sticks-cursortrail-right"),
                leftCursor = new SticksStickCursor(StickSide.Left, LEFT_COLOUR),
                rightCursor = new SticksStickCursor(StickSide.Right, RIGHT_COLOUR),
            });
            leftTrail.SetPaletteColour(leftColour, preserveAuthored: true);
            rightTrail.SetPaletteColour(rightColour, preserveAuthored: true);
        }

        internal sealed partial class ClickLayer : Container
        {
            public ClickLayer() => RelativeSizeAxes = Axes.Both;

            // Editor placement previews may be disposed off the update thread.
            public void Retire(Drawable proxy) => Scheduler.Add(() => Remove(proxy, true));
        }

        internal void AddRadialPath(SticksRadialTimelinePath path)
        {
            if (path.Parent == null)
                radialPathLayer.Add(path);
        }

        internal void DetachRadialPath(SticksRadialTimelinePath path)
        {
            if (path.Parent == radialPathLayer)
                radialPathLayer.Remove(path, false);
        }

        internal void RemoveRadialPath(SticksRadialTimelinePath path)
        {
            if (path.Parent == null)
            {
                // Detached paths have no drawable-tree mutation to defer. Dispose now
                // so shutdown cannot strand them in a scheduler that will not run again.
                path.Dispose();
                return;
            }

            // Hit object disposal may be initiated by the host's shutdown thread. Defer the
            // child mutation; if the playfield is also shutting down, its normal disposal owns it.
            Scheduler.Add(() =>
            {
                if (path.Parent == radialPathLayer)
                    radialPathLayer.Remove(path, true);
                else
                    path.Dispose();
            });
        }

        internal void TriggerContactBurst(StickSide side, float angle, float hitSpan, bool completion = false)
        {
            if (!SliderTrackingSparks)
                return;

            contactBurstLayer.Trigger(
                angle,
                hitSpan,
                ColourFor(side),
                completion);
        }

        [BackgroundDependencyLoader]
        private void load(IBeatmap beatmap)
        {
            int maxSliderTicks = beatmap.HitObjects.OfType<SticksSlider>()
                                        .Select(slider => slider.NestedHitObjects.OfType<SticksSliderTick>().Count())
                                        .DefaultIfEmpty(0)
                                        .Max();
            int maxHoldTicks = beatmap.HitObjects.Where(note => note is SticksHold or SticksClickHold)
                                      .Select(hold => hold.NestedHitObjects.OfType<SticksHoldTick>().Count())
                                      .DefaultIfEmpty(0)
                                      .Max();
            int maxRepeats = beatmap.HitObjects.OfType<SticksSlider>()
                                    .Select(slider => slider.NestedHitObjects.OfType<SticksSliderRepeat>().Count())
                                    .DefaultIfEmpty(0)
                                    .Max();
            int maxExtensions = beatmap.HitObjects.OfType<SticksSlider>()
                                       .Select(slider => slider.NestedHitObjects.OfType<SticksSliderExtension>().Count())
                                       .DefaultIfEmpty(0)
                                       .Max();

            RegisterPool<SticksSliderHead, DrawableSticksSliderHead>(10, 100);
            RegisterPool<SticksHoldHead, DrawableSticksHoldHead>(10, 100);
            RegisterPool<SticksAngleComponent, DrawableSticksAngleComponent>(20, 200);
            RegisterPool<SticksSliderTick, DrawableSticksSliderTick>(Math.Clamp(maxSliderTicks, 10, 100), Math.Max(maxSliderTicks, 200));
            RegisterPool<SticksHoldTick, DrawableSticksHoldTick>(Math.Clamp(maxHoldTicks, 10, 100), Math.Max(maxHoldTicks, 200));
            RegisterPool<SticksSliderRepeat, DrawableSticksSliderRepeat>(Math.Max(maxRepeats, 10), Math.Max(maxRepeats, 100));
            RegisterPool<SticksSliderExtension, DrawableSticksSliderExtension>(Math.Clamp(maxExtensions, 10, 100), Math.Max(maxExtensions, 100));
            RegisterPool<SticksSliderTail, DrawableSticksSliderTail>(10, 100);
            RegisterPool<SticksHoldTail, DrawableSticksHoldTail>(10, 100);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            NewResult += onNewResult;
            judgementDisplay.HeadJudged += onHeadJudged;
            RevertResult += onRevertResult;
        }

        protected override void Dispose(bool isDisposing)
        {
            NewResult -= onNewResult;
            judgementDisplay.HeadJudged -= onHeadJudged;
            RevertResult -= onRevertResult;
            base.Dispose(isDisposing);
        }

        private void onNewResult(DrawableHitObject judgedObject, JudgementResult result)
        {
            if (judgedObject is DrawableSticksSlice slice && result.Type.IsHit())
                TriggerContactBurst(slice.HitObject.Side, slice.HitObject.Angle, slice.HitObject.PrimaryHitAngle);
            else if (judgedObject is DrawableSticksFlick flick && result.Type.IsHit())
                TriggerContactBurst(flick.HitObject.Side, flick.HitObject.Angle, flick.HitObject.PrimaryHitAngle);
            else if (judgedObject is DrawableSticksSliderTail tail && result.Type == HitResult.SliderTailHit)
                TriggerContactBurst(tail.HitObject.Side, tail.HitObject.Angle, tail.HitObject.PrimaryHitAngle, completion: true);
            else if (judgedObject is DrawableSticksHoldTail holdTail && !holdTail.IsClickTail && result.Type == HitResult.SliderTailHit)
                TriggerContactBurst(holdTail.HitObject.Side, holdTail.HitObject.Angle, holdTail.HitObject.PrimaryHitAngle, completion: true);

            // Contact feedback also needs the complete grade when correction dots are hidden.
            judgementDisplay.Process(result, DisplayJudgements.Value);
        }

        private void onHeadJudged(SticksHitObject source, HitResult result)
        {
            // Clicks have no contact angle. Hit effects accent directional heads only.
            if (HitEffects == SticksHitEffectMode.Never || source is not SticksAngleComponent || IsPausedEditorPreview)
                return;

            // Always responds to each successful head immediately, including one hand of
            // a stack whose other hand misses. Perfect mode still waits for both grades.
            if (HitEffects == SticksHitEffectMode.Always)
            {
                if (result.IsHit())
                    perfectContactLayer.Trigger(source.Angle, source.PrimaryHitAngle, ColourFor(source.Side));
                return;
            }

            SticksHitObject partner = null;
            foreach (DrawableHitObject drawable in ((SticksHitObjectContainer)HitObjectContainer).VisibleObjects)
            {
                SticksHitObject head = drawable switch
                {
                    DrawableSticksFlick flick => flick.HitObject,
                    DrawableSticksSlider slider => slider.HitObject.NestedHitObjects.OfType<SticksSliderHead>().FirstOrDefault(),
                    DrawableSticksHold hold => hold.HitObject.NestedHitObjects.OfType<SticksHoldHead>().FirstOrDefault(),
                    _ => null,
                };
                if (!SticksPerfectHitTracker.IsExactStack(source, head))
                    continue;
                partner = head.NestedHitObjects.OfType<SticksAngleComponent>().FirstOrDefault();
                if (partner != null)
                    break;
            }

            bool perfect = perfectHitTracker.TryResolve(source, result, partner, out bool bothSticks);
            if (perfect)
                perfectContactLayer.Trigger(source.Angle, source.PrimaryHitAngle, bothSticks ? OverlapColour : ColourFor(source.Side));
        }

        private void onRevertResult(JudgementResult result)
        {
            contactBurstLayer.ClearBursts();
            perfectContactLayer.Clear();
            perfectHitTracker.Clear();
            judgementDisplay.Revert(result);
        }

        public Vector2 StickVector(StickSide side) => input.VectorFor(side);

        public static Vector2 MapStickDistance(Vector2 value, float physicalDistanceAtGameEdge)
        {
            float length = value.Length;

            if (length == 0)
                return Vector2.Zero;

            physicalDistanceAtGameEdge = Math.Clamp(physicalDistanceAtGameEdge, 0.01f, 1);
            float gameDistance = Math.Min(length / physicalDistanceAtGameEdge, 1);
            return value / length * gameDistance;
        }

        public long FlickSequence(StickSide side) => input.SequenceFor(side);

        public SticksInputTracker.FlickEvent LastFlick(StickSide side) => input.LastFlickFor(side);

        /// <summary>
        /// Claims a flick for the best matching unjudged note head in this stick's overlapping hit windows.
        /// This prevents whichever drawable happens to update first from stealing the gesture.
        /// </summary>
        public bool TryConsumeHeadFlick(DrawableHitObject requester, StickSide side, long sequence)
        {
            SticksInputTracker.FlickEvent flick = input.LastFlickFor(side);
            DrawableHitObject target = findPreferredHeadTarget(side, flick);

            if (flick.Sequence != sequence
                || target != requester
                || isBlockedByEarlierHead(headHitObjectFor(target).Side, headHitObjectFor(target), flick.Time))
                return false;

            if (Math.Abs(lastAimContact[handIndex(side)] - flick.Time) < 0.01 || !input.TryConsumeFlick(side, sequence))
                return false;
            TryClaimAimContact(side, flick.Time);
            if (EitherStick)
                trackingOwners[handIndex(side)] = null;

            // Match lazer's modern note lock result ordering: skipped notes resolve before the
            // selected target. Duration parents remain alive because only their heads are missed.
            missSkippedHeads(headHitObjectFor(target).Side, headHitObjectFor(target).StartTime);
            return true;
        }

        private bool isBlockedByEarlierHead(StickSide side, SticksHitObject target, double flickTime)
        {
            DrawableHitObject latestPrecedingHead = null;

            foreach (DrawableHitObject drawable in HitObjectContainer.AliveObjects)
            {
                SticksHitObject earlierHead = headHitObjectFor(drawable);

                if (earlierHead != null
                    && earlierHead.Side == side
                    && earlierHead.StartTime < target.StartTime
                    && (latestPrecedingHead == null
                        || earlierHead.StartTime >= headHitObjectFor(latestPrecedingHead).StartTime))
                    latestPrecedingHead = drawable;
            }

            return latestPrecedingHead != null
                   && !headIsJudgedFor(latestPrecedingHead)
                   && IsEarlierHeadBlocking(flickTime, target.StartTime, headHitObjectFor(latestPrecedingHead).StartTime);
        }

        /// <summary>
        /// Modern osu!-style note lock: a skipped head blocks a later head only until the
        /// skipped head's own start time. Once that time is reached the later head may be hit,
        /// but the skipped head is immediately missed by <see cref="missSkippedHeads"/>.
        /// </summary>
        public static bool IsEarlierHeadBlocking(double flickTime, double targetStartTime, double earlierStartTime) =>
            earlierStartTime < targetStartTime && flickTime < earlierStartTime;

        private void missSkippedHeads(StickSide side, double targetStartTime)
        {
            var skipped = new List<DrawableHitObject>();

            foreach (DrawableHitObject drawable in HitObjectContainer.AliveObjects)
            {
                SticksHitObject skippedHead = unjudgedHeadHitObjectFor(drawable);

                if (skippedHead != null && skippedHead.Side == side && skippedHead.StartTime < targetStartTime)
                    skipped.Add(drawable);
            }

            // Applying a miss emits results and may update the live-object collection. Iterate a
            // stable snapshot rather than mutating the collection being enumerated.
            foreach (DrawableHitObject drawable in skipped)
            {
                switch (drawable)
                {
                    case DrawableSticksFlick flick:
                        flick.MarkHeadMiss();
                        break;

                    case DrawableSticksSlider slider:
                        slider.MarkHeadMiss();
                        break;

                    case DrawableSticksHold hold:
                        hold.MarkHeadMiss();
                        break;
                }
            }
        }

        /// <summary>
        /// Claims a flick for duration-object tracking only when it is not a valid hit for a note head.
        /// </summary>
        public bool TryConsumeTrackingFlick(StickSide side, long sequence)
        {
            SticksInputTracker.FlickEvent flick = input.LastFlickFor(side);

            if (flick.Sequence != sequence || findPreferredHeadTarget(side, flick) != null)
                return false;

            return input.TryConsumeFlick(side, sequence);
        }

        private DrawableHitObject findPreferredHeadTarget(StickSide side, SticksInputTracker.FlickEvent flick)
        {
            DrawableHitObject bestDrawable = null;
            FlickTarget bestTarget = default;

            foreach (DrawableHitObject drawable in HitObjectContainer.AliveObjects)
            {
                if (!tryGetFlickTarget(drawable, side, flick, out FlickTarget target))
                    continue;

                if (bestDrawable == null || IsBetterFlickTarget(target, bestTarget, flick.Time, flick.Angle))
                {
                    bestDrawable = drawable;
                    bestTarget = target;
                }
            }

            return bestDrawable;
        }

        private bool tryGetFlickTarget(DrawableHitObject drawable, StickSide side, SticksInputTracker.FlickEvent flickEvent, out FlickTarget target)
        {
            SticksHitObject hitObject = unjudgedHeadHitObjectFor(drawable);

            if (hitObject == null || !EitherStick && hitObject.Side != side)
            {
                target = default;
                return false;
            }

            float halfAngle = hitObject.LenientHalfAngleAt(hitObject.StartTime);
            target = new FlickTarget(hitObject.StartTime, hitObject.Angle, halfAngle);
            HitResult timingResult = HeadTimingResultFor(hitObject, flickEvent.Time - hitObject.StartTime);
            float angleError = Math.Abs(SticksHitObject.DeltaAngle(flickEvent.Angle, hitObject.Angle));
            return IsEligibleFlickTarget(timingResult, angleError, halfAngle);
        }

        public static HitResult HeadTimingResultFor(SticksHitObject hitObject, double timeOffset)
        {
            SticksHitObject scoredHead = hitObject switch
            {
                SticksSlider slider => slider.NestedHitObjects.OfType<SticksSliderHead>().FirstOrDefault(),
                SticksHold hold => hold.NestedHitObjects.OfType<SticksHoldHead>().FirstOrDefault(),
                _ => hitObject,
            };

            return scoredHead?.HitWindows?.ResultFor(timeOffset) ?? HitResult.Miss;
        }

        public static bool IsEligibleFlickTarget(HitResult timingResult, float angleError, float lenientHalfAngle) =>
            timingResult.IsHit() && angleError <= lenientHalfAngle;

        public static bool IsBetterFlickTarget(FlickTarget candidate, FlickTarget current, double flickTime, float flickAngle)
        {
            if (candidate.StartTime != current.StartTime)
                return candidate.StartTime < current.StartTime;

            float candidateAngleError = Math.Abs(SticksHitObject.DeltaAngle(flickAngle, candidate.Angle));
            float currentAngleError = Math.Abs(SticksHitObject.DeltaAngle(flickAngle, current.Angle));

            if (candidateAngleError != currentAngleError)
                return candidateAngleError < currentAngleError;

            return Math.Abs(flickTime - candidate.StartTime) < Math.Abs(flickTime - current.StartTime);
        }

        public readonly record struct FlickTarget(double StartTime, float Angle, float LenientHalfAngle);

        /// <summary>
        /// Maps an object's hit time to the shared center-out judgement circle.
        /// </summary>
        internal static float CenterOutProgressAt(double time, double hitTime, double approachDuration) =>
            (float)Math.Clamp((time - (hitTime - approachDuration)) / Math.Max(1, approachDuration), 0, 1);

        /// <summary>
        /// Projects linear approach progress through a tunnel whose far end is <paramref name="depth"/> times farther
        /// away than the hit ring. Objects travel straight from the far end to the ring, so they creep out of the
        /// centre and rush in at the end, as in WACCA. Progress 0 and 1 are unchanged.
        /// </summary>
        internal static float PerspectiveProgress(float progress, float depth) =>
            depth <= 1 ? progress : progress / (depth - (depth - 1) * progress);

        /// <summary>
        /// Whether a cursor this far out is shown, when cursors within <paramref name="hideRadius"/> of the center are
        /// hidden. Both are fractions of the way to the hit ring.
        /// </summary>
        internal static bool CenterOutCursorVisible(float mappedMagnitude, bool wasVisible, float hideRadius) =>
            mappedMagnitude > (wasVisible ? hideRadius - Math.Min(cursor_hide_margin, hideRadius / 4) : hideRadius);

        public static float RadiusFor(StickSide side) => side == StickSide.Left ? OUTER_RADIUS : INNER_RADIUS;

        public static Vector2 PointAt(float angle, float radius)
        {
            float radians = angle * MathF.PI / 180;
            return new Vector2(SIZE / 2 + MathF.Cos(radians) * radius, SIZE / 2 + MathF.Sin(radians) * radius);
        }

        protected override HitObjectContainer CreateHitObjectContainer() => new SticksHitObjectContainer();

        protected override GameplayCursorContainer CreateCursor() => new SticksCursorContainer();

        protected override bool OnJoystickAxisMove(JoystickAxisMoveEvent e)
        {
            switch (e.Axis.Source)
            {
                case JoystickAxisSource.GamePadLeftStickX:
                    leftX = e.Axis.Value;
                    break;

                case JoystickAxisSource.GamePadLeftStickY:
                    leftY = e.Axis.Value;
                    break;

                case JoystickAxisSource.GamePadRightStickX:
                    rightX = e.Axis.Value;
                    break;

                case JoystickAxisSource.GamePadRightStickY:
                    rightY = e.Axis.Value;
                    break;

                case JoystickAxisSource.GamePadLeftTrigger:
                    leftTrigger = e.Axis.Value;
                    break;

                case JoystickAxisSource.GamePadRightTrigger:
                    rightTrigger = e.Axis.Value;
                    break;

                default:
                    return base.OnJoystickAxisMove(e);
            }

            return true;
        }

        protected override bool OnJoystickPress(JoystickPressEvent e)
        {
            switch (e.Button)
            {
                case JoystickButton.GamePadStart:
                    // Lazer handles global bindings first. Only pause on an unhandled press,
                    // without sending a second toggle that could immediately resume the game.
                    return player?.Pause() == true;

                case JoystickButton.GamePadLeftStick:
                    leftStickPressed = true;
                    return true;

                case JoystickButton.GamePadRightStick:
                    rightStickPressed = true;
                    return true;

                case JoystickButton.GamePadLeftShoulder:
                    leftShoulderPressed = true;
                    return true;

                case JoystickButton.GamePadRightShoulder:
                    rightShoulderPressed = true;
                    return true;

                default:
                    return base.OnJoystickPress(e);
            }
        }

        protected override void OnJoystickRelease(JoystickReleaseEvent e)
        {
            switch (e.Button)
            {
                case JoystickButton.GamePadLeftStick:
                    leftStickPressed = false;
                    return;

                case JoystickButton.GamePadRightStick:
                    rightStickPressed = false;
                    return;

                case JoystickButton.GamePadLeftShoulder:
                    leftShoulderPressed = false;
                    return;

                case JoystickButton.GamePadRightShoulder:
                    rightShoulderPressed = false;
                    return;

                default:
                    base.OnJoystickRelease(e);
                    break;
            }
        }

        protected override void Update()
        {
            base.Update();

            input.ActivationThreshold = FlickActivationThreshold;
            bool resetLights = Time.Current < previousContactFrame || showingReplayInput != replayInputProvider.Active;
            showingReplayInput = replayInputProvider.Active;
            bool suppressLights = StrumMode || IsPausedEditorPreview || drawableRuleset?.IsPaused.Value == true;
            if (resetLights || suppressLights)
            {
                leftRimLight.Clear();
                rightRimLight.Clear();
            }

            if (Time.Current < previousContactFrame || IsPausedEditorPreview)
            {
                lastAimContact[0] = lastAimContact[1] = double.NegativeInfinity;
                lastSliderTickContact[0] = lastSliderTickContact[1] = double.NegativeInfinity;
                Array.Clear(trackingOwners);
            }
            previousContactFrame = Time.Current;

            if (IsPausedEditorPreview)
            {
                // Scrubbing a paused compose view is not a controller gesture. Replay positions
                // may jump straight to a held note, or change when the chart is edited; feeding
                // those jumps into the tracker can hit only one member of a simultaneous pair.
                input.Update(StickSide.Left, Vector2.Zero, Time.Current);
                input.Update(StickSide.Right, Vector2.Zero, Time.Current);
                leftClickInput.Update(false, false, false, StrumMode);
                rightClickInput.Update(false, false, false, StrumMode);
                leftTriggerButton.Update(false);
                rightTriggerButton.Update(false);
                leftShoulderButton.Update(false);
                rightShoulderButton.Update(false);
                leftCursor.Alpha = rightCursor.Alpha = 0;
                leftRelaxDirectionLine.Alpha = rightRelaxDirectionLine.Alpha = 0;
                leftCursorAwayFromCenter = rightCursorAwayFromCenter = false;
                updateTrails(false, false);
                return;
            }

            // Only the controller is converted. A replay already holds stick units.
            Vector2 left = PhysicalStickVector(StickSide.Left);
            Vector2 right = PhysicalStickVector(StickSide.Right);
            bool leftTriggerPressed = TriggerPressed(StickSide.Left);
            bool rightTriggerPressed = TriggerPressed(StickSide.Right);
            bool leftShoulder = ShoulderPressed(StickSide.Left);
            bool rightShoulder = ShoulderPressed(StickSide.Right);
            bool leftStickButton = StickPressed(StickSide.Left);
            bool rightStickButton = StickPressed(StickSide.Right);

            if (replayInputProvider.Active)
                (left, right, leftTriggerPressed, rightTriggerPressed, leftShoulder, rightShoulder, leftStickButton, rightStickButton) = replayInputProvider.SnapshotWithAllButtons();

            Vector2 displayedLeft = MapStickDistance(left, PhysicalStickDistanceAtGameEdge);
            Vector2 displayedRight = MapStickDistance(right, PhysicalStickDistanceAtGameEdge);

            if (RelaxMode)
                updateRelaxInput(left, right);
            else
            {
                // Replay positions are deliberately kept separate from the physical axis fields.
                // In editor test play autoplay can be detached at runtime; physical input must take
                // over immediately rather than inheriting the replay's final held position.
                input.Update(StickSide.Left, left, MapStickDistance(left, PhysicalStickDistanceAtGameEdge), Time.Current);
                input.Update(StickSide.Right, right, MapStickDistance(right, PhysicalStickDistanceAtGameEdge), Time.Current);

                if (StrumMode)
                {
                    if (leftTriggerButton.Update(leftTriggerPressed))
                        input.TriggerStrum(StickSide.Left, Time.Current);
                    if (rightTriggerButton.Update(rightTriggerPressed))
                        input.TriggerStrum(StickSide.Right, Time.Current);
                    if (leftShoulderButton.Update(leftShoulder))
                        input.TriggerStrum(StickSide.Left, Time.Current);
                    if (rightShoulderButton.Update(rightShoulder))
                        input.TriggerStrum(StickSide.Right, Time.Current);
                }
            }

            // Sample independently of stick motion, recharge and duration tracking.
            bool leftClick = leftClickInput.Update(leftShoulder, leftTriggerPressed, leftStickButton, StrumMode);
            bool rightClick = rightClickInput.Update(rightShoulder, rightTriggerPressed, rightStickButton, StrumMode);
            if (!suppressLights)
            {
                // Follow the buttons themselves, even between notes or with Ambidextrous.
                bool both = leftClickInput.Pressed && rightClickInput.Pressed;
                leftRimLight.SetInput(Time.Current, leftClickInput.Pressed, leftClick && !resetLights, both ? overlapColour : leftColour);
                rightRimLight.SetInput(Time.Current, rightClickInput.Pressed, rightClick && !resetLights, both ? overlapColour : rightColour);
            }

            if (!RelaxMode)
            {
                if (leftClick) hitClick(StickSide.Left, Time.Current);
                if (rightClick) hitClick(StickSide.Right, Time.Current);
            }

            reportPhysicalStickInput(left, right, leftTriggerPressed, rightTriggerPressed, leftShoulder, rightShoulder, leftStickButton, rightStickButton);
            bool leftCursorVisible = updateCursor(
                leftCursor,
                displayedLeft,
                ref leftCursorAwayFromCenter);
            bool rightCursorVisible = updateCursor(
                rightCursor,
                displayedRight,
                ref rightCursorAwayFromCenter);
            updateTrails(leftCursorVisible, rightCursorVisible);
        }

        private void updateRelaxInput(Vector2 left, Vector2 right)
        {
            Vector2 previousLeftDirection = relaxedLeftDirection;
            Vector2 previousRightDirection = relaxedRightDirection;

            relaxedLeftDirection = RememberRelaxDirection(relaxedLeftDirection, left, RechargeThreshold);
            relaxedRightDirection = RememberRelaxDirection(relaxedRightDirection, right, RechargeThreshold);

            if (relaxedLeftDirection != previousLeftDirection || relaxedRightDirection != previousRightDirection)
                updateRelaxDirectionLines();

            input.UpdateRelaxDirection(StickSide.Left, relaxedLeftDirection);
            input.UpdateRelaxDirection(StickSide.Right, relaxedRightDirection);

            tryTriggerRelaxGesture(StickSide.Left, relaxedLeftDirection);
            tryTriggerRelaxGesture(StickSide.Right, relaxedRightDirection);
        }

        internal static Vector2 RememberRelaxDirection(Vector2 previous, Vector2 current, float minimumMagnitude) =>
            current.Length > minimumMagnitude ? current.Normalized() : previous;

        private void updateRelaxDirectionLines()
        {
            updateRelaxDirectionLine(leftRelaxDirectionLine, relaxedLeftDirection, StickSide.Left);
            updateRelaxDirectionLine(rightRelaxDirectionLine, relaxedRightDirection, StickSide.Right);
        }

        private static void updateRelaxDirectionLine(SmoothPath line, Vector2 direction, StickSide side)
        {
            if (direction.LengthSquared == 0)
            {
                line.Alpha = 0;
                return;
            }

            Vector2 centre = new Vector2(SIZE / 2);
            line.Vertices = new[]
            {
                centre,
                RelaxDirectionEndpoint(direction, side),
            };
            line.Alpha = 0.85f;
        }

        internal static Vector2 RelaxDirectionEndpoint(Vector2 direction, StickSide side) =>
            new Vector2(SIZE / 2) + direction * (RadiusFor(side) * RELAX_DIRECTION_LENGTH_FRACTION);

        private void tryTriggerRelaxGesture(StickSide side, Vector2 direction)
        {
            if (direction.LengthSquared == 0)
                return;

            double time = Time.Current;
            float angle = SticksHitObject.NormaliseAngle(MathF.Atan2(direction.Y, direction.X) * 180 / MathF.PI);
            var candidate = new SticksInputTracker.FlickEvent(0, time, angle);
            DrawableHitObject headTarget = findPreferredHeadTarget(side, candidate);

            if (headTarget != null)
            {
                if (time >= headHitObjectFor(headTarget).StartTime)
                    input.TriggerRelaxFlick(side, time);

                return;
            }

            // A missed duration head must not lock Relax out of the normal partial-credit path.
            // Generate a new tracking gesture once the remembered direction reaches the active
            // path, while leaving all tick and tail checks to the ordinary drawable logic.
            if (hasEligibleRelaxTrackingTarget(side, time, angle))
                input.TriggerRelaxFlick(side, time);
        }

        private bool hasEligibleRelaxTrackingTarget(StickSide side, double time, float angle)
        {
            foreach (DrawableHitObject drawable in HitObjectContainer.AliveObjects)
            {
                SticksHitObject hitObject;
                float targetAngle;
                bool headCanNoLongerBeHit;

                switch (drawable)
                {
                    case DrawableSticksSlider slider when !slider.TrackingAuthorised
                                                                && time >= slider.HitObject.StartTime
                                                                && time <= slider.HitObject.EndTime:
                        hitObject = slider.HitObject;
                        targetAngle = slider.HitObject.AngleAt(time);
                        headCanNoLongerBeHit = slider.HeadJudged
                                               || !HeadTimingResultFor(hitObject, time - hitObject.StartTime).IsHit();
                        break;

                    case DrawableSticksHold hold when !hold.TrackingAuthorised
                                                            && time >= hold.HitObject.StartTime
                                                            && time <= hold.HitObject.EndTime:
                        hitObject = hold.HitObject;
                        targetAngle = hold.HitObject.Angle;
                        headCanNoLongerBeHit = hold.HeadJudged
                                               || !HeadTimingResultFor(hitObject, time - hitObject.StartTime).IsHit();
                        break;

                    default:
                        continue;
                }

                if ((EitherStick || hitObject.Side == side)
                    && headCanNoLongerBeHit
                    && Math.Abs(SticksHitObject.DeltaAngle(angle, targetAngle)) <= hitObject.LenientHalfAngleAt(time))
                    return true;
            }

            return false;
        }

        private void reportPhysicalStickInput(Vector2 left, Vector2 right,
                                              bool leftTriggerPressed, bool rightTriggerPressed,
                                              bool leftShoulder, bool rightShoulder, bool leftStickButton, bool rightStickButton)
        {
            if (left == lastReportedPhysicalLeft
                && right == lastReportedPhysicalRight
                && leftTriggerPressed == lastReportedLeftTrigger
                && rightTriggerPressed == lastReportedRightTrigger
                && leftShoulder == lastReportedLeftShoulder
                && rightShoulder == lastReportedRightShoulder
                && leftStickButton == lastReportedLeftStickPressed
                && rightStickButton == lastReportedRightStickPressed)
                return;

            bool important = RelaxMode
                             || leftTriggerPressed != lastReportedLeftTrigger
                             || rightTriggerPressed != lastReportedRightTrigger
                             || leftShoulder != lastReportedLeftShoulder
                             || rightShoulder != lastReportedRightShoulder
                             || leftStickButton != lastReportedLeftStickPressed
                             || rightStickButton != lastReportedRightStickPressed
                             || crossesGestureBoundary(lastReportedPhysicalLeft, left)
                             || crossesGestureBoundary(lastReportedPhysicalRight, right);
            lastReportedPhysicalLeft = left;
            lastReportedPhysicalRight = right;
            lastReportedLeftTrigger = leftTriggerPressed;
            lastReportedRightTrigger = rightTriggerPressed;
            lastReportedLeftShoulder = leftShoulder;
            lastReportedRightShoulder = rightShoulder;
            lastReportedLeftStickPressed = leftStickButton;
            lastReportedRightStickPressed = rightStickButton;

            // Joystick X and Y arrive as separate framework events. Publishing here, after the
            // input event batch has completed, prevents recording a new X with the previous Y.
            PhysicalStickInputChanged?.Invoke(important);
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // Resolve the pair after both hands have judged this frame. Otherwise the
            // surviving click can flash the wrong colour depending on insertion order.
            foreach (var drawable in HitObjectContainer.AliveEntries.Values)
            {
                if (drawable is DrawableSticksClick click)
                    updateClickHalo(click);
            }
        }

        private void updateClickHalo(DrawableSticksClick click)
        {
            var note = click.HitObject;
            var halo = click.Halo;
            // Resolve both hands before clipping. A single arc can become a full
            // circle even when the second click comes after the heads in draw order.
            bool paired = false;
            bool sharedTail = false;
            bool preview = IsPausedEditorPreview && Time.Current <= note.StartTime;
            foreach (var drawable in HitObjectContainer.AliveEntries.Values)
            {
                if (drawable is not DrawableSticksClick other || other.HitObject.Side == note.Side
                    || Math.Abs(other.HitObject.StartTime - note.StartTime) >= 0.01 || (other.Judged && !preview))
                    continue;

                paired = true;
                sharedTail |= note is SticksClickHold hold && other.HitObject is SticksClickHold partner
                    && Math.Abs(hold.EndTime - partner.EndTime) < 0.01;
            }

            StickSide? emphasis = paired ? null : note.Side;
            if (click.Judged && !preview)
            {
                // A simultaneous hit should fade as one double, even when
                // neither click is waiting for input anymore.
                emphasis = halo.Ring.Emphasis;
                if (paired)
                    halo.Hide();
            }
            else
                halo.Alpha = paired && note.Side == StickSide.Right ? 0 : 1;

            float radius = ApproachRadiusAt(Time.Current, note.StartTime, note.ApproachDuration);
            halo.SetGeometry(radius, ClickNoteStyle, ClickColourFor(emphasis), emphasis, ClearClickOverlaps);
            if (note is SticksClickHold sustain)
            {
                // A simultaneous tap or a shorter hold shares only the start ring.
                // Keep distinct tails on their own hands, even behind a shared press.
                float tailRadius = ApproachRadiusAt(Time.Current, sustain.EndTime, note.ApproachDuration);
                bool hideHead = paired && note.Side == StickSide.Right;
                if (!click.Judged || preview)
                    halo.Alpha = sharedTail && hideHead ? 0 : 1;
                StickSide? tailSide = sharedTail ? null : note.Side;
                halo.SetSustain(tailRadius, ClickColourFor(tailSide), tailSide,
                    !hideHead, !IsPausedEditorPreview && click.HeadJudged && !click.Holding, ClickHoldDisplay);
            }

            PresentClick(halo, note);
        }

        internal void PresentClick(SticksClickHalo halo, SticksClick note)
        {
            halo.AttachToPlayfield(this, note is SticksClickHold);
            float outer = halo.Ring.Radius;
            float inner = note is SticksClickHold ? halo.Sustain.TailRadius : outer;
            foreach (var drawable in HitObjectContainer.AliveEntries.Values)
            {
                bool simultaneous = Math.Abs(drawable.HitObject.StartTime - note.StartTime) < 0.01;
                if ((!simultaneous && !ClearClickOverlaps) || noteOverlapLayer.DisplayedHeadOf(drawable, Time.Current) is not { } head)
                    continue;

                var (angle, span) = noteOverlapLayer.HeadGeometry(head, Time.Current);
                if (simultaneous)
                    halo.Ring.ExcludeHead(angle, span);
                if (ClearClickOverlaps)
                    halo.Ring.Clearance.Add(ApproachRadiusAt(Time.Current, head.StartTime, head.ApproachDuration), angle, span, inner, outer);
            }
        }

        internal bool IsClickPressed(StickSide side) => (side == StickSide.Left ? leftClickInput : rightClickInput).Pressed;

        private void hitClick(StickSide side, double time)
        {
            DrawableSticksClick target = null;
            double bestOffset = double.PositiveInfinity;
            foreach (DrawableHitObject drawable in ((SticksHitObjectContainer)HitObjectContainer).VisibleObjects)
            {
                if (drawable is not DrawableSticksClick click || click.HeadJudged || click.HasPendingResult || !EitherStick && click.HitObject.Side != side)
                    continue;
                double offset = System.Math.Abs(time - click.HitObject.StartTime);
                if (offset < bestOffset && click.HitObject.HitWindows?.ResultFor(time - click.HitObject.StartTime).IsHit() == true)
                {
                    target = click;
                    bestOffset = offset;
                }
            }
            // One edge may hit only one note, even when their timing windows overlap.
            target?.TryHit(time, side);
        }

        // Triggers arrive untouched as well. This is the same point on the pull as before, when
        // osu!'s default deadzone removed the first tenth and the press was half of what remained.
        private static bool isTriggerPressed(float value) => value >= 0.55f;

        private bool crossesGestureBoundary(Vector2 previous, Vector2 current)
        {
            bool returnedToNeutral = previous.Length > RechargeThreshold
                                     && current.Length <= RechargeThreshold;
            bool crossedFlickThreshold = MapStickDistance(previous, PhysicalStickDistanceAtGameEdge).Length < FlickActivationThreshold
                                         && MapStickDistance(current, PhysicalStickDistanceAtGameEdge).Length >= FlickActivationThreshold;
            return returnedToNeutral || crossedFlickThreshold;
        }

        private bool updateCursor(CircularContainer drawable, Vector2 value, ref bool awayFromCenter)
        {
            float magnitude = Math.Clamp(value.Length, 0, 1);
            bool hiding = CursorHideRadius > 0;
            awayFromCenter = CenterOutCursorVisible(magnitude, awayFromCenter, CursorHideRadius);
            bool visible = !hiding || awayFromCenter;
            drawable.Position = new Vector2(SIZE / 2) + value * GUIDE_RADIUS;
            drawable.Alpha = hiding ? (visible ? 1 : 0) : 0.35f + magnitude * 0.65f;
            return visible;
        }

        private void updateTrails(bool leftCursorVisible, bool rightCursorVisible)
        {
            updateTrail(leftTrail, leftCursor, ShowCursorTrails && leftCursorVisible, ref leftTrailWasVisible);
            updateTrail(rightTrail, rightCursor, ShowCursorTrails && rightCursorVisible, ref rightTrailWasVisible);
        }

        private static void updateTrail(SticksCursorTrail trail, Drawable cursorDrawable, bool visible, ref bool wasVisible)
        {
            if (!visible)
            {
                trail.Alpha = 0;

                if (wasVisible)
                {
                    trail.Reset();
                    wasVisible = false;
                }

                return;
            }

            if (!wasVisible)
            {
                trail.Reset();
                wasVisible = true;
            }

            trail.Alpha = 0.65f;
            trail.AddPosition(cursorDrawable.ScreenSpaceDrawQuad.Centre);
        }

        private static CircularContainer ring(float radius, Color4 colour) => new CircularContainer
        {
            Anchor = Anchor.TopLeft,
            Origin = Anchor.Centre,
            Position = new Vector2(SIZE / 2),
            // BorderThickness grows inward; radius denotes the visible stroke's midpoint.
            Size = new Vector2(radius * 2 + guide_ring_thickness),
            Masking = true,
            BorderThickness = guide_ring_thickness,
            BorderColour = colour,
            Child = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                AlwaysPresent = true,
            },
        };

        private static SmoothPath relaxDirectionLine(Color4 colour) => new SmoothPath
        {
            AutoSizeAxes = Axes.None,
            Size = new Vector2(SIZE),
            PathRadius = 3.5f,
            Colour = colour,
            Alpha = 0,
            Depth = 10,
        };

        private sealed partial class PlayfieldSkinObserver : SticksSkinReloadableDrawable
        {
            private readonly Action<ISkinSource> changed;

            public PlayfieldSkinObserver(Action<ISkinSource> changed)
            {
                this.changed = changed;
                AlwaysPresent = true;
            }

            protected override void SkinChanged(ISkinSource skin) => changed(skin);
        }

        private static SticksHitObject headHitObjectFor(DrawableHitObject drawable) => drawable switch
        {
            DrawableSticksFlick flick => flick.HitObject,
            DrawableSticksSlider slider => slider.HitObject,
            DrawableSticksHold hold => hold.HitObject,
            _ => null,
        };

        private static SticksHitObject unjudgedHeadHitObjectFor(DrawableHitObject drawable) => drawable switch
        {
            DrawableSticksFlick flick when !flick.Judged => flick.HitObject,
            DrawableSticksSlider slider when !slider.HeadJudged => slider.HitObject,
            DrawableSticksHold hold when !hold.HeadJudged => hold.HitObject,
            _ => null,
        };

        private static bool headIsJudgedFor(DrawableHitObject drawable) => drawable switch
        {
            DrawableSticksFlick flick => flick.Judged,
            DrawableSticksSlider slider => slider.HeadJudged,
            DrawableSticksHold hold => hold.HeadJudged,
            _ => true,
        };

        internal partial class SticksRibbonBuffer : BufferedContainer, ITexturedShaderDrawable
        {
            private readonly ShaderManager shaderManagerOverride;
            private IShader compositeShader = null!;
            private PaletteShader paletteShader;
            private Color4 leftColour = LEFT_COLOUR;
            private Color4 rightColour = RIGHT_COLOUR;
            private Color4 overlapColour = OVERLAP_COLOUR;

            IShader ITexturedShaderDrawable.TextureShader => compositeShader;

            public SticksRibbonBuffer(ShaderManager shaderManager = null)
                : base(cachedFrameBuffer: false)
            {
                shaderManagerOverride = shaderManager;
            }

            public void SetPalette(Color4 left, Color4 right, Color4 overlap)
            {
                leftColour = left;
                rightColour = right;
                overlapColour = overlap;
                paletteShader?.SetPalette(left, right, overlap);
            }

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer, ShaderManager shaders)
            {
                IShader shader = (shaderManagerOverride ?? shaders).Load(VertexShaderDescriptor.TEXTURE_2, "SticksRibbonComposite");
                compositeShader = paletteShader = new PaletteShader(renderer, shader);
                paletteShader.SetPalette(leftColour, rightColour, overlapColour);
            }

            protected override void Dispose(bool isDisposing)
            {
                if (isDisposing)
                    paletteShader?.Dispose();

                base.Dispose(isDisposing);
            }

            private sealed class PaletteShader : IShader
            {
                private readonly IRenderer renderer;
                private readonly IShader shader;
                private IUniformBuffer<PaletteParameters> parameters;
                private readonly object sync = new object();
                private PaletteParameters palette;

                public bool IsLoaded => shader.IsLoaded;

                public bool IsBound => shader.IsBound;

                public PaletteShader(IRenderer renderer, IShader shader)
                {
                    this.renderer = renderer;
                    this.shader = shader;
                }

                public void SetPalette(Color4 left, Color4 right, Color4 overlap)
                {
                    lock (sync)
                    {
                        palette = new PaletteParameters
                        {
                            LeftColour = new Vector4(left.R, left.G, left.B, 1),
                            RightColour = new Vector4(right.R, right.G, right.B, 1),
                            OverlapColour = new Vector4(overlap.R, overlap.G, overlap.B, 1),
                        };
                    }
                }

                public void Bind()
                {
                    // GPU resources may only be created on the draw thread. This wrapper is
                    // constructed during asynchronous loading, while Bind() runs during drawing.
                    parameters ??= renderer.CreateUniformBuffer<PaletteParameters>();

                    lock (sync)
                        parameters.Data = palette;

                    shader.Bind();
                    shader.BindUniformBlock("m_SticksPalette", parameters);
                }

                public void Unbind() => shader.Unbind();

                public void BindUniformBlock(string blockName, IUniformBuffer buffer) => shader.BindUniformBlock(blockName, buffer);

                public void Dispose() => parameters?.Dispose();
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private record struct PaletteParameters
            {
                public UniformVector4 LeftColour;
                public UniformVector4 RightColour;
                public UniformVector4 OverlapColour;
            }
        }
    }
}
