#nullable enable

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Overlays;
using osu.Game.Rulesets.Sticks.Profiles;
using osuTK;

namespace osu.Game.Rulesets.Sticks.UI.Profile
{
    /// <summary>
    /// Gamemode selector populated dynamically from the service's <c>/v1/rulesets</c> endpoint.
    /// Hidden when only one gamemode is enabled so single-mode deployments stay uncluttered.
    /// </summary>
    internal partial class SticksRulesetSelector : CompositeDrawable
    {
        public Action<string>? SelectionChanged { get; init; }

        private readonly FillFlowContainer pills;
        private IReadOnlyList<SticksLeaderboardClient.RulesetSummary> rulesets = Array.Empty<SticksLeaderboardClient.RulesetSummary>();
        private string selectedId = "sticks";

        public SticksRulesetSelector()
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;
            Alpha = 0;
            InternalChild = pills = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 4),
            };
        }

        public void SetRulesets(IReadOnlyList<SticksLeaderboardClient.RulesetSummary> available, string selected)
        {
            rulesets = available;
            selectedId = selected;
            rebuild();
        }

        private void rebuild()
        {
            pills.Clear();

            if (rulesets.Count <= 1)
            {
                Alpha = 0;
                Margin = default;
                return;
            }

            Alpha = 1;
            Margin = new MarginPadding { Top = 8, Bottom = 4 };

            foreach (var ruleset in rulesets)
            {
                bool active = string.Equals(ruleset.Id, selectedId, StringComparison.Ordinal);
                pills.Add(new ModePill(ruleset, active, () => select(ruleset.Id)));
            }
        }

        private void select(string id)
        {
            if (string.Equals(selectedId, id, StringComparison.Ordinal)) return;
            selectedId = id;
            rebuild();
            SelectionChanged?.Invoke(id);
        }

        internal partial class ModePill : OsuClickableContainer
        {
            public string RulesetId { get; }
            public bool IsSelected { get; }

            private readonly SticksLeaderboardClient.RulesetSummary ruleset;

            public ModePill(SticksLeaderboardClient.RulesetSummary ruleset, bool selected, Action action)
            {
                this.ruleset = ruleset;
                RulesetId = ruleset.Id;
                IsSelected = selected;
                Action = action;
                AutoSizeAxes = Axes.Both;
                Masking = true;
                CornerRadius = 11;
                TooltipText = ruleset.PPVersion > 0
                    ? $"{ruleset.Name} · PP v{ruleset.PPVersion}"
                    : (LocalisableString)ruleset.Name;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = IsSelected ? colourProvider.Highlight1 : colourProvider.Background2,
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Margin = new MarginPadding { Horizontal = 12, Vertical = 4 },
                        Text = ruleset.Name,
                        Font = OsuFont.GetFont(size: 12, weight: IsSelected ? FontWeight.Bold : FontWeight.SemiBold),
                        Colour = IsSelected ? colourProvider.Background6 : colourProvider.Content1,
                    },
                };
            }
        }
    }

    /// <summary>
    /// Left/right stepper for browsing unconverted players on previous PP versions alongside the current leaderboard.
    /// Hidden when a ruleset only exposes one PP version.
    /// </summary>
    internal partial class SticksPPVersionStepper : CompositeDrawable
    {
        public Action<SticksLeaderboardClient.PPVersionOption>? SelectionChanged { get; init; }

        private readonly FillFlowContainer content;
        private IReadOnlyList<SticksLeaderboardClient.PPVersionOption> versions = Array.Empty<SticksLeaderboardClient.PPVersionOption>();
        private int selectedIndex;

        public int? SelectedDifficultyVersion => selectedIndex >= 0 && selectedIndex < versions.Count
            ? versions[selectedIndex].DifficultyVersion
            : null;

        public int? SelectedPPVersion => selectedIndex >= 0 && selectedIndex < versions.Count
            ? versions[selectedIndex].PPVersion
            : null;

        public SticksPPVersionStepper()
        {
            AutoSizeAxes = Axes.Both;
            Alpha = 0;
            InternalChild = content = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(4, 0),
            };
        }

        public void SetVersions(IReadOnlyList<SticksLeaderboardClient.PPVersionOption> available, int? selectedDifficultyVersion)
        {
            versions = available;
            selectedIndex = 0;
            if (selectedDifficultyVersion is int target)
            {
                for (int i = 0; i < versions.Count; i++)
                {
                    if (versions[i].DifficultyVersion == target)
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            rebuild();
        }

        public void StepOlder()
        {
            if (selectedIndex + 1 >= versions.Count) return;
            selectedIndex++;
            rebuild();
            SelectionChanged?.Invoke(versions[selectedIndex]);
        }

        public void StepNewer()
        {
            if (selectedIndex <= 0 || versions.Count == 0) return;
            selectedIndex--;
            rebuild();
            SelectionChanged?.Invoke(versions[selectedIndex]);
        }

        private void rebuild()
        {
            content.Clear();

            if (versions.Count <= 1)
            {
                Alpha = 0;
                Margin = default;
                return;
            }

            Alpha = 1;
            Margin = new MarginPadding { Top = 8, Bottom = 4 };

            var selected = versions[selectedIndex];
            bool canGoOlder = selectedIndex + 1 < versions.Count;
            bool canGoNewer = selectedIndex > 0;

            content.Add(new StepButton(
                FontAwesome.Solid.ChevronLeft,
                canGoOlder,
                canGoOlder ? $"View PP v{versions[selectedIndex + 1].PPVersion} leaderboard" : "Oldest available PP version",
                StepOlder));

            content.Add(new VersionLabel(selected));

            content.Add(new StepButton(
                FontAwesome.Solid.ChevronRight,
                canGoNewer,
                canGoNewer ? $"View PP v{versions[selectedIndex - 1].PPVersion} leaderboard" : "Latest PP version",
                StepNewer));
        }

        internal partial class StepButton : OsuClickableContainer
        {
            private readonly IconUsage icon;

            public StepButton(IconUsage icon, bool enabled, LocalisableString tooltip, Action action)
            {
                this.icon = icon;
                Size = new Vector2(22);
                Masking = true;
                CornerRadius = 11;
                TooltipText = tooltip;
                Action = enabled ? action : null;
                Enabled.Value = enabled;
                Alpha = enabled ? 1f : 0.35f;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colourProvider.Background2,
                    },
                    new SpriteIcon
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Size = new Vector2(9),
                        Icon = icon,
                        Colour = colourProvider.Content1,
                    },
                };
            }
        }

        private partial class VersionLabel : OsuHoverContainer
        {
            private readonly SticksLeaderboardClient.PPVersionOption version;

            public VersionLabel(SticksLeaderboardClient.PPVersionOption version)
            {
                this.version = version;
                AutoSizeAxes = Axes.Both;
                Masking = true;
                CornerRadius = 11;
                TooltipText = version.Current
                    ? $"Current PP v{version.PPVersion} leaderboard"
                    : $"Unconverted players still on PP v{version.PPVersion}";
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = version.Current ? colourProvider.Highlight1 : colourProvider.Background2,
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Margin = new MarginPadding { Horizontal = 10, Vertical = 4 },
                        Text = $"PP v{version.PPVersion}",
                        Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                        Colour = version.Current ? colourProvider.Background6 : colourProvider.Content1,
                    },
                };
            }
        }
    }
}
