using NUnit.Framework;
using osu.Game.Rulesets.Sticks.Configuration;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksHitsoundSettingTest
    {
        [Test]
        public void TestCombinedSwitchMigratesOnce()
        {
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var sounds = config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsounds);
            var volume = config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume);
            Assert.That(sounds.Value, Is.EqualTo(SticksBeatmapScope.Off));
            Assert.That(volume.Value, Is.EqualTo(SticksBeatmapScope.Off));

            config.SetValue(SticksRulesetSetting.DisableBeatmapHitsounds, true);
            config.MigrateLegacySettings();
            Assert.That(sounds.Value, Is.EqualTo(SticksBeatmapScope.Both));
            Assert.That(volume.Value, Is.EqualTo(SticksBeatmapScope.Both));
            Assert.That(config.Get<bool>(SticksRulesetSetting.DisableBeatmapHitsounds), Is.False);

            sounds.Value = SticksBeatmapScope.Native;
            volume.Value = SticksBeatmapScope.Converted;
            config.MigrateLegacySettings();
            Assert.That(sounds.Value, Is.EqualTo(SticksBeatmapScope.Native));
            Assert.That(volume.Value, Is.EqualTo(SticksBeatmapScope.Converted));
        }

        [TestCase(SticksBeatmapScope.Off, false, false)]
        [TestCase(SticksBeatmapScope.Converted, true, false)]
        [TestCase(SticksBeatmapScope.Native, false, true)]
        [TestCase(SticksBeatmapScope.Both, true, true)]
        public void TestScope(SticksBeatmapScope scope, bool converted, bool native)
        {
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            foreach (var setting in new[] { SticksRulesetSetting.IgnoreBeatmapHitsounds, SticksRulesetSetting.IgnoreBeatmapHitsoundVolume })
            {
                config.SetValue(setting, scope);
                Assert.That(config.AppliesTo(setting, converted: true), Is.EqualTo(converted));
                Assert.That(config.AppliesTo(setting, converted: false), Is.EqualTo(native));
            }
        }
    }
}
