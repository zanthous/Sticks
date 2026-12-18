using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Overlays;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.Objects.Drawables;
using osu.Game.Rulesets.Sticks.Skinning;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.UI
{
    /// <summary>A still frame using the actual hold geometry, palette and skin slots.</summary>
    internal partial class SticksClickPreview : SticksSkinReloadableDrawable
    {
        private readonly SticksRulesetConfigManager config;
        private readonly SticksClickPalette clickColours = new SticksClickPalette();
        private readonly SticksClickHalo left = new SticksClickHalo();
        private readonly SticksClickHalo both = new SticksClickHalo();
        private readonly SticksClickHalo right = new SticksClickHalo();
        private readonly OsuSpriteText leftLabel = caption("Left");
        private readonly SticksArcMarker crossing = new SticksArcMarker(StickSide.Left, SticksPlayfield.LEFT_COLOUR, true)
        {
            Angle = 180,
            Span = 34,
            Depth = -1,
            Alpha = 0,
        };
        private Color4? skinLeft, skinRight, skinBoth;
        private (SticksClickNoteStyle, SticksClickHoldDisplay, Color4, Color4, Color4, float, bool, SticksNoteStyle, Color4)? previous;

        public SticksClickPreview(SticksRulesetConfigManager config)
        {
            this.config = config;
            clickColours.Bind(config);
            RelativeSizeAxes = Axes.X;
            Height = 118;
            Padding = SettingsPanel.CONTENT_PADDING;
            InternalChild = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = 8,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = Colour4.Black, Alpha = 0.4f },
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Content = new[] { new Drawable[] { example(left, leftLabel), example(both, caption("Both")), example(right, caption("Right")) } },
                    },
                },
            };
        }

        private static OsuSpriteText caption(string text) => new OsuSpriteText
        {
            Anchor = Anchor.BottomCentre,
            Origin = Anchor.BottomCentre,
            Y = -5,
            Text = text,
            Font = OsuFont.GetFont(size: 15),
        };

        private Container example(SticksClickHalo halo, OsuSpriteText label)
        {
            halo.Anchor = Anchor.Centre;
            halo.Y = -10;
            var example = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                Children = new Drawable[] { halo, label },
            };
            if (halo == left)
            {
                // The gameplay marker starts at the centre of a full playfield.
                // Use the sample's local centre on both axes instead.
                crossing.Anchor = halo.Anchor;
                crossing.Position = halo.Position;
                example.Add(crossing);
            }
            return example;
        }

        protected override void SkinChanged(ISkinSource skin)
        {
            skinLeft = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksLeft"))?.Value;
            skinBoth = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksOverlap"))?.Value;
            skinRight = skin?.GetConfig<SkinCustomColourLookup, Color4>(new SkinCustomColourLookup("SticksRight"))?.Value;
        }

        protected override void Update()
        {
            base.Update();
            var style = config.Get<SticksClickNoteStyle>(SticksRulesetSetting.ClickNoteStyle);
            var display = config.Get<SticksClickHoldDisplay>(SticksRulesetConfigManager.HoldDisplaySetting(style));
            bool useSkin = config.Get<bool>(SticksRulesetSetting.UseSkinColours);
            var stickStyle = config.Get<SticksNoteStyle>(SticksRulesetSetting.StickNoteStyle);
            Color4 leftStick = colour(skinLeft, SticksRulesetSetting.LeftStickColour);
            Color4 l = clickColours.ColourFor(StickSide.Left, leftStick);
            Color4 b = clickColours.ColourFor(null, colour(skinBoth, SticksRulesetSetting.OverlapColour));
            Color4 r = clickColours.ColourFor(StickSide.Right, colour(skinRight, SticksRulesetSetting.RightStickColour));
            float scale = Math.Clamp((ChildSize.X / 3 - 12) / 256, 0.01f, 0.34f);
            bool clearOverlaps = config.Get<bool>(SticksRulesetSetting.ClearClickOverlaps);
            var state = (style, display, l, b, r, scale, clearOverlaps, stickStyle, leftStick);
            if (previous == state) return;
            previous = state;
            update(left, l, StickSide.Left);
            update(both, b, null);
            update(right, r, StickSide.Right);
            bool showFlick = clearOverlaps || stickStyle == SticksNoteStyle.DarkOutline;
            crossing.Alpha = showFlick ? 1 : 0;
            leftLabel.Text = showFlick ? "Left + flick" : "Left";
            if (showFlick)
            {
                float radius = display == SticksClickHoldDisplay.TailOnly
                    ? left.Sustain.TailRadius
                    : (left.Sustain.TailRadius + left.Ring.Radius) / 2;
                crossing.Scale = left.Scale;
                crossing.NoteStyle = stickStyle;
                crossing.SetLane(StickSide.Left, leftStick);
                crossing.SetRadialOffset(radius - SticksPlayfield.RadiusFor(crossing.Side), true);
                left.Ring.Clearance.Add(radius, crossing.Angle, crossing.Span, left.Sustain.TailRadius, left.Ring.Radius);
            }

            Color4 colour(Color4? skinColour, SticksRulesetSetting setting)
            {
                Color4 value = useSkin && skinColour.HasValue ? skinColour.Value : config.Get<Colour4>(setting);
                value.A = 1;
                return value;
            }

            void update(SticksClickHalo halo, Color4 tint, StickSide? side)
            {
                halo.Scale = new Vector2(scale);
                halo.SetGeometry(120, style, tint, side, clearOverlaps);
                halo.SetSustain(56, tint, side, display: display);
            }
        }
    }
}
