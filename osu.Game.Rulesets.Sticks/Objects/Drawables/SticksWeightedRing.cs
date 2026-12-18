using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osu.Game.Rulesets.Sticks.Configuration;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>
    /// The built-in click styles share a centreline and a single draw node.
    /// A null emphasis means both hands, with one overlap colour throughout.
    /// </summary>
    internal partial class SticksWeightedRing : Drawable
    {
        private const float max_half_width = 7;
        private const float open_half_width = 3;
        private const float radians = MathF.PI / 180;
        private readonly List<Arc> arcs = new List<Arc>(2);
        private readonly List<Dot> dots = new List<Dot>();
        internal readonly SticksClickClearance Clearance = new SticksClickClearance();
        private Texture texture;
        private IShader shader;

        internal readonly record struct Arc(float Start, float End);
        internal readonly record struct Dot(float Angle, float Radius);
        internal IReadOnlyList<Arc> Arcs => arcs;
        internal IReadOnlyList<Dot> Dots => dots;
        internal float Radius { get; private set; }
        internal StickSide? Emphasis { get; private set; }
        internal SticksClickNoteStyle Style { get; private set; }

        public SticksWeightedRing()
        {
            Anchor = Origin = Anchor.Centre;
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, ShaderManager shaders)
        {
            texture = renderer.WhitePixel;
            shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
        }

        internal void ResetGeometry(float radius, SticksClickNoteStyle style, StickSide? emphasis, bool clearOverlaps = false)
        {
            Clearance.Reset(clearOverlaps);
            Style = style;
            Emphasis = emphasis;
            Radius = radius;
            Size = new Vector2(2 * (radius + max_half_width));
            arcs.Clear();
            dots.Clear();
            float middle = emphasis == StickSide.Left ? 180 : 0;
            if (style == SticksClickNoteStyle.DottedArc)
            {
                var (start, count) = DotLayout(emphasis);
                for (int i = 0; i < count; i++)
                {
                    float angle = start + i * 10;
                    float weight = 0.45f + 0.55f * Math.Abs(MathF.Cos(angle * radians));
                    dots.Add(new Dot(angle, Math.Min(0.056f * radius, 6.5f * weight)));
                }
            }
            else if (style == SticksClickNoteStyle.OpenArc && emphasis != null)
                arcs.Add(new Arc(middle - 90, middle + 90));
            else
                arcs.Add(new Arc(0, 360));

            Invalidate(Invalidation.DrawNode);
        }

        // Centre each bead in a ten-degree sector. The two hands tile a full
        // circle without sharing a bead at either end or moving after a hit.
        internal static (float Start, int Count) DotLayout(StickSide? side) => side switch
        {
            StickSide.Left => (95, 18),
            StickSide.Right => (-85, 18),
            _ => (5, 36),
        };

        internal static float ConstrainX(float x, SticksClickNoteStyle style, StickSide? side)
        {
            if (!side.HasValue || style is not (SticksClickNoteStyle.OpenArc or SticksClickNoteStyle.DottedArc))
                return x;
            return side == StickSide.Left ? Math.Min(0, x) : Math.Max(0, x);
        }

        internal void ExcludeHead(float angle, float span)
        {
            if (Style == SticksClickNoteStyle.OriginalHalo)
                return;

            float unitsPerDegree = Math.Max(1, Radius) * radians;
            if (Style == SticksClickNoteStyle.DottedArc)
            {
                // Drop entire dots without moving their neighbours around the ring.
                for (int i = dots.Count - 1; i >= 0; i--)
                {
                    Dot dot = dots[i];
                    if (Math.Abs(SticksHitObject.DeltaAngle(dot.Angle, angle)) < span / 2 + (8 + dot.Radius) / unitsPerDegree)
                        dots.RemoveAt(i);
                }

                return;
            }

            // Leave 8 playfield units beyond the rounded tip, capped near spawn.
            float halfWidth = Style == SticksClickNoteStyle.OpenArc ? open_half_width : max_half_width;
            float margin = span / 2 + Math.Min(32, (8 + halfWidth) / unitsPerDegree);
            if (margin >= 180)
            {
                arcs.Clear();
                return;
            }

            // Place the seam inside the first gap so there is no extra cap at 0 degrees.
            if (arcs.Count == 1 && arcs[0] == new Arc(0, 360))
            {
                arcs[0] = new Arc(angle + margin, angle + 360 - margin);
                return;
            }

            if (arcs.Count == 0)
                return;

            float first = arcs[0].Start;
            float centre = first + SticksHitObject.NormaliseAngle(angle - first);
            for (int turn = -1; turn <= 1; turn++)
            {
                float start = centre + turn * 360 - margin;
                float end = centre + turn * 360 + margin;
                for (int i = arcs.Count - 1; i >= 0; --i)
                {
                    Arc arc = arcs[i];
                    if (end <= arc.Start || start >= arc.End)
                        continue;

                    arcs.RemoveAt(i);
                    if (end < arc.End)
                        arcs.Insert(i, new Arc(end, arc.End));
                    if (start > arc.Start)
                        arcs.Insert(i, new Arc(arc.Start, start));
                }
            }
        }

        internal static (float HalfWidth, float Opacity) ProfileAt(float radius, StickSide? emphasis, float cosine,
                                                                    SticksClickNoteStyle style = SticksClickNoteStyle.WeightedHalo)
        {
            if (style == SticksClickNoteStyle.OriginalHalo)
                return (Math.Min(radius, SticksClickHalo.STROKE_THICKNESS) / 2, 1);
            if (style == SticksClickNoteStyle.OpenArc)
                return (Math.Min(radius, open_half_width), Math.Min(1, radius / 18));

            float bias = emphasis == null ? Math.Abs(cosine) : emphasis == StickSide.Left ? -cosine : cosine;
            float halfWidth = 1.3f + (max_half_width - 1.3f) * MathF.Pow(Math.Max(0, 0.8f * bias + 0.2f), 1.6f);
            float distance = (1 - bias) / 2;
            float opacity = emphasis == null ? 1 : distance < 0.4f ? 1 - 0.175f * distance : 0.93f - (distance - 0.4f);
            return (Math.Min(radius, halfWidth), opacity * Math.Min(1, radius / 18));
        }

        protected override DrawNode CreateDrawNode() => new RingDrawNode(this);

        private sealed class RingDrawNode : DrawNode
        {
            private readonly SticksClickClearance clearance = new SticksClickClearance();
            private readonly List<Arc> arcs = new List<Arc>(2);
            private readonly List<Dot> dots = new List<Dot>();
            private new SticksWeightedRing Source => (SticksWeightedRing)base.Source;
            private Texture texture;
            private IShader shader;
            private float radius;
            private StickSide? emphasis;
            private SticksClickNoteStyle style;
            private Vector2 centre;
            private float feather;
            private Color4 colour;

            public RingDrawNode(SticksWeightedRing source)
                : base(source)
            {
            }

            public override void ApplyState()
            {
                base.ApplyState();
                texture = Source.texture;
                shader = Source.shader;
                radius = Source.Radius;
                emphasis = Source.Emphasis;
                style = Source.Style;
                centre = Source.DrawSize / 2;
                colour = DrawColourInfo.Colour.TopLeft.SRGB;
                feather = DrawInfo.MatrixInverse.ExtractScale().X * 0.5f;
                arcs.Clear();
                arcs.AddRange(Source.arcs);
                dots.Clear();
                dots.AddRange(Source.dots);
                clearance.CopyFrom(Source.Clearance);
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);
                if (radius < 1 || (arcs.Count == 0 && dots.Count == 0))
                    return;

                shader.Bind();
                foreach (Arc arc in arcs)
                {
                    float span = arc.End - arc.Start;
                    int steps = Math.Max(1, (int)MathF.Ceiling(span / (clearance.HasHeads ? 1.5f : 3)));
                    var previous = sample(arc.Start);
                    for (int i = 1; i <= steps; i++)
                    {
                        var next = sample(arc.Start + span * i / steps);
                        connect(renderer, previous, next);
                        previous = next;
                    }

                    if (span < 360)
                    {
                        // The seam is flat. Only the clearance gaps have rounded tips.
                        bool half = style == SticksClickNoteStyle.OpenArc && emphasis.HasValue;
                        float middle = emphasis == StickSide.Left ? 180 : 0;
                        if (!half || arc.Start > middle - 90)
                            round(renderer, arc.Start, -180);
                        if (!half || arc.End < middle + 90)
                            round(renderer, arc.End, 180);
                    }
                }

                foreach (Dot dot in dots)
                    round(renderer, dot.Angle, 360, dot.Radius);

                shader.Unbind();
            }

            private readonly record struct Section(Vector2 InnerEdge, Vector2 Inner, Vector2 Outer, Vector2 OuterEdge, Color4 Tint);

            private static Vector2 direction(float angle)
            {
                var (sin, cos) = MathF.SinCos(angle * radians);
                return new Vector2(cos, sin);
            }

            private Section sample(float angle)
            {
                Vector2 normal = direction(angle);
                var (width, opacity) = ProfileAt(radius, emphasis, normal.X, style);
                opacity *= clearance.OpacityAt(normal * radius, width * 0.6f);
                return section(centre + normal * radius, normal, width, opacity, false);
            }

            private Section section(Vector2 point, Vector2 normal, float width, float opacity, bool isCap)
            {
                Color4 tint = colour;
                tint.A *= opacity;
                // A one-screen-pixel alpha fringe smooths both edges at any playfield scale.
                Vector2 core = normal * Math.Max(0, width - feather);
                Vector2 edge = normal * (width + feather);
                return new Section(screen(isCap ? point : point - edge), screen(isCap ? point : point - core),
                    screen(point + core), screen(point + edge), tint);
            }

            private Vector2 screen(Vector2 v)
            {
                v.X = centre.X + ConstrainX(v.X - centre.X, style, emphasis);
                return Vector2Extensions.Transform(v, DrawInfo.Matrix);
            }

            private void round(IRenderer renderer, float angle, int sweep, float? dotRadius = null)
            {
                // A semicircle closes a stroke without overdraw. A full turn
                // makes a dot with the same one-pixel antialiasing at its edge.
                Vector2 normal = direction(angle);
                Vector2 point = centre + normal * radius;
                var (width, opacity) = dotRadius is float size
                    ? (size, Math.Min(1, radius / 18))
                    : ProfileAt(radius, emphasis, normal.X, style);
                // A bead fades as a whole, without clipping its silhouette or moving its centre.
                opacity *= clearance.OpacityAt(normal * radius, dotRadius ?? width * 0.6f);
                if (opacity <= 0)
                    return;
                int steps = dotRadius.HasValue ? 20 : 12;
                var previous = section(point, normal, width, opacity, true);
                for (int i = 1; i <= steps; i++)
                {
                    var next = section(point, direction(angle + sweep * i / steps), width, opacity, true);
                    connect(renderer, previous, next, true);
                    previous = next;
                }
            }

            private void connect(IRenderer renderer, Section a, Section b, bool isCap = false)
            {
                renderer.DrawQuad(texture, new Quad(a.Inner, a.Outer, b.Inner, b.Outer), ColourInfo.GradientVertical(a.Tint, b.Tint));
                Color4 clear = colour;
                clear.A = 0;
                var fade = new ColourInfo { TopLeft = a.Tint, TopRight = clear, BottomLeft = b.Tint, BottomRight = clear };
                renderer.DrawQuad(texture, new Quad(a.Outer, a.OuterEdge, b.Outer, b.OuterEdge), fade);
                if (!isCap)
                    renderer.DrawQuad(texture, new Quad(a.Inner, a.InnerEdge, b.Inner, b.InnerEdge), fade);
            }
        }
    }
}
