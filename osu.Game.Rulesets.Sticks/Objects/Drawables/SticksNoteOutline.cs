using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Lines;
using osu.Framework.Graphics.UserInterface;
using osu.Game.Rulesets.Sticks.UI;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>Three units of dark backing around the existing five-unit stick strokes.</summary>
    internal partial class SticksNoteOutline : CompositeDrawable
    {
        private const float half_width = 5.5f;
        private readonly CircularProgress arc;
        private readonly SmoothPath leading;
        private readonly SmoothPath trailing;
        private readonly SmoothPath tick;

        public SticksNoteOutline()
        {
            RelativeSizeAxes = Axes.Both;
            Depth = 1;
            var ink = new Color4(3, 6, 17, 255);
            InternalChildren = new Drawable[]
            {
                arc = new CircularProgress
                {
                    Origin = Anchor.Centre,
                    Position = new Vector2(SticksPlayfield.SIZE / 2),
                    RoundedCaps = true,
                    Colour = ink,
                },
                leading = SticksArcMarker.CreateCap(ink, 7, half_width),
                trailing = SticksArcMarker.CreateCap(ink, 7, half_width),
                tick = SticksArcMarker.CreateCap(ink, 7 * 0.65f, half_width),
            };
        }

        public void SetGeometry(float radius, float span, bool showTick)
        {
            Alpha = 1;
            SticksArcMarker.SetCircularArcRange(arc, radius, half_width, -span / 2, span);
            SticksArcMarker.PositionCap(leading, radius, -span / 2);
            SticksArcMarker.PositionCap(trailing, radius, span / 2);
            SticksArcMarker.PositionCap(tick, radius, 0);
            tick.Alpha = showTick ? 1 : 0;
        }
    }
}
