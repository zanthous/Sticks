using System;
using System.Collections.Generic;
using osuTK;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>
    /// A soft cutout in the click artwork, in playfield units relative to the centre.
    /// Uses the displayed stick arcs, so holds can pass behind notes at any timestamp.
    /// </summary>
    internal sealed class SticksClickClearance
    {
        private const float clear = 11;
        private const float fade = 18;
        private readonly List<Head> heads = new List<Head>(4);

        public bool Enabled { get; private set; }
        public bool HasHeads => heads.Count != 0;

        public void Reset(bool enabled = false)
        {
            Enabled = enabled;
            heads.Clear();
        }

        public void CopyFrom(SticksClickClearance source)
        {
            Reset(source.Enabled);
            heads.AddRange(source.heads);
        }

        public void Add(float radius, float angle, float span, float inner, float outer)
        {
            // Allow for the width of a dot or the thick side of the press ring.
            if (!Enabled || radius <= 0 || radius < inner - fade - 8 || radius > outer + fade + 8)
                return;

            float half = Math.Clamp(span, 1, 360) * (MathF.PI / 360);
            var (sin, cos) = MathF.SinCos(angle * (MathF.PI / 180));
            var (sinHalf, cosHalf) = MathF.SinCos(half);
            var normal = new Vector2(cos, sin);
            heads.Add(new Head(radius, normal, cosHalf, sinHalf, 2 * radius * MathF.Sin(half / 2) + fade));
        }

        // Most rays miss every note. Leave their original single quad intact.
        public bool Crosses(Vector2 from, Vector2 to, float halfWidth)
        {
            Vector2 line = to - from;
            float lengthSquared = Math.Max(line.LengthSquared, 0.001f);
            foreach (var head in heads)
            {
                Vector2 offset = head.Normal * head.Radius - from;
                float t = Math.Clamp(Vector2.Dot(offset, line) / lengthSquared, 0, 1);
                float reach = head.Reach + halfWidth;
                if ((offset - line * t).LengthSquared <= reach * reach)
                    return true;
            }
            return false;
        }

        public float OpacityAt(Vector2 point, float padding = 0)
        {
            if (!HasHeads)
                return 1;

            float r = point.Length;
            float opacity = 1;
            foreach (var head in heads)
            {
                float distance = Math.Abs(r - head.Radius);
                if (distance >= fade + padding)
                    continue;

                // Outside the sector the nearest point is one of the two end caps.
                // Cartesian distance stays continuous across the 0/360 degree seam.
                float along = Vector2.Dot(point, head.Normal);
                if (along < r * head.CosHalf)
                {
                    float across = Math.Abs(Vector2.Dot(point, head.Normal.PerpendicularLeft));
                    distance = new Vector2(along - head.Radius * head.CosHalf, across - head.Radius * head.SinHalf).Length;
                }

                float t = Math.Clamp((distance - clear - padding) / (fade - clear), 0, 1);
                // Avoid erasing the whole click when all notes first emerge at the origin.
                float strength = Math.Min(1, head.Radius / 28);
                opacity = Math.Min(opacity, 1 - strength * (1 - t * t * (3 - 2 * t)));
            }
            return opacity;
        }

        private readonly record struct Head(float Radius, Vector2 Normal, float CosHalf, float SinHalf, float Reach);
    }
}
