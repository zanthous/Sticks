using System;
using NUnit.Framework;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Configuration;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [TestFixture]
    public class SticksHitsoundSettingTest
    {
        [Test]
        public void TestChangingTheSettingReachesConversionAfterGarbageCollection()
        {
            using var config = new SticksRulesetConfigManager(null, new SticksRuleset().RulesetInfo);
            var setting = config.GetBindable<bool>(SticksRulesetSetting.DisableBeatmapHitsounds);

            try
            {
                Assert.That(converterDisablesHitsounds(), Is.False);

                // The game keeps one config for its whole run and collects garbage many times before the player
                // reaches the settings, so whatever carries the setting to conversion has to survive a collection.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                setting.Value = true;
                Assert.That(converterDisablesHitsounds(), Is.True, "Turning the setting on must reach the next conversion.");

                setting.Value = false;
                Assert.That(converterDisablesHitsounds(), Is.False, "Turning the setting off must reach the next conversion.");
            }
            finally
            {
                setting.Value = false;
            }
        }

        private static bool converterDisablesHitsounds() =>
            ((SticksBeatmapConverter)new SticksRuleset().CreateBeatmapConverter(new Beatmap<HitObject>())).DisableBeatmapHitsounds;
    }
}
