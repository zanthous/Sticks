#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Screens.Edit;
using osu.Game.Screens.Edit.Compose.Components;
using osu.Game.Screens.Edit.Compose.Components.Timeline;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Edit
{
    /// <summary>
    /// Adds Sticks details to the host's timeline without replacing its selection or drag logic.
    /// The host has no ruleset timeline factory; use its public drawable tree and containers.
    /// </summary>
    internal partial class SticksTimelineMarkerAttachment : CompositeComponent
    {
        [Resolved]
        private EditorScreenWithTimeline editorScreen { get; set; } = null!;

        private BlueprintContainer<HitObject>? timeline;
        private float normalHeight;
        private readonly ConditionalWeakTable<TimelineHitObjectBlueprint, Drawable> attached = new();

        protected override void Update()
        {
            base.Update();
            if (timeline?.Parent != null)
                return;

            detach();
            timeline = editorScreen.TimelineArea.ChildrenOfType<BlueprintContainer<HitObject>>().FirstOrDefault();
            if (timeline == null)
                return;

            normalHeight = timeline.Height;
            timeline.OnUpdate += updateTimeline;
        }

        private void detach()
        {
            if (timeline != null)
            {
                timeline.OnUpdate -= updateTimeline;
                timeline.Height = normalHeight;
                timeline = null;
            }
        }

        protected override void Dispose(bool isDisposing)
        {
            detach();
            base.Dispose(isDisposing);
        }

        // Run just after lazer stacks the blueprints. The list is in reverse time order.
        private void updateTimeline(Drawable drawable)
        {
            var container = (BlueprintContainer<HitObject>)drawable;
            var blueprints = container.SelectionBlueprints;
            bool hoveringHold = false;
            double lastHoldEnd = double.NegativeInfinity;
            double lastNoteEnd = double.NegativeInfinity;
            for (int i = blueprints.Count - 1; i >= 0;)
            {
                // Shorter objects sort before holds at the same time. Reserve both rows
                // before placing the first note in a chord, regardless of insertion order.
                int first = i;
                double start = blueprints[i].Item.StartTime;
                int selectedHolds = 0;
                bool hasStickNote = false;
                do
                {
                    var current = blueprints[i--];
                    if (current.Item is SticksClickHold hold)
                    {
                        lastHoldEnd = Math.Max(lastHoldEnd, hold.EndTime);
                        if (current.IsSelected)
                            selectedHolds++;
                    }
                    else
                        hasStickNote = true;
                }
                while (i >= 0 && blueprints[i].Item.StartTime == start);

                for (int j = first; j > i; j--)
                {
                    if (blueprints[j] is not TimelineHitObjectBlueprint blueprint || !blueprint.IsLoaded || !blueprint.IsPresent)
                        continue;

                    if (blueprint.Item is SticksClickHold && attach(blueprint) is SticksTimelineClickHold rail)
                    {
                        hoveringHold |= blueprint.IsHovered;
                        rail.SampleGap = hasStickNote ? 20 : selectedHolds > 1 ? 1 : 0;
                        continue;
                    }

                    if (blueprint.Item is SticksSlider)
                        attach(blueprint);

                    // Keep simultaneous stick notes staggered, but out of the two hold rows.
                    if (start <= lastHoldEnd + 1)
                        blueprint.Y = start <= lastNoteEnd + 1 ? 0 : 5;
                    lastNoteEnd = Math.Max(lastNoteEnd, blueprint.Item.GetEndTime());
                }
            }

            // The host only starts body drags inside this centred band. Leave the
            // empty margins available for timeline scrubbing everywhere else.
            container.Height = hoveringHold ? 1 : normalHeight;
        }

        private Drawable? attach(TimelineHitObjectBlueprint blueprint)
        {
            if (attached.TryGetValue(blueprint, out var existing))
                return existing;

            // Native foreground group (combo text, tail handle, repeat marks).
            Container? foreground = blueprint.ChildrenOfType<Container>().FirstOrDefault(container =>
                container.Parent == blueprint && container.Children.Any(drawable => drawable is OsuSpriteText));
            if (foreground == null)
                return null;

            Drawable? decoration;
            if (blueprint.Item is SticksSlider slider)
            {
                decoration = new SticksTimelineTurnMarkers(slider);
                foreground.Add(decoration);
            }
            else
                decoration = SticksTimelineClickHold.TryAttach(blueprint, foreground);

            if (decoration != null)
                attached.Add(blueprint, decoration);
            return decoration;
        }
    }

    internal partial class SticksTimelineTurnMarkers : CompositeDrawable
    {
        private readonly SticksSlider slider;
        private readonly List<Box> markers = new();

        public SticksTimelineTurnMarkers(SticksSlider slider)
        {
            this.slider = slider;
            RelativeSizeAxes = Axes.Both;
            Depth = -1;
        }

        public override bool HandlePositionalInput => false;
        public override bool HandleNonPositionalInput => false;

        protected override void Update()
        {
            base.Update();
            int used = 0;
            double elapsed = 0;
            float lastVisibleX = float.NegativeInfinity;
            bool validDuration = double.IsFinite(slider.Duration) && slider.Duration > 0;

            for (int segment = 0; validDuration && segment < slider.SegmentCount - 1; segment++)
            {
                elapsed += slider.SegmentDurationAt(segment);
                if (!slider.SegmentEndsWithReversal(segment))
                    continue;

                double fraction = elapsed / slider.Duration;
                if (!double.IsFinite(fraction) || fraction <= 0 || fraction >= 1)
                    continue;

                if (used == markers.Count)
                {
                    var marker = new Box
                    {
                        Name = "Slider turn",
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.Centre,
                        RelativePositionAxes = Axes.X,
                        Size = new Vector2(2, 12),
                    };
                    markers.Add(marker);
                    AddInternal(marker);
                }

                Box current = markers[used++];
                current.X = (float)fraction;
                float pixelX = current.X * DrawWidth;
                // Don't turn densely packed points into a solid stripe or cover the end handles.
                bool visible = pixelX >= 4 && DrawWidth - pixelX >= 4 && pixelX - lastVisibleX >= 4;
                current.Alpha = visible ? 0.9f : 0;
                if (visible)
                    lastVisibleX = pixelX;
            }

            for (int i = used; i < markers.Count; i++)
                markers[i].Hide();
        }
    }
}
