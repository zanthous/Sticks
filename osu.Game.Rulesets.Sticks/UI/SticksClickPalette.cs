using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Sticks.UI
{
    /// <summary>Resolve clicks from the active stick palette after any skin overrides.</summary>
    internal sealed class SticksClickPalette
    {
        private readonly Bindable<SticksClickColourMode> mode = new Bindable<SticksClickColourMode>();
        private readonly Bindable<Colour4> left = new Bindable<Colour4>();
        private readonly Bindable<Colour4> right = new Bindable<Colour4>();
        private readonly Bindable<Colour4> both = new Bindable<Colour4>();

        public void Bind(SticksRulesetConfigManager config)
        {
            config.BindWith(SticksRulesetSetting.ClickColourMode, mode);
            config.BindWith(SticksRulesetSetting.LeftClickColour, left);
            config.BindWith(SticksRulesetSetting.RightClickColour, right);
            config.BindWith(SticksRulesetSetting.BothClickColour, both);
        }

        public Color4 ColourFor(StickSide? side, Color4 stick)
        {
            if (mode.Value == SticksClickColourMode.Lighter)
                return Lighten(stick);

            if (mode.Value == SticksClickColourMode.Custom)
                stick = (side == StickSide.Left ? left : side == StickSide.Right ? right : both).Value;

            stick.A = 1;
            return stick;
        }

        public static Color4 Lighten(Color4 colour) => new Color4(
            colour.R * 0.9f + 0.1f, colour.G * 0.9f + 0.1f, colour.B * 0.9f + 0.1f, 1);
    }
}
