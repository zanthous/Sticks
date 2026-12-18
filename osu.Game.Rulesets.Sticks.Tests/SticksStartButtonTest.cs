using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using osu.Game.Configuration;
using osu.Game.Input.Bindings;
using osu.Game.Tests.Visual;

namespace osu.Game.Rulesets.Sticks.Tests
{
    [HeadlessTest]
    public partial class SticksStartButtonTest : PlayerTestScene
    {
        protected override Ruleset CreatePlayerRuleset() => new SticksRuleset();
        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new PausePlayer();
        protected override bool CreateNestedActionContainer => false;

        private readonly TestBindings bindings = new TestBindings();
        private PausePlayer player => (PausePlayer)Player;

        public SticksStartButtonTest()
        {
            // Use lazer's real input priority and pause overlay without writing any user bindings.
            var content = InputManager.Child;
            InputManager.Clear(false);
            bindings.Child = content;
            InputManager.Child = bindings;
        }

        [TestCase(null)]
        [TestCase(GlobalAction.PauseGameplay)]
        [TestCase(GlobalAction.Back)]
        public void TestStartPausesOnce(GlobalAction? binding)
        {
            AddUntilStep("playing", () => Player.GameplayClockContainer.IsRunning);
            AddStep("configure Start in lazer", () =>
            {
                InputManager.ReleaseJoystickButton(JoystickButton.GamePadStart);
                bindings.BindStart(binding);
            });
            AddStep("press Start", () => InputManager.PressJoystickButton(JoystickButton.GamePadStart));
            AddWaitStep("hold Start", 3);
            if (binding.HasValue)
                AddAssert("global action held", () => bindings.PressedActions.ToArray(), () => Does.Contain(binding.Value));

            AddAssert("pause menu stays open", () => player.MenuVisible);
            AddStep("release Start", () => InputManager.ReleaseJoystickButton(JoystickButton.GamePadStart));
            AddAssert("still paused", () => player.MenuVisible && !Player.GameplayClockContainer.IsRunning);
            AddAssert("one pause request", () => player.PauseCalls, () => Is.EqualTo(1));

            if (binding.HasValue)
            {
                AddStep("press Start again", () => InputManager.PressJoystickButton(JoystickButton.GamePadStart));
                AddStep("release Start", () => InputManager.ReleaseJoystickButton(JoystickButton.GamePadStart));
                AddUntilStep("lazer resumes", () => Player.GameplayClockContainer.IsRunning);
                AddAssert("no extra pause request", () => player.PauseCalls, () => Is.EqualTo(1));
            }
        }

        [Test]
        public void TestBoundStartRespectsHoldToPause()
        {
            AddUntilStep("playing", () => Player.GameplayClockContainer.IsRunning);
            AddStep("require holding Start", () =>
            {
                bindings.BindStart(GlobalAction.PauseGameplay);
                LocalConfig.SetValue(OsuSetting.AlwaysRequireHoldingForPause, true);
            });
            AddStep("tap Start", () =>
            {
                InputManager.PressJoystickButton(JoystickButton.GamePadStart);
                InputManager.ReleaseJoystickButton(JoystickButton.GamePadStart);
            });
            AddWaitStep("wait for pause", 3);
            AddAssert("tap did not bypass the hold", () => player.PauseCalls == 0 && player.GameplayClockContainer.IsRunning);
            AddStep("hold Start", () => InputManager.PressJoystickButton(JoystickButton.GamePadStart));
            AddUntilStep("lazer pauses", () => player.MenuVisible);
            AddStep("release Start", () => InputManager.ReleaseJoystickButton(JoystickButton.GamePadStart));
            AddAssert("one pause request", () => player.PauseCalls, () => Is.EqualTo(1));
            AddStep("restore default", () => LocalConfig.GetBindable<bool>(OsuSetting.AlwaysRequireHoldingForPause).SetDefault());
        }

        private partial class TestBindings : GlobalActionContainer
        {
            public TestBindings()
                : base(null)
            {
            }

            public void BindStart(GlobalAction? action) => KeyBindings = action.HasValue
                ? new[] { new KeyBinding(KeyCombination.FromJoystickButton(JoystickButton.GamePadStart), action.Value) }
                : DefaultKeyBindings;
        }

        private partial class PausePlayer : TestPlayer
        {
            public int PauseCalls { get; private set; }
            public bool MenuVisible => PauseOverlay.State.Value == Visibility.Visible;

            public override bool Pause()
            {
                PauseCalls++;
                return base.Pause();
            }
        }
    }
}
