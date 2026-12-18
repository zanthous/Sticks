using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [HeadlessTest]
    public partial class SticksHitsoundSettingsPanelTest : OsuTestScene
    {
        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.Cache(new OverlayColourProvider(OverlayColourScheme.Pink));
            return dependencies;
        }

        [Test]
        public void TestClickButtonSwitchesHaveIndependentDefaults()
        {
            var ruleset = new SticksRuleset();
            SticksSettingsSubsection panel = null!;
            AddStep("load click button settings", () => Add(panel = new SticksSettingsSubsection(ruleset) { Width = 430, RelativeSizeAxes = osu.Framework.Graphics.Axes.None }));
            AddUntilStep("six switches loaded", () => panel.ChildrenOfType<SticksClickButtonSettings>().SingleOrDefault()?
                .ChildrenOfType<FormCheckBox>().Count(box => box.IsLoaded && box.DrawHeight > 0) == 6);
            AddStep("toggle each button and reset", () =>
            {
                var group = panel.ChildrenOfType<SticksClickButtonSettings>().Single();
                var controls = group.ChildrenOfType<FormCheckBox>().ToDictionary(b => b.Caption.ToString());
                var config = (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(ruleset)!;
                var names = new[] { "L1", "L2", "L3", "R1", "R2", "R3" };
                Assert.That(controls.Keys, Is.EquivalentTo(names));
                Assert.That(group.IsDefault, Is.True);
                foreach (var label in names)
                {
                    controls[label].Current.Value = false;
                    Assert.That(group.IsDefault, Is.False);
                    foreach (var other in names)
                        Assert.That(config.Get<bool>(Enum.Parse<SticksRulesetSetting>("Click" + other)), Is.EqualTo(label != other));
                    group.SetDefault();
                    Assert.That(group.IsDefault, Is.True);
                }
                Assert.That(controls["R1"].ScreenSpaceDrawQuad.Centre.Y, Is.GreaterThan(controls["L1"].ScreenSpaceDrawQuad.Centre.Y));
                Assert.That(controls["L2"].ScreenSpaceDrawQuad.Centre.X, Is.GreaterThan(controls["L1"].ScreenSpaceDrawQuad.Centre.X));
            });
        }

        [Test]
        public void TestIndependentDropdowns()
        {
            var ruleset = new SticksRuleset();
            SticksSettingsSubsection panel = null!;
            AddStep("open Sticks settings", () => Add(panel = new SticksSettingsSubsection(ruleset)));
            AddUntilStep("both dropdowns loaded", () => panel.ChildrenOfType<FormEnumDropdown<SticksBeatmapScope>>().Count(d => d.IsLoaded) == 2);
            AddStep("choose different map types", () =>
            {
                var controls = panel.ChildrenOfType<FormEnumDropdown<SticksBeatmapScope>>().ToDictionary(d => d.Caption.ToString());
                var sounds = controls["Ignore beatmap hitsounds"];
                var volume = controls["Ignore beatmap hitsound volume"];
                var config = (SticksRulesetConfigManager)RulesetConfigs.GetConfigFor(ruleset)!;
                foreach (var scope in Enum.GetValues<SticksBeatmapScope>())
                {
                    sounds.Current.Value = scope;
                    volume.Current.Value = scope == SticksBeatmapScope.Native ? SticksBeatmapScope.Converted : SticksBeatmapScope.Native;
                    Assert.That(config.Get<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsounds), Is.EqualTo(scope));
                    Assert.That(config.Get<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume), Is.EqualTo(volume.Current.Value));
                }
                sounds.Current.SetDefault();
                volume.Current.SetDefault();
            });
        }
    }
}
