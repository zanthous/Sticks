using System;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Notifications;
using osu.Game.Overlays.Settings;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Sticks.Beatmaps;
using osu.Game.Rulesets.Sticks.Configuration;
using osu.Game.Rulesets.Sticks.Objects;
using osu.Game.Rulesets.Sticks.UI;
using osu.Game.Rulesets.Sticks.UI.Profile;
using osu.Game.Screens;
using osu.Game.Screens.Edit;
using osu.Game.Screens.Menu;
using osu.Game.Screens.Select;

namespace osu.Game.Rulesets.Sticks
{
    public partial class SticksSettingsSubsection : RulesetSettingsSubsection
    {
        [Resolved]
        private BeatmapManager beatmapManager { get; set; }

        [Resolved]
        private RulesetStore rulesetStore { get; set; }

        [Resolved]
        private Storage storage { get; set; }

        [Resolved]
        private RealmAccess realmAccess { get; set; }

        [Resolved]
        private GameHost host { get; set; }

        [Resolved(CanBeNull = true)]
        private IBeatmapUpdater beatmapUpdater { get; set; }

        [Resolved(CanBeNull = true)]
        private IPerformFromScreenRunner screenRunner { get; set; }

        [Resolved(CanBeNull = true)]
        private INotificationOverlay notifications { get; set; }

        public SticksSettingsSubsection(SticksRuleset ruleset)
            : base(ruleset)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            var config = (SticksRulesetConfigManager)Config;
            var flickActivationThreshold = config.GetBindable<float>(SticksRulesetSetting.FlickActivationThreshold);
            var leftStickColour = config.GetBindable<Colour4>(SticksRulesetSetting.LeftStickColour);
            var rightStickColour = config.GetBindable<Colour4>(SticksRulesetSetting.RightStickColour);
            var contactEffects = new SettingsItemV2(new FormCheckBox
            {
                Caption = "Contact effects",
                HintText = "Show restrained contact feedback when hitting notes and tracking or completing sliders.",
                Current = config.GetBindable<bool>(SticksRulesetSetting.SliderTrackingSparks),
            });
            var hitEffects = new SettingsItemV2(new FormEnumDropdown<SticksHitEffectMode>
            {
                Caption = "Hit effects",
                HintText = "Show the ring accent for perfect hits, every successful hit, or never.",
                Current = config.GetBindable<SticksHitEffectMode>(SticksRulesetSetting.HitEffects),
            });
            var cursorHideRadius = new SettingsItemV2(new FormSliderBar<float>
            {
                Caption = "Hide cursors near center",
                HintText = "Hide each stick's cursor while it is this close to the center, measured as a share of the way to the hit ring. "
                           + "Cursors stay visible while held out past it. Off always shows them.",
                Current = config.GetBindable<float>(SticksRulesetSetting.CursorHideRadius),
                KeyboardStep = 0.05f,
                LabelFormat = value => value > 0 ? $"{value * 100:0}%" : "Off",
            });
            var style = new FormEnumDropdown<SticksClickNoteStyle>
            {
                Caption = "Click note style",
                HintText = "Applies to gameplay and the editor. A custom sticks-click image replaces the press marker.",
                Current = config.GetBindable<SticksClickNoteStyle>(SticksRulesetSetting.ClickNoteStyle),
            };
            var display = new FormEnumDropdown<SticksClickHoldDisplay>
            {
                Caption = "Click hold display",
                HintText = "Saved for each click style. With Body only, keep holding until the band or trails disappear.",
            };
            style.Current.BindValueChanged(change =>
                display.Current = config.GetBindable<SticksClickHoldDisplay>(SticksRulesetConfigManager.HoldDisplaySetting(change.NewValue)), true);
            var clickColours = new FormEnumDropdown<SticksClickColourMode>
            {
                Caption = "Click and hold colours",
                HintText = "Lighter mixes 10% white into the active stick colours. Custom uses your three click colours, even with a skin.",
                Current = config.GetBindable<SticksClickColourMode>(SticksRulesetSetting.ClickColourMode),
            };
            var leftClick = new SettingsColour
            {
                LabelText = "Left click colour",
                Current = config.GetBindable<Colour4>(SticksRulesetSetting.LeftClickColour),
            };
            var rightClick = new SettingsColour
            {
                LabelText = "Right click colour",
                Current = config.GetBindable<Colour4>(SticksRulesetSetting.RightClickColour),
            };
            var bothClick = new SettingsColour
            {
                LabelText = "Both clicks colour",
                Current = config.GetBindable<Colour4>(SticksRulesetSetting.BothClickColour),
            };
            clickColours.Current.BindValueChanged(change =>
                leftClick.Alpha = rightClick.Alpha = bothClick.Alpha = change.NewValue == SticksClickColourMode.Custom ? 1 : 0, true);
            Children = new Drawable[]
            {
                new SticksProfileSettingsButton(leftStickColour, rightStickColour)
                {
                    Text = "Sticks profile & leaderboard",
                    Description = "Your pp, top plays, replays and global rank",
                    TooltipText = "Your Sticks pp, top plays with saved replays, and the opt-in community leaderboard.",
                    Keywords = new[] { "profile", "pp", "leaderboard", "rankings", "scores", "top plays", "replays" },
                    Action = () => screenRunner?.PerformFromScreen(screen => screen.Push(new SticksProfileScreen()),
                        new[] { typeof(SongSelect), typeof(MainMenu) }),
                },
                new SettingsGroup("Gameplay",
                    new SettingsItemV2(new FormSliderBar<float>
                    {
                        Caption = "Approach rate",
                        Current = config.GetBindable<float>(SticksRulesetSetting.ApproachRate),
                        KeyboardStep = 0.5f,
                        LabelFormat = value => $"AR {value:0.0} ({SticksHitObject.ApproachDurationFor(value):0} ms)",
                    }),
                    new SettingsItemV2(new FormSliderBar<float>
                    {
                        Caption = "Flick activation",
                        HintText = "Cannot be changed during a play.",
                        Current = flickActivationThreshold,
                        KeyboardStep = 0.01f,
                        LabelFormat = value =>
                            $"{value * 100:0}% (recharge at {SticksStickResponse.ToRaw(SticksInputTracker.RechargeThresholdFor(value)) * 100:0}%)",
                    }),
                    new SettingsItemV2(new SticksClickButtonSettings(config)),
                    new SettingsItemV2(new FormCheckBox
                    {
                        Caption = "Save Sticks replays",
                        HintText = "Keep controller input for completed plays and failed plays you explicitly save. Scores are still saved when this is disabled.",
                        Current = config.GetBindable<bool>(SticksRulesetSetting.SaveReplays),
                    }),
                    new SettingsButtonV2
                    {
                        Text = "Test controller stick speed",
                        TooltipText = "Measure physical return-to-neutral speed and average press-to-edge speed for each stick.",
                        Keywords = new[] { "controller", "gamepad", "stick", "speed", "return", "neutral", "test" },
                        BackgroundColour = Colour4.FromHex("EEAA00"),
                        Action = () => openControllerTest(flickActivationThreshold.Value, leftStickColour.Value, rightStickColour.Value),
                    }),
                new SettingsGroup("Skin & visuals",
                    new SticksClickPreview(config),
                    new SettingsItemV2(new FormEnumDropdown<SticksNoteStyle>
                    {
                        Caption = "Stick note style",
                        HintText = "Add a dark outline behind flicks and slider or hold heads.",
                        Current = config.GetBindable<SticksNoteStyle>(SticksRulesetSetting.StickNoteStyle),
                    }),
                    new SettingsItemV2(style),
                    new SettingsItemV2(display) { Keywords = new[] { "tail", "dotted", "release", "body" } },
                    new SettingsItemV2(clickColours) { Keywords = new[] { "color", "tint", "lighter", "custom" } },
                    leftClick, rightClick, bothClick,
                    new SettingsItemV2(new FormCheckBox
                    {
                        Caption = "Clear space around stick notes",
                        HintText = "Fade click artwork only where a stick note crosses it. The left preview shows a flick over a hold.",
                        Current = config.GetBindable<bool>(SticksRulesetSetting.ClearClickOverlaps),
                    }),
                    new SettingsItemV2(new FormCheckBox
                    {
                        Caption = "Use skin colours",
                        HintText = "Use Sticks colours from the selected skin when available. Turn off to always use your colours below.",
                        Current = config.GetBindable<bool>(SticksRulesetSetting.UseSkinColours),
                    }),
                    new SettingsColour
                    {
                        LabelText = "Left stick color",
                        TooltipText = "Color used by the left stick, its notes, and its duration paths.",
                        Current = config.GetBindable<Colour4>(SticksRulesetSetting.LeftStickColour),
                    },
                    new SettingsColour
                    {
                        LabelText = "Right stick color",
                        TooltipText = "Color used by the right stick, its notes, and its duration paths.",
                        Current = config.GetBindable<Colour4>(SticksRulesetSetting.RightStickColour),
                    },
                    new SettingsColour
                    {
                        LabelText = "Overlap color",
                        TooltipText = "Color used where simultaneous left and right objects overlap.",
                        Current = config.GetBindable<Colour4>(SticksRulesetSetting.OverlapColour),
                    },
                    new SettingsItemV2(new FormSliderBar<float>
                    {
                        Caption = "Playfield dim",
                        HintText = "Darken the area inside the hit circle behind the notes.",
                        Current = config.GetBindable<float>(SticksRulesetSetting.PlayfieldDim),
                        KeyboardStep = 0.01f,
                        DisplayAsPercentage = true,
                    }),
                    new SettingsItemV2(new FormSliderBar<float>
                    {
                        Caption = "3D perspective",
                        HintText = "Give the playfield depth as notes grow and rush toward the ring. "
                                   + "Timing is unchanged. The editor stays flat.",
                        Current = config.GetBindable<float>(SticksRulesetSetting.Perspective),
                        KeyboardStep = 0.05f,
                        LabelFormat = value => value > 0 ? $"{value * 100:0}%" : "Off",
                    }),
                    cursorHideRadius,
                    new SettingsItemV2(new FormCheckBox
                    {
                        Caption = "Show cursor trails",
                        HintText = "Show a short continuous trail behind both stick cursors.",
                        Current = config.GetBindable<bool>(SticksRulesetSetting.ShowCursorTrails),
                    }),
                    contactEffects,
                    hitEffects,
                    new SettingsItemV2(new FormCheckBox
                    {
                        Caption = "Slider heads follow path",
                        HintText = "Keep slider heads on the hit ring, following the required stick angle until the tail.",
                        Current = config.GetBindable<bool>(SticksRulesetSetting.SliderHeadFollowsPath),
                    })),
                new SettingsGroup("Hitsounds",
                    new SettingsItemV2(new FormEnumDropdown<SticksBeatmapScope>
                    {
                        Caption = "Ignore beatmap hitsounds",
                        HintText = "Use default sounds on converted osu! maps, native Sticks maps, or both. Volume is controlled separately.",
                        Current = config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsounds),
                    }),
                    new SettingsItemV2(new FormEnumDropdown<SticksBeatmapScope>
                    {
                        Caption = "Ignore beatmap hitsound volume",
                        HintText = "Play hitsounds at 100% sample volume on the selected maps. Your osu! volume settings still apply.",
                        Current = config.GetBindable<SticksBeatmapScope>(SticksRulesetSetting.IgnoreBeatmapHitsoundVolume),
                    })),
                new SettingsGroup("Editor",
                    new SettingsButtonV2
                    {
                        Text = "Create blank Sticks difficulty",
                        TooltipText = "Copy the selected osu!standard song's timing and resources, clear its objects, and open the Sticks editor.",
                        Keywords = new[] { "editor", "map", "compose", "blank", "timing" },
                        Action = () => openEditor(retainConvertedObjects: false),
                    },
                    new SettingsButtonV2
                    {
                        Text = "Create editable converted Sticks difficulty",
                        TooltipText = "Convert the selected osu!standard objects, save them as editable Sticks objects, and open the Sticks editor.",
                        Keywords = new[] { "editor", "map", "compose", "convert" },
                        Action = () => openEditor(retainConvertedObjects: true),
                    },
                    new SettingsButtonV2
                    {
                        Text = "Create converted Sticks difficulties for the selected set",
                        TooltipText = "Convert every osu!standard difficulty of the selected song, and save each as an editable Sticks difficulty named after it.",
                        Keywords = new[] { "editor", "map", "compose", "convert", "set", "all" },
                        Action = convertSelectedSet,
                    },
                    new SettingsButtonV2
                    {
                        Text = "Import selected difficulty as osu!sticks map",
                        TooltipText = "Use the selected difficulty's authored Sticks notes and switch it to osu!sticks. Its authored Sticks data must still be intact.",
                        Keywords = new[] { "import", "editor", "map", "restore", "recover", "external" },
                        Action = restoreAuthoredDifficulty,
                    },
                    new SettingsButtonV2
                    {
                        Text = "Export selected Sticks difficulty (.osz)",
                        TooltipText = "Package the selected authored Sticks difficulty with its song and resources for another Sticks player.",
                        Keywords = new[] { "export", "share", "map", "beatmap", "osz" },
                        Action = exportSelectedDifficulty,
                    }),
            };
        }

        private partial class SettingsGroup : SettingsSubsection
        {
            protected override LocalisableString Header { get; }

            public SettingsGroup(string name, params Drawable[] controls)
            {
                Header = name;
                Children = controls;
            }
        }

        private void openControllerTest(float activationThreshold, Colour4 leftColour, Colour4 rightColour)
        {
            if (screenRunner == null)
            {
                postError("The Sticks controller test is unavailable on this screen.");
                return;
            }

            screenRunner.PerformFromScreen(
                screen => screen.Push(new SticksControllerTestScreen(activationThreshold, leftColour, rightColour)),
                new[] { typeof(SongSelect), typeof(MainMenu) });
        }

        private void restoreAuthoredDifficulty()
        {
            if (screenRunner == null)
            {
                postError("Sticks beatmap recovery is unavailable on this screen.");
                return;
            }

            screenRunner.PerformFromScreen(screen =>
            {
                try
                {
                    if (screen is not IOsuScreen osuScreen)
                        throw new InvalidOperationException("The current screen cannot provide a selected beatmap.");

                    // The game's own scheduler: this section stops updating once the settings close.
                    SticksEditorBootstrap.ImportSelectedDifficulty(osuScreen, beatmapManager, realmAccess, rulesetStore, host.UpdateThread.Scheduler);
                    notifications?.Post(new SimpleNotification { Text = "Imported difficulty as osu!sticks." });
                }
                catch (Exception exception)
                {
                    postError($"Could not restore Sticks difficulty: {exception.Message}");
                }
            }, new[] { typeof(SongSelect), typeof(MainMenu) });
        }

        private void convertSelectedSet()
        {
            if (screenRunner == null)
            {
                postError("The in-client Sticks editor is unavailable on this screen.");
                return;
            }

            screenRunner.PerformFromScreen(screen =>
            {
                try
                {
                    if (screen is not IOsuScreen osuScreen)
                        throw new InvalidOperationException("The current screen cannot provide a selected beatmap.");

                    // The game's own scheduler: this section stops updating once the settings close.
                    SticksEditorBootstrap.ConvertedSet converted = SticksEditorBootstrap.ConvertSelectedSet(osuScreen, beatmapManager, realmAccess, rulesetStore,
                        host.UpdateThread.Scheduler, beatmapUpdater);

                    if (converted.Failed.Count > 0)
                        postError(converted.Describe());
                    else
                        notifications?.Post(new SimpleNotification { Text = converted.Describe() });
                }
                catch (Exception exception)
                {
                    postError($"Could not create Sticks difficulties: {exception.Message}");
                }
            }, new[] { typeof(SongSelect), typeof(MainMenu) });
        }

        private void openEditor(bool retainConvertedObjects)
        {
            if (screenRunner == null)
            {
                postError("The in-client Sticks editor is unavailable on this screen.");
                return;
            }

            screenRunner.PerformFromScreen(screen =>
            {
                try
                {
                    if (screen is not IOsuScreen osuScreen)
                        throw new InvalidOperationException("The current screen cannot provide a selected beatmap.");

                    RulesetInfo standardRuleset = rulesetStore.GetRuleset(0)
                                                  ?? throw new InvalidOperationException("osu!standard is unavailable.");
                    RulesetInfo sticksRuleset = rulesetStore.GetRuleset("sticks")
                                                ?? throw new InvalidOperationException("Sticks is unavailable.");
                    WorkingBeatmap created = SticksEditorBootstrap.CreateDifficulty(beatmapManager, realmAccess, osuScreen.Beatmap.Value, standardRuleset, sticksRuleset,
                                                                                   retainConvertedObjects);

                    osuScreen.Beatmap.Value = created;
                    osuScreen.Ruleset.Value = created.BeatmapInfo.Ruleset;
                    screen.Push(new EditorLoader());
                }
                catch (Exception exception)
                {
                    postError($"Could not create Sticks difficulty: {exception.Message}");
                }
            }, new[] { typeof(SongSelect), typeof(MainMenu) });
        }

        private void exportSelectedDifficulty()
        {
            if (screenRunner == null)
            {
                postError("Sticks beatmap export is unavailable on this screen.");
                return;
            }

            screenRunner.PerformFromScreen(screen =>
            {
                try
                {
                    if (screen is not IOsuScreen osuScreen)
                        throw new InvalidOperationException("The current screen cannot provide a selected beatmap.");

                    WorkingBeatmap selected = osuScreen.Beatmap.Value;
                    if (selected.BeatmapInfo.Ruleset.ShortName != "sticks")
                        throw new InvalidOperationException("Select an authored Sticks difficulty first.");

                    BeatmapInfo persisted = beatmapManager.QueryBeatmap(info => info.ID == selected.BeatmapInfo.ID)
                                            ?? throw new InvalidOperationException("The selected difficulty is not available in the local database.");
                    BeatmapSetInfo set = persisted.BeatmapSet
                                         ?? throw new InvalidOperationException("The selected difficulty has no beatmap set.");

                    var exporter = new SticksBeatmapPackageExporter(storage, persisted.ID)
                    {
                        PostNotification = notification => notifications?.Post(notification),
                    };

                    exporter.ExportAsync(set.ToLive(realmAccess)).ContinueWith(task =>
                    {
                        Exception exception = task.Exception?.GetBaseException() ?? new InvalidOperationException("Unknown export failure.");
                        Schedule(() => postError($"Could not export Sticks difficulty: {exception.Message}"));
                    }, TaskContinuationOptions.OnlyOnFaulted);
                }
                catch (Exception exception)
                {
                    postError($"Could not export Sticks difficulty: {exception.Message}");
                }
            }, new[] { typeof(SongSelect), typeof(MainMenu) });
        }

        private void postError(string message) => notifications?.Post(new SimpleErrorNotification { Text = message });
    }
}
