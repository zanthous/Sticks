using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Rulesets.Sticks.Configuration;
using osuTK;

namespace osu.Game.Rulesets.Sticks.UI
{
    internal partial class SticksClickButtonSettings : FillFlowContainer, IFormControl
    {
        private readonly FormCheckBox[] buttons;

        public SticksClickButtonSettings(SticksRulesetConfigManager config)
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;
            Direction = FillDirection.Vertical;
            Spacing = new Vector2(0, 5);
            buttons = new[]
            {
                button("L1", SticksRulesetSetting.ClickL1), button("L2", SticksRulesetSetting.ClickL2), button("L3", SticksRulesetSetting.ClickL3),
                button("R1", SticksRulesetSetting.ClickR1), button("R2", SticksRulesetSetting.ClickR2), button("R3", SticksRulesetSetting.ClickR3),
            };
            Add(new FormFieldCaption
            {
                Caption = "Click buttons",
                TooltipText = "1 = shoulder, 2 = trigger, 3 = stick press. Applies to taps and holds. Strum uses only L3 and R3 for clicks.",
            });
            Add(new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize), new Dimension(GridSizeMode.AutoSize) },
                Content = new[] { new Drawable[] { buttons[0], buttons[1], buttons[2] }, new Drawable[] { buttons[3], buttons[4], buttons[5] } },
            });

            FormCheckBox button(string label, SticksRulesetSetting setting)
            {
                var box = new FormCheckBox { Caption = label, Current = config.GetBindable<bool>(setting) };
                box.ValueChanged += () => ValueChanged?.Invoke();
                return box;
            }
        }

        public IEnumerable<LocalisableString> FilterTerms => new LocalisableString[]
        {
            "Click buttons", "Click hold", "Shoulder", "Trigger", "Stick press", "Strum", "L1", "L2", "L3", "R1", "R2", "R3",
        };

        public event Action ValueChanged;
        public bool IsDisabled => buttons.All(button => button.IsDisabled);
        public bool IsDefault => buttons.All(button => button.IsDefault);
        public float MainDrawHeight => DrawHeight;

        public void SetDefault()
        {
            foreach (var button in buttons)
                button.SetDefault();
        }
    }
}
