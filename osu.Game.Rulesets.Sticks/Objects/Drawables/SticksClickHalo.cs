using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Skinning;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.Objects.Drawables
{
    /// <summary>
    /// Both the built-in styles and the original 465-square skin canvas keep
    /// their centreline at the approach radius in gameplay and placement.
    /// </summary>
    public partial class SticksClickHalo : CompositeDrawable
    {
        public const float STROKE_THICKNESS = 5;
        public const float SKIN_DIAMETER = SticksPlayfield.GUIDE_RADIUS * 2 + STROKE_THICKNESS;

        internal readonly SticksWeightedRing Ring = new SticksWeightedRing();
        internal SticksClickSustain Sustain { get; private set; }
        private readonly SticksSkinnedSprite skin;
        private Drawable sustainProxy;
        private Drawable pressProxy;

        [Resolved(CanBeNull = true)]
        private ISkinSource skinSource { get; set; }

        public SticksClickHalo()
        {
            Origin = Anchor.Centre;
            InternalChild = skin = new SticksSkinnedSprite("sticks-click", Ring)
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            };
            skin.OnSkinChanged += refreshSustainSkin;
        }

        internal void SetGeometry(float radius, SticksClickNoteStyle style, Color4 colour, StickSide? emphasis, bool clearOverlaps = false)
        {
            Ring.Colour = skin.TextureColour = colour;
            Ring.ResetGeometry(radius, style, emphasis, clearOverlaps);
            Size = Ring.Size;
            skin.Size = new Vector2(SKIN_DIAMETER * radius / SticksPlayfield.GUIDE_RADIUS);
        }

        private void refreshSustainSkin() => Sustain?.SetTextures(
            SticksSkinTextureLookup.Get(skinSource, "sticks-click-hold-body"),
            SticksSkinTextureLookup.Get(skinSource, "sticks-click-hold-tail"));

        internal void SetSustain(float tailRadius, Color4 colour, StickSide? side, bool showHead = true, bool dim = false,
                                 SticksClickHoldDisplay display = SticksClickHoldDisplay.BodyOnly)
        {
            if (Sustain == null)
            {
                AddInternal(Sustain = new SticksClickSustain(Ring.Clearance));
                refreshSustainSkin();
            }
            Sustain.SetGeometry(Ring.Radius, tailRadius, Ring.Style, side, colour, display);
            Sustain.Alpha = dim ? 0.45f : 1;
            skin.Alpha = showHead ? 1 : 0;
        }

        // Local depth only orders siblings in this halo. Proxy the artwork into
        // the same background layers for gameplay and editor placement, keeping
        // all transforms and skin changes on the original objects.
        internal void AttachToPlayfield(SticksPlayfield playfield, bool isHold)
        {
            var presses = isHold ? playfield.ClickHoldPresses : playfield.ClickTaps;
            if (pressProxy?.Parent == presses)
                return;

            DetachFromPlayfield();
            if (isHold)
                playfield.ClickHoldBodies.Add(sustainProxy ??= Sustain.CreateProxy());
            presses.Add(pressProxy ??= skin.CreateProxy());
        }

        internal void DetachFromPlayfield()
        {
            // A backwards seek reuses the same drawables and their one allowed proxy.
            (sustainProxy?.Parent as Container)?.Remove(sustainProxy, false);
            (pressProxy?.Parent as Container)?.Remove(pressProxy, false);
        }

        protected override void Dispose(bool isDisposing)
        {
            if (isDisposing)
            {
                disposeProxy(sustainProxy);
                disposeProxy(pressProxy);
            }
            base.Dispose(isDisposing);
        }

        private static void disposeProxy(Drawable proxy)
        {
            if (proxy?.Parent is SticksPlayfield.ClickLayer layer)
                layer.Retire(proxy);
            else
                proxy?.Dispose();
        }
    }
}
