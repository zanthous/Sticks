using System;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osu.Game.Rulesets.Sticks.Objects;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.UI
{
    /// <summary>One persistent, input-driven light at either 9 or 3 o'clock.</summary>
    internal partial class SticksRimLight : Drawable
    {
        internal const float RADIUS = SticksPlayfield.GUIDE_RADIUS + 15;
        // Clear the guide's outer edge by one unit, including the straight
        // chords between adjacent samples. The soft fringe fits inside this budget.
        private const float max_inset = RADIUS - (SticksPlayfield.GUIDE_RADIUS + 2);
        private const float glow_radius = 96;
        private const double flash_duration = 135;
        private const double release_duration = 150;

        private IShader shader;
        private Texture texture;
        private double lastPress;
        private double lastRelease;
        private bool held;

        internal float Flash { get; private set; }
        internal StickSide Side { get; }

        public SticksRimLight(StickSide side)
        {
            Side = side;
            Size = new Vector2(SticksPlayfield.SIZE);
            Origin = Anchor.Centre;
            Position = Size / 2;
            Rotation = side == StickSide.Left ? 180 : 0;
            // Behind guide, ribbons, notes and cursors, in front of the dimmed background.
            Depth = 10;
            Clear();
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, ShaderManager shaders)
        {
            texture = renderer.WhitePixel;
            shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
        }

        internal void Clear()
        {
            held = false;
            lastPress = lastRelease = double.NegativeInfinity;
            Alpha = Flash = 0;
        }

        internal void SetInput(double time, bool pressed, bool freshPress, Color4 tint)
        {
            if (pressed)
            {
                // Re-tint on every held frame so the second hand and live skin
                // changes take effect without restarting the first hand's pulse.
                Colour = tint;
                if (freshPress)
                    lastPress = time;
            }
            else if (held)
                lastRelease = time;
            else if (Alpha == 0)
                return;

            held = pressed;
            Alpha = held ? 1 : decay(time - lastRelease, release_duration);
            float flash = decay(time - lastPress, flash_duration);
            if (Flash != flash)
            {
                Flash = flash;
                Invalidate(Invalidation.DrawNode);
            }
        }

        private static float decay(double elapsed, double duration)
        {
            float remaining = (float)Math.Clamp(1 - elapsed / duration, 0, 1);
            return remaining * remaining;
        }

        // Compress only the inward half of the glow. The falloff reaches zero
        // outside the playfield instead of ending at a hard clipping edge.
        internal static Vector2 GlowPoint(float angle)
        {
            var (sin, cos) = MathF.SinCos(angle);
            return new Vector2(RADIUS + cos * (cos < 0 ? max_inset : glow_radius), sin * glow_radius);
        }

        internal static (float InnerEdge, float Inner, float Outer, float OuterEdge) BandRadii(float halfWidth, float flash, float taper, float feather)
        {
            float peak = halfWidth * (1 + 0.4f * flash);
            // Limit the peak before applying the taper so the inner edge stays curved.
            float inward = Math.Min(peak, max_inset - feather) * taper;
            float outward = peak * taper;
            return (RADIUS - inward - feather, RADIUS - Math.Max(0, inward - feather),
                RADIUS + Math.Max(0, outward - feather), RADIUS + outward + feather);
        }

        protected override DrawNode CreateDrawNode() => new RimDrawNode(this);

        private sealed class RimDrawNode : DrawNode
        {
            private new SticksRimLight Source => (SticksRimLight)base.Source;
            private IShader shader;
            private Texture texture;
            private Vector2 centre;
            private float flash;
            private float feather;

            public RimDrawNode(SticksRimLight source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();
                shader = Source.shader;
                texture = Source.texture;
                centre = Source.DrawSize / 2;
                flash = Source.Flash;
                feather = Math.Min(max_inset, DrawInfo.MatrixInverse.ExtractScale().X / 2);
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);
                Color4 tint = DrawColourInfo.Colour.TopLeft.SRGB;
                shader.Bind();
                glow(renderer, tint);

                // Taper all four layers to the same two points.
                const int steps = 40;
                float halfSpan = (42 + 10 * flash) * MathF.PI / 180;
                var previous = sample(-1, halfSpan);
                for (int i = 1; i <= steps; ++i)
                {
                    var next = sample(2f * i / steps - 1, halfSpan);
                    band(renderer, previous, next, 18, tint.Opacity(tint.A * 0.08f));
                    band(renderer, previous, next, 11, tint.Opacity(tint.A * 0.2f));
                    band(renderer, previous, next, 5.5f, tint);
                    band(renderer, previous, next, 1.4f, Color4.White.Opacity(tint.A * 0.68f));
                    previous = next;
                }

                shader.Unbind();
            }

            private Vector2 screen(Vector2 p) => Vector2Extensions.Transform(p, DrawInfo.Matrix);

            private void glow(IRenderer renderer, Color4 tint)
            {
                const int steps = 32;
                Vector2 pivot = screen(centre + new Vector2(RADIUS, 0));
                Vector2 previous = screen(centre + GlowPoint(0));
                var gradient = ColourInfo.GradientHorizontal(tint.Opacity(tint.A * (0.25f + 0.16f * flash)), tint.Opacity(0));
                for (int i = 1; i <= steps; ++i)
                {
                    Vector2 next = screen(centre + GlowPoint(MathF.Tau * i / steps));
                    renderer.DrawQuad(texture, new Quad(pivot, previous, pivot, next), gradient);
                    previous = next;
                }
            }

            private readonly record struct Sample(Vector2 Normal, float Taper);

            private static Sample sample(float t, float halfSpan)
            {
                var (sin, cos) = MathF.SinCos(t * halfSpan);
                return new Sample(new Vector2(cos, sin), Math.Max(0, MathF.Cos(t * MathF.PI / 2)));
            }

            private void band(IRenderer renderer, Sample a, Sample b, float halfWidth, Color4 colour)
            {
                // A one-pixel transition at each edge also softens the narrow tips.
                var radiiA = BandRadii(halfWidth, flash, a.Taper, feather);
                var radiiB = BandRadii(halfWidth, flash, b.Taper, feather);
                Vector2 ai = screen(centre + a.Normal * radiiA.Inner), ao = screen(centre + a.Normal * radiiA.Outer);
                Vector2 bi = screen(centre + b.Normal * radiiB.Inner), bo = screen(centre + b.Normal * radiiB.Outer);
                var fade = ColourInfo.GradientHorizontal(colour, colour.Opacity(0));
                renderer.DrawQuad(texture, new Quad(ai, ao, bi, bo), ColourInfo.SingleColour(colour));
                renderer.DrawQuad(texture, new Quad(ai, screen(centre + a.Normal * radiiA.InnerEdge), bi, screen(centre + b.Normal * radiiB.InnerEdge)), fade);
                renderer.DrawQuad(texture, new Quad(ao, screen(centre + a.Normal * radiiA.OuterEdge), bo, screen(centre + b.Normal * radiiB.OuterEdge)), fade);
            }
        }
    }
}
