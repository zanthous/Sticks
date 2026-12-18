using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.UI;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>The press stops on the guide while the hollow tail approaches at the same speed.</summary>
    internal partial class SticksClickSustain : Drawable
    {
        private IShader shader;
        private Texture pixel;
        internal readonly SticksClickClearance Clearance;
        internal float HeadRadius { get; private set; }
        internal float TailRadius { get; private set; }
        internal StickSide? Emphasis { get; private set; }
        internal SticksClickNoteStyle Style { get; private set; }
        internal SticksClickHoldDisplay Display { get; private set; }
        internal Texture BodyTexture { get; private set; }
        internal Texture TailTexture { get; private set; }

        public SticksClickSustain(SticksClickClearance clearance)
        {
            Clearance = clearance;
            Anchor = Origin = Anchor.Centre;
            Depth = 1;
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, ShaderManager shaders)
        {
            shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
            pixel = renderer.WhitePixel;
        }

        internal void SetTextures(Texture body, Texture tail)
        {
            BodyTexture = body;
            TailTexture = tail;
            Invalidate(Invalidation.DrawNode);
        }

        internal void SetGeometry(float head, float tail, SticksClickNoteStyle style, StickSide? side, Color4 colour,
                                  SticksClickHoldDisplay display)
        {
            HeadRadius = head;
            TailRadius = Math.Clamp(tail, 0, head);
            Style = style;
            Display = display;
            Emphasis = side;
            Colour = colour;
            Size = new Vector2(2 * (head + 8));
            Invalidate(Invalidation.DrawNode);
        }

        // Half-spans in degrees. A double open arc is one annulus with no seams or end rails.
        internal static (float Inner, float Outer) Spans(SticksClickNoteStyle style, StickSide? side) => style switch
        {
            SticksClickNoteStyle.WeightedHalo => (36, 57),
            SticksClickNoteStyle.OpenArc when side.HasValue => (90, 90),
            _ => (180, 180),
        };

        protected override DrawNode CreateDrawNode() => new SustainDrawNode(this);

        private sealed class SustainDrawNode : DrawNode
        {
            private new SticksClickSustain Source => (SticksClickSustain)base.Source;
            private Texture pixel;
            private IShader shader;
            private Texture bodyTexture, tailTexture;
            private bool showBody, drawDefaultTail;
            private float inner, outer, feather;
            private Vector2 centre;
            private StickSide? side;
            private SticksClickNoteStyle style;
            private Color4 colour;
            private readonly SticksClickClearance clearance = new SticksClickClearance();

            public SustainDrawNode(SticksClickSustain source) : base(source) { }

            public override void ApplyState()
            {
                base.ApplyState();
                clearance.CopyFrom(Source.Clearance);
                pixel = Source.pixel;
                shader = Source.shader;
                showBody = Source.Display != SticksClickHoldDisplay.TailOnly;
                bodyTexture = Source.BodyTexture;
                tailTexture = Source.Display == SticksClickHoldDisplay.BodyOnly ? null : Source.TailTexture;
                drawDefaultTail = Source.Display != SticksClickHoldDisplay.BodyOnly && tailTexture == null;
                inner = Source.TailRadius;
                outer = Source.HeadRadius;
                side = Source.Emphasis;
                style = Source.Style;
                centre = Source.DrawSize / 2;
                feather = DrawInfo.MatrixInverse.ExtractScale().X * 0.5f;
                colour = DrawColourInfo.Colour.TopLeft.SRGB;
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);
                if (outer < 2 || outer - inner < 0.1f) return;

                shader.Bind();
                if (showBody || drawDefaultTail)
                {
                    if (style == SticksClickNoteStyle.DottedArc)
                        drawBeads(renderer);
                    else
                    {
                        var (lo, hi) = Spans(style, side);
                        drawFan(renderer, side == StickSide.Left ? 180 : 0, lo, hi);
                        if (side == null && style == SticksClickNoteStyle.WeightedHalo)
                            drawFan(renderer, 180, lo, hi);
                    }
                }
                if (tailTexture != null && inner >= 2)
                {
                    float r = inner * (SticksClickHalo.SKIN_DIAMETER / 2 / SticksPlayfield.GUIDE_RADIUS);
                    renderer.DrawQuad(tailTexture, new Quad(transform(new Vector2(-r, -r)), transform(new Vector2(r, -r)),
                        transform(new Vector2(-r, r)), transform(new Vector2(r, r))), tint(Math.Min(1, inner / 32)));
                }
                shader.Unbind();
            }

            private static Vector2 direction(float angle)
            {
                var (sin, cos) = MathF.SinCos(angle * (MathF.PI / 180));
                return new Vector2(cos, sin);
            }

            private Color4 tint(float alpha)
            {
                var result = colour;
                result.A *= alpha;
                return result;
            }

            private Vector2 transform(Vector2 p) => Vector2Extensions.Transform(centre + p, DrawInfo.Matrix);

            private Vector2 screen(Vector2 p)
            {
                // Keep rails and small-radius tail outlines inside the same half as the press.
                p.X = SticksWeightedRing.ConstrainX(p.X, style, side);
                return transform(p);
            }

            private void strip(IRenderer renderer, Vector2 a, Vector2 b, Vector2 c, Vector2 d, ColourInfo gradient) =>
                renderer.DrawQuad(pixel, new Quad(screen(a), screen(b), screen(c), screen(d)), gradient);

            private float visibility => Math.Min(1, Math.Min(outer / 18, (outer - inner) / 9));

            // A long strip can cross a note even when all four corners miss it. Subdivide
            // only those strips, preserving the gradient and the UVs of skinned bodies.
            private void beam(IRenderer renderer, Vector2 a, Vector2 b, Vector2 c, Vector2 d, float startAlpha, float endAlpha,
                              Texture texture = null, float u = 0, float width = 1)
            {
                int steps = 1;
                if (clearance.HasHeads && clearance.Crosses((a + b) / 2, (c + d) / 2, Math.Max((a - b).Length, (c - d).Length) / 2))
                    steps = Math.Max(2, (int)MathF.Ceiling(Math.Max((c - a).Length, (d - b).Length) / 6));

                if (steps == 1)
                {
                    var gradient = ColourInfo.GradientVertical(tint(startAlpha), tint(endAlpha));
                    if (texture == null)
                        strip(renderer, a, b, c, d, gradient);
                    else
                        renderer.DrawQuad(texture, new Quad(screen(a), screen(b), screen(c), screen(d)), gradient,
                            textureCoords: new RectangleF(u, 0, width, 1));
                    return;
                }

                Vector2 left = a, right = b;
                Color4 topLeft = tint(startAlpha * clearance.OpacityAt(left));
                Color4 topRight = tint(startAlpha * clearance.OpacityAt(right));
                for (int i = 1; i <= steps; i++)
                {
                    float t = (float)i / steps;
                    Vector2 nextLeft = a + (c - a) * t, nextRight = b + (d - b) * t;
                    float alpha = startAlpha + (endAlpha - startAlpha) * t;
                    var bottomLeft = tint(alpha * clearance.OpacityAt(nextLeft));
                    var bottomRight = tint(alpha * clearance.OpacityAt(nextRight));
                    var gradient = new ColourInfo { TopLeft = topLeft, TopRight = topRight, BottomLeft = bottomLeft, BottomRight = bottomRight };
                    if (texture == null)
                        strip(renderer, left, right, nextLeft, nextRight, gradient);
                    else
                        renderer.DrawQuad(texture, new Quad(screen(left), screen(right), screen(nextLeft), screen(nextRight)), gradient,
                            textureCoords: new RectangleF(u, (float)(i - 1) / steps, width, 1f / steps));
                    left = nextLeft;
                    right = nextRight;
                    topLeft = bottomLeft;
                    topRight = bottomRight;
                }
            }

            private void drawFan(IRenderer renderer, float mid, float lo, float hi)
            {
                bool weighted = style == SticksClickNoteStyle.WeightedHalo;
                bool original = style == SticksClickNoteStyle.OriginalHalo;
                float strength = original ? 0.22f : weighted ? 0.40f : 0.30f;
                float alpha = visibility * strength;
                int steps = (int)MathF.Ceiling(hi * 2 / 3);
                Vector2 a = inner * direction(mid - lo), b = outer * direction(mid - hi);
                for (int i = 1; showBody && i <= steps; i++)
                {
                    float t = 2f * i / steps - 1;
                    Vector2 c = inner * direction(mid + lo * t), d = outer * direction(mid + hi * t);
                    if (bodyTexture == null)
                        beam(renderer, a, c, b, d, alpha * 0.4f, alpha);
                    else
                    {
                        // Unwrap the whole strip once per fan, top at the release edge.
                        beam(renderer, a, c, b, d, visibility, visibility, bodyTexture, (float)(i - 1) / steps, 1f / steps);
                    }
                    a = c;
                    b = d;
                }

                if (showBody && bodyTexture == null && hi < 180)
                {
                    rail(renderer, inner * direction(mid - lo), outer * direction(mid - hi));
                    rail(renderer, a, b);
                }
                if (drawDefaultTail && inner >= 2)
                    outline(renderer, Vector2.Zero, inner, Math.Min(inner * 0.11f, original ? 4 : weighted ? 5.5f : 4.75f),
                        mid - lo, 2 * lo, Math.Min(1, inner / 32));
            }

            private void rail(IRenderer renderer, Vector2 a, Vector2 b)
            {
                Vector2 n = (b - a).Normalized().PerpendicularLeft * 1.1f;
                beam(renderer, a - n, a + n, b - n, b + n, visibility * 0.6f, visibility * 0.6f);
            }

            private void drawBeads(IRenderer renderer)
            {
                var (first, count) = SticksWeightedRing.DotLayout(side);
                float strength = visibility;
                for (int i = 0; i < count; i++)
                {
                    Vector2 normal = direction(first + i * 10);
                    float size = Math.Min(outer * 0.056f, 6.5f * (0.45f + 0.55f * Math.Abs(normal.X)));
                    Vector2 a = normal * inner, b = normal * outer;
                    // Clearance is applied locally by beam(). Keep the trail itself unchanged.
                    Vector2 lo = normal.PerpendicularLeft * Math.Min(size * 0.48f, inner * 0.026f);
                    Vector2 hi = normal.PerpendicularLeft * (size * 0.82f);
                    if (showBody)
                    {
                        if (bodyTexture == null)
                            beam(renderer, a - lo, a + lo, b - hi, b + hi, strength * 0.15f, strength * 0.56f);
                        else
                            beam(renderer, a - lo, a + lo, b - hi, b + hi, strength, strength, bodyTexture);
                    }
                    float radius = Math.Min(inner * 0.068f, size + 1.4f);
                    if (drawDefaultTail && radius > 0.5f)
                        outline(renderer, a, radius * 0.77f, radius * 0.23f, 0, 360, Math.Min(1, inner / 32) * clearance.OpacityAt(a, radius));
                }
            }

            // Two bright edges around a dark core distinguish the tail from a second press.
            private void outline(IRenderer renderer, Vector2 origin, float radius, float width, float start, float sweep, float alpha)
            {
                if (alpha <= 0) return;
                bool bead = origin != Vector2.Zero;
                int steps = bead ? 16 : (int)MathF.Ceiling(sweep / (clearance.HasHeads ? 1.5f : 3));
                float aa = Math.Min(width * 0.45f, feather);
                float coreStart = bead ? 0 : radius - width * 0.43f;
                float coreEnd = bead ? radius - width : radius + width * 0.43f;
                Color4 ink = tint(alpha);
                var dark = new Color4(0.05f, 0.06f, 0.10f, ink.A);
                var fade = ColourInfo.GradientVertical(ink, tint(0));
                Vector2 u = direction(start);
                for (int i = 1; i <= steps; i++)
                {
                    Vector2 v = direction(start + sweep * i / steps);
                    float opacity = bead ? 1 : clearance.OpacityAt((u + v) * (radius / 2), width * 0.6f);
                    if (!bead)
                        layer(radius - width + aa, radius - width - aa, fade);
                    layer(bead ? coreEnd : radius - width + aa, radius + width - aa, ink);
                    layer(coreStart, coreEnd, dark);
                    layer(radius + width - aa, radius + width + aa, fade);
                    u = v;

                    void layer(float a, float b, ColourInfo tint) =>
                        strip(renderer, origin + u * a, origin + v * a, origin + u * b, origin + v * b,
                            opacity == 1 ? tint : tint.MultiplyAlpha(opacity));
                }
            }
        }
    }
}
