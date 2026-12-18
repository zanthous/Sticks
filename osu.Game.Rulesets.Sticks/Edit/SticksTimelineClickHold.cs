#nullable enable

using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Screens.Edit.Compose.Components.Timeline;
using osuTK;
using static osu.Game.Screens.Edit.Compose.Components.Timeline.TimelineHitObjectBlueprint;

namespace osu.Game.Rulesets.Sticks.Edit
{
    /// <summary>Compact, hand-specific tracks in the space above the timeline's 32-unit notes.</summary>
    internal partial class SticksTimelineClickHold : CompositeDrawable
    {
        private const float height = 11;
        private readonly Circle fill;
        private readonly Circle outline;
        private readonly OsuSpriteText label;
        private readonly SamplePointPiece sample;

        // Space on either side of the start time for other selected samples.
        public float SampleGap { get; set; }

        private SticksTimelineClickHold(Circle fill, Circle outline, OsuSpriteText label, SamplePointPiece sample)
        {
            this.fill = fill;
            this.outline = outline;
            this.label = label;
            this.sample = sample;
            RelativeSizeAxes = Axes.Both;
            Padding = new MarginPadding { Horizontal = height / 2 };
            InternalChildren = new Drawable[]
            {
                new Box
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    RelativeSizeAxes = Axes.X,
                    Height = 3,
                },
                new Circle { Anchor = Anchor.CentreLeft, Origin = Anchor.Centre, Size = new Vector2(height) },
                new Circle { Anchor = Anchor.CentreRight, Origin = Anchor.Centre, Size = new Vector2(height) },
            };
        }

        public static SticksTimelineClickHold? TryAttach(TimelineHitObjectBlueprint blueprint, Container foreground)
        {
            var body = blueprint.ChildrenOfType<ExtendableCircle>().FirstOrDefault(c => c.Parent == blueprint && c is not Border);
            var border = blueprint.ChildrenOfType<Border>().FirstOrDefault(c => c.Parent == blueprint);
            var fill = body?.ChildrenOfType<Circle>().FirstOrDefault(c => c.Parent == body);
            var outline = border?.ChildrenOfType<Circle>().FirstOrDefault(c => c.Parent == border);
            var handle = foreground.Children.OfType<DragArea>().FirstOrDefault();
            var label = foreground.Children.OfType<OsuSpriteText>().FirstOrDefault();
            var sample = blueprint.ChildrenOfType<SamplePointPiece>().FirstOrDefault(c => c.Parent == blueprint);

            // Leave the host's original blueprint intact if its structure changes.
            if (fill == null || fill.Children.Count != 1 || outline == null || handle == null || label == null || sample == null)
                return null;

            // The native fill also defines the selection quad and hit test. Keep its full
            // height clickable, with a thin line inside that inherits the side's gradient.
            blueprint.Height = height;
            fill.Anchor = outline.Anchor = Anchor.Centre;
            fill.Origin = outline.Origin = Anchor.Centre;
            fill.RelativeSizeAxes = outline.RelativeSizeAxes = Axes.Y;
            fill.BorderThickness = 0;
            fill.Child.Alpha = 0.22f;
            outline.BorderThickness = 1.5f;
            handle.RelativeSizeAxes = Axes.None;
            handle.Size = new Vector2(15);
            label.Font = OsuFont.Default.With(size: 10, weight: FontWeight.Bold);
            label.Y = 0;
            sample.Anchor = Anchor.CentreLeft;
            sample.RelativePositionAxes = Axes.None;

            var rail = new SticksTimelineClickHold(fill, outline, label, sample);
            fill.Add(rail);
            blueprint.OnUpdate += rail.layout;
            return rail;
        }

        private void layout(Drawable drawable)
        {
            var blueprint = (TimelineHitObjectBlueprint)drawable;
            var hold = (SticksClickHold)blueprint.Item;
            bool left = hold.Side == StickSide.Left;
            // Fit both tracks above a centred 32-unit note in lazer's 80-unit timeline.
            blueprint.Y = -16 - height / 2 - (left ? height + 1 : 0);
            fill.Width = outline.Width = blueprint.DrawWidth + height;
            label.Text = left ? "L" : "R";
            label.Alpha = blueprint.DrawWidth >= height ? 1 : 0;

            // Keep the hitsound control on the bottom row and out of the way until selected.
            sample.Y = 22.5f - blueprint.Y;
            sample.X = SampleGap > 0 ? (left ? -1 : 1) * (sample.DrawWidth / 2 + SampleGap) : 0;
            sample.Alpha = blueprint.IsSelected ? 1 : 0;
        }
    }
}
