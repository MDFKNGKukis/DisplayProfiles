using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    bool pendingRule;
    AppRule? pendingWinner;
    Snapshot? beforeRules;
    Profile? previousProfile, lastAutomatic;
    readonly Dictionary<int,int> ruleColors=new();
    int? ruleVibrance, rulePanel;
    readonly HashSet<byte> ruleCodes = [];
    bool restoreDefault;
    static readonly string[] shortcutActions = ["profile", "next", "previous", "default"];
    static readonly string[] shortcutLabels = [Lang.Tr("Apply a profile"), Lang.Tr("Next profile"), Lang.Tr("Previous profile"), Lang.Tr("Default profile")];

    Profile? ByProfileId(string id) => prefs.Profiles.FirstOrDefault(p => p.Id == id);
    void LogRules()
    {
        string state = !prefs.Auto || prefs.Rules.Count == 0 ? Lang.Tr("off") :
            RulesReady ? Lang.Tr("on") : Lang.Tr("waiting for display");
        Program.Log(Lang.Format($"Rules {state} · {prefs.Rules.Count} configured."), dataRoot);
    }

    void Hotkey(HotkeyBinding binding)
    {
        if (closed || suspended || busy || compareA != null) return;
        Profile? choice;
        if (binding.Action is "previous" or "next")
        {
            var available = prefs.Profiles.Where(Usable).ToList();
            int count = available.Count;
            if (count == 0) { Warn(Lang.Tr("No profiles available for this display.")); return; }
            int index = available.FindIndex(p => p.Id == active?.Id);
            choice = binding.Action == "next" ? available[(index + 1) % count]
                : available[index < 0 ? count - 1 : (index + count - 1) % count];
        }
        else if (binding.Action == "profile") choice = ByProfileId(binding.ProfileId);
        else if (binding.Action == "default") choice = ByProfileId(prefs.DefaultId);
        else return;
        if (choice == null) { Warn(Lang.Tr("This shortcut needs an available profile. Check Rules & shortcuts.")); return; }
        Apply(choice);
    }

    void EndRuleSession()
    {
        beforeRules = null;
        previousProfile = lastAutomatic = null;
        ruleColors.Clear();
        ruleVibrance = rulePanel = null;
        ruleCodes.Clear();
        restoreDefault = false;
    }

    void RuleChanged(AppRule? winner)
    {
        if (closed) return;
        if (busy || compareA != null || topology.IsEnabled ||
            MissingRuleReading(lastAutomatic) || winner != null && MissingRuleReading(ByProfileId(winner.ProfileId)))
        {
            // Coalesce transitions, including a null winner when the last game exits.
            pendingRule = true;
            pendingWinner = winner;
            return;
        }
        pendingRule = false;
        pendingWinner = null;
        if (winner != null && (!prefs.Auto || !prefs.Rules.Contains(winner))) return;
        if (suspended || snap == null || !snap.Monitor.Unique || snap.Monitor.Id != target?.Id)
        {
            EndRuleSession();
            if (winner != null) Warn(Lang.Tr("Rule skipped. No identified display available."));
            return;
        }
        // Failed applications and manual overrides must never trigger automatic retries.
        if (lastAutomatic != null && (!ReferenceEquals(active, lastAutomatic) || beforeRules?.Monitor.Id != snap.Monitor.Id))
        {
            EndRuleSession();
            if (winner == null || active == null) return;
        }
        if (winner != null)
        {
            var profile = ByProfileId(winner.ProfileId);
            Program.Log(Lang.Format($"Rule detected · {winner.Exe} → {profile?.Name ?? Lang.Tr("no profile")}"), dataRoot);
            if (profile == null || !Usable(profile))
            {
                Warn(Lang.Format($"Rule skipped for {winner.Exe}. The profile is unavailable on this display."));
                return;
            }
            if (beforeRules == null)
            {
                beforeRules = snap;
                previousProfile = active == null ? null : ByProfileId(active.Id);
            }
            var effective=profile.ForDisplay(snap.Monitor);
            foreach(int key in effective.Colors.Keys)
                if(snap.Colors.TryGetValue(key,out var reading))ruleColors.TryAdd(key,reading.Value);
            ruleCodes.UnionWith(effective.Values.Keys);
            restoreDefault = winner.RestoreDefault;
            lastAutomatic = profile;
            Apply(profile);
            return;
        }

        if (beforeRules == null) return;
        Profile? restore = restoreDefault ? ByProfileId(prefs.DefaultId) : previousProfile;
        bool fromSnapshot = !restoreDefault && previousProfile == null;
        // A default or previous profile can omit DDC controls changed by a game.
        // Fill only missing settings from the pre-game snapshot, never edit a saved profile.
        if (ruleCodes.Count > 0 && (restore != null || fromSnapshot))
        {
            Dictionary<byte, uint> values = new(restore?.Values ?? []);
            foreach (byte code in ruleCodes)
                if (beforeRules.Find(code)?.Value is uint n) values.TryAdd(code, n);
            if (values.Count > (restore?.Values.Count ?? 0))
            {
                restore = new Profile
                {
                    Id = restore?.Id ?? Guid.NewGuid().ToString("N"),
                    Name = restore?.Name ?? Lang.Tr("Previous settings"),
                    MonitorId = restore?.MonitorId ?? beforeRules.Monitor.Id,
                    Values = values, Colors = new(restore?.Colors ?? []),
                    DigitalVibrance = restore?.DigitalVibrance, PanelBrightness = restore?.PanelBrightness
                };
            }
        }
        // An explicit desktop value takes priority. A legacy profile remains unchanged on disk.
        if ((ruleColors.Count>0 || ruleVibrance.HasValue || rulePanel.HasValue) && (restore != null || fromSnapshot))
        {
            restore = new Profile
            {
                Id = restore?.Id ?? Guid.NewGuid().ToString("N"), Name = restore?.Name ?? Lang.Tr("Previous settings"),
                MonitorId = restore?.MonitorId ?? beforeRules.Monitor.Id,
                Colors=new(restore?.Colors??[]),
                Values = restore == null ? [] : new(restore.Values),
                DigitalVibrance = restore?.DigitalVibrance ?? ruleVibrance,
                PanelBrightness = restoreDefault ? restore?.PanelBrightness ?? rulePanel : rulePanel ?? restore?.PanelBrightness
            };
        }
        if(restore!=null)foreach(var pair in ruleColors)restore.Colors.TryAdd(pair.Key,pair.Value);
        if (MissingRuleReading(restore))
        {
            pendingRule = true;
            pendingWinner = null;
            Warn(Lang.Tr("A reading is missing for desktop restoration. Refresh the display."));
            return;
        }
        EndRuleSession();
        if (restore == null || !Usable(restore))
        {
            Warn(Lang.Tr("Could not restore the profile. Check your default and display compatibility."));
            return;
        }
        Program.Log(Lang.Format($"Rule ended · restoring {restore.Name}"), dataRoot);
        Apply(restore, fromSnapshot);
    }

    string? ChangeRules(bool enabled, List<AppRule> rules)
    {
        enabled &= rules.Count != 0;
        if (enabled && rules.Any(r => r.RestoreDefault && ByProfileId(prefs.DefaultId)?.MonitorId != ByProfileId(r.ProfileId)?.MonitorId))
            return Lang.Tr("Choose a default profile for the same display as the rule.");
        if (automation.SetRules(enabled, rules) is string problem) return problem;
        var previous = (prefs.Auto, prefs.Rules);
        (prefs.Auto, prefs.Rules) = (enabled, rules);
        try { Save(); }
        catch (Exception e)
        {
            (prefs.Auto, prefs.Rules) = previous;
            automation.SetRules(prefs.Auto, prefs.Rules);
            return Lang.Tr("Could not save rules. ") + e.Message;
        }
        LogRules();
        return null;
    }

    string? ChangeShortcuts(List<HotkeyBinding> bindings)
    {
        if (automation.SetHotkeys(bindings) is string problem) return problem;
        var previous = prefs.Keys;
        prefs.Keys = bindings;
        try { Save(); }
        catch (Exception e)
        {
            prefs.Keys = previous;
            automation.SetHotkeys(previous);
            return Lang.Tr("Could not save shortcuts. ") + e.Message;
        }
        return null;
    }

    void AutomationPage()
    {
        var toggle = Check(Lang.Tr("Enable rules"), prefs.Auto, enabled =>
        {
            if (ChangeRules(enabled, prefs.Rules) is string problem) Warn(problem);
            Draw();
        });
        toggle.IsEnabled = prefs.Rules.Count != 0;
        var all = prefs.Profiles;
        string[] options = [Lang.Tr("No default"), .. all.Select(p => p.Name + (p.MonitorId == prefs.Monitor ? "" : Lang.Tr(" · different display")))];
        var preset = Choose(options, 236, all.FindIndex(p => p.Id == prefs.DefaultId) + 1);
        AutomationProperties.SetName(preset, Lang.Tr("Default profile"));
        preset.SelectionChanged += (_, _) =>
        {
            if (preset.SelectedIndex < 0) return;
            var old = prefs.DefaultId;
            var selected = preset.SelectedIndex == 0 ? null : all[preset.SelectedIndex - 1];
            if (prefs.Rules.Any(r => r.RestoreDefault && ByProfileId(r.ProfileId)?.MonitorId != selected?.MonitorId)
                || (selected == null && prefs.Keys.Any(k => k.Action == "default")))
                Warn(Lang.Tr("The default is in use. Change the associated rules or shortcuts first."));
            else
            {
                prefs.DefaultId = selected?.Id ?? "";
                try { Save(); } catch (Exception e) { prefs.DefaultId = old; Warn(e.Message); }
            }
            Draw();
        };
        string state = prefs.Rules.Count == 0 ? Lang.Tr("Automatic switching") :
            !prefs.Auto ? Lang.Tr("Rules disabled") :
            !RulesReady ? Lang.Tr("Waiting for display") : Lang.Tr("Rules enabled");
        string hint = prefs.Rules.Count == 0 ? Lang.Tr("Add a game rule and enable automatic switching.") :
            !prefs.Auto ? Lang.Tr("Rules saved. Select “Enable rules” to use them.") :
            !RulesReady ? Lang.Tr("Detection will resume once the display and its controls are confirmed.") :
            automation.Detected is AppRule detected ? Lang.Format($"Detected · {detected.Exe}") :
            Lang.Tr("Waiting for a game. Two consecutive detections are required.");
        Add(Card(Stack(
            Row(Stack(Text(state, 16, prefs.Rules.Count == 0 ? White : prefs.Auto && RulesReady ? Green : Yellow, true, 4),
                Text(hint, 13, Muted, false, 16)), toggle),
            Row(Text(Lang.Tr("Default profile"), 14, White, true), preset))));

        bool available = all.Any(p => p.MonitorId == prefs.Monitor);
        if (!available) Add(Card(Row(Text(Lang.Tr("Save a profile for this display to use it with a game."), 13, Muted),
            Btn(Lang.Tr("Go to My profiles"), () => Navigate(1))), 14));
        var addRule = Btn(Lang.Tr("Add rule"), () => EditAppRule(-1), true, "\uE710");
        addRule.IsEnabled = available;
        Add(Row(Subtitle(Lang.Tr("Games & apps")), addRule),
            Hint(Lang.Tr("Highest priority wins. The foreground window breaks a tie.")));
        if (prefs.Rules.Count == 0)
            Add(Card(Row(Text(Lang.Tr("Choose the game's executable, its profile and what to restore on exit."), 13, Muted),
                Glyph("\uE7FC", Muted, 20)), 16));
        foreach (var (rule, index) in prefs.Rules.Select((r, i) => (r, i)))
        {
            var profile = ByProfileId(rule.ProfileId);
            string trigger = rule.ForegroundOnly ? Lang.Tr("Foreground") : Lang.Tr("Running");
            string restore = rule.RestoreDefault ? Lang.Format($"Return to {ByProfileId(prefs.DefaultId)?.Name ?? Lang.Tr("default")}") : Lang.Tr("Previous state");
            var details = Stack(Text(rule.Exe, 14, White, true, 3),
                Text(profile?.Name ?? Lang.Tr("Deleted profile"), 13, profile != null && Usable(profile) ? Accent : Yellow, true, 3),
                Text(Lang.Format($"{trigger}  ·  Priority {rule.Priority}  ·  {restore}"), 12, Muted));
            Add(Card(Row(details, Actions(Btn(Lang.Tr("Edit"), () => EditAppRule(index)), Btn(Lang.Tr("Remove"), () =>
            {
                if (!ConfirmAutomation(Lang.Format($"Remove the rule for {rule.Exe}?"))) return;
                var list = prefs.Rules.ToList();
                list.RemoveAt(index);
                if (ChangeRules(prefs.Auto, list) is string problem) Warn(problem);
                Draw();
            }))), 14));
        }
        var addKey = Btn(Lang.Tr("Add shortcut"), () => EditShortcut(-1), false, "\uE765");
        addKey.IsEnabled = available;
        Add(Row(Subtitle(Lang.Tr("Global shortcuts")), addKey), Hint(Lang.Tr("Shortcuts work while the app is minimized, even when rules are off.")));
        if (prefs.Keys.Count == 0) Add(Card(Text(Lang.Tr("Choose a key combination to apply a profile or cycle through available profiles."), 13, Muted), 16));
        foreach (var (key, index) in prefs.Keys.Select((k, i) => (k, i)))
        {
            int action = Array.IndexOf(shortcutActions, key.Action);
            string label = key.Action == "profile" ? ByProfileId(key.ProfileId)?.Name ?? Lang.Tr("Deleted profile")
                : action >= 0 ? shortcutLabels[action] : Lang.Tr("Unknown action");
            var details = Stack(Text(key.Gesture, 14, Accent, true, 3), Text(label, 13, Muted));
            Add(Card(Row(details, Actions(Btn(Lang.Tr("Edit"), () => EditShortcut(index)), Btn(Lang.Tr("Remove"), () =>
            {
                if (!ConfirmAutomation(Lang.Format($"Remove the shortcut {key.Gesture}?"))) return;
                var list = prefs.Keys.ToList();
                list.RemoveAt(index);
                if (ChangeShortcuts(list) is string problem) Warn(problem);
                Draw();
            }))), 14));
        }
    }

    bool ConfirmAutomation(string message) => MessageBox.Show(this, message, "Display Profiles",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    static StackPanel AutoField(string name, FrameworkElement input)
    {
        AutomationProperties.SetName(input, name);
        var block = Stack(Text(name, 13, White, true, 6), input);
        block.Margin = new Thickness(0, 0, 0, 14);
        return block;
    }

    ComboBox RuleProfiles(string? id)
    {
        var list = prefs.Profiles.Where(p => p.MonitorId == prefs.Monitor || p.Id == id).ToList();
        return Choose(list, 410, id == null ? 0 : list.FindIndex(p => p.Id == id));
    }

    void EditAppRule(int index)
    {
        AppRule? rule = index < 0 ? null : prefs.Rules[index];
        var exe = Field(rule?.Exe ?? "", 302, 259);
        AutomationProperties.SetName(exe, Lang.Tr("Executable"));
        var browse = Btn(Lang.Tr("Browse"), () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog
            {
                Title = Lang.Tr("Choose a game or app"), Filter = Lang.Tr("Windows applications (*.exe)|*.exe"),
                DefaultExt = ".exe", CheckFileExists = true, RestoreDirectory = true
            };
            if (open.ShowDialog(Window.GetWindow(exe)) == true) exe.Text = Path.GetFileName(open.FileName);
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        var profile = RuleProfiles(rule?.ProfileId);
        var condition = Choose(new[] { Lang.Tr("While running"), Lang.Tr("Foreground only") }, 285, rule?.ForegroundOnly == true ? 1 : 0);
        var priority = Field((rule?.Priority ?? 1).ToString(), 108, 11);
        var restore = Choose(new[] { Lang.Tr("Previous profile or settings"), Lang.Tr("Default profile") }, 410, rule?.RestoreDefault == true ? 1 : 0);
        var body = Stack(AutoField(Lang.Tr("Executable (.exe)"), Line(exe, browse)),
            Hint(Lang.Tr("Only the file name is matched. The path is never saved.")),
            AutoField(Lang.Tr("Profile"), profile), Row(AutoField(Lang.Tr("Trigger"), condition), AutoField(Lang.Tr("Priority"), priority)),
            AutoField(Lang.Tr("When all rules stop matching"), restore));
        var enableNow = Check(Lang.Tr("Enable rules on save"), false);
        if (!prefs.Auto)
        {
            body.Children.Add(Text(Lang.Tr("Rules are disabled."), 13, Yellow, true, 3));
            body.Children.Add(enableNow);
        }
        AutomationDialog(rule == null ? Lang.Tr("Add rule") : Lang.Tr("Edit rule"), body, exe, () =>
        {
            if (profile.SelectedItem is not Profile p) return Lang.Tr("Choose a profile for this game or app.");
            if (!int.TryParse(priority.Text, out int rank)) return Lang.Tr("Priority must be a whole number.");
            var update = new AppRule { Exe = exe.Text.Trim(), ProfileId = p.Id, ForegroundOnly = condition.SelectedIndex == 1,
                Priority = rank, RestoreDefault = restore.SelectedIndex == 1 };
            if (update.RestoreDefault && ByProfileId(prefs.DefaultId)?.MonitorId != p.MonitorId)
                return Lang.Tr("Choose a default profile for the same display in Rules & shortcuts first.");
            if (prefs.Rules.Where((_, i) => i != index).Any(r => r.Exe.Equals(update.Exe, StringComparison.OrdinalIgnoreCase)
                && r.ForegroundOnly == update.ForegroundOnly))
                return Lang.Tr("A rule already uses this executable and trigger.");
            var list = prefs.Rules.ToList();
            if (index < 0) list.Add(update); else list[index] = update;
            return ChangeRules(prefs.Auto || enableNow.IsChecked == true, list);
        });
    }

    void EditShortcut(int index)
    {
        HotkeyBinding? key = index < 0 ? null : prefs.Keys[index];
        var gesture = Field(key?.Gesture ?? "", 410, 48);
        gesture.PreviewKeyDown += (_, e) =>
        {
            var mods = Keyboard.Modifiers;
            var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 || mods.HasFlag(ModifierKeys.Windows)
                || pressed is not (>= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F24 or >= Key.NumPad0 and <= Key.NumPad9))
                return;
            if (mods == ModifierKeys.Control && pressed == Key.V) return;
            e.Handled = true;
            gesture.Text = (mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "")
                + (mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "")
                + (pressed is >= Key.D0 and <= Key.D9 ? ((int)pressed - (int)Key.D0).ToString() : pressed.ToString());
            gesture.CaretIndex = gesture.Text.Length;
        };
        var action = Choose(shortcutLabels, 410, Math.Max(0, Array.IndexOf(shortcutActions, key?.Action ?? "profile")));
        var profile = RuleProfiles(string.IsNullOrEmpty(key?.ProfileId) ? null : key.ProfileId);
        var field = AutoField(Lang.Tr("Profile"), profile);
        field.Visibility = action.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        action.SelectionChanged += (_, _) => field.Visibility = action.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        var body = Stack(AutoField(Lang.Tr("Key combination"), gesture),
            Hint(Lang.Tr("Press the keys or type a combination like Ctrl+Alt+F7. Windows reserves F12.")),
            AutoField(Lang.Tr("Action"), action), field);
        AutomationDialog(key == null ? Lang.Tr("Add shortcut") : Lang.Tr("Edit shortcut"), body, gesture, () =>
        {
            if (action.SelectedIndex == 0 && profile.SelectedItem == null) return Lang.Tr("Select a profile.");
            if (action.SelectedIndex == 3 && ByProfileId(prefs.DefaultId) == null) return Lang.Tr("Choose a default profile first.");
            var update = new HotkeyBinding { Gesture = gesture.Text.Trim(), Action = shortcutActions[action.SelectedIndex],
                ProfileId = action.SelectedIndex == 0 ? ((Profile)profile.SelectedItem!).Id : "" };
            var list = prefs.Keys.ToList();
            if (index < 0) list.Add(update); else list[index] = update;
            return ChangeShortcuts(list);
        });
    }

    void AutomationDialog(string title, StackPanel fields, TextBox initial, Func<string?> save)
    {
        var dialog = new Window
        {
            Owner = this, Title = title, Icon = Icon, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Width = 486, SizeToContent = SizeToContent.Height,
            FontFamily = FontFamily, FontSize = 14, Background = Paint("Sidebar"), Foreground = Paint(White),
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40)
        };
        dialog.Resources.MergedDictionaries.Add(Resources);
        dialog.SourceInitialized += (_, _) =>
        {
            SetTitleBar(dialog);
        };
        dialog.Loaded += (_, _) => { initial.Focus(); initial.SelectAll(); };
        var error = Text("", 13, Yellow, false, 12);
        error.Visibility = Visibility.Collapsed;
        var cancel = Btn(Lang.Tr("Cancel"), () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var apply = Btn(Lang.Tr("Save"), () =>
        {
            if (save() is string issue) { error.Text = issue; error.Visibility = Visibility.Visible; }
            else dialog.DialogResult = true;
        }, true);
        apply.IsDefault = true;
        var actions = Actions(cancel, apply);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var content = Stack(fields, error, actions);
        content.Margin = new Thickness(24, 24, 24, 18);
        dialog.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        automation.Pause();
        try { if (dialog.ShowDialog() == true) Draw(); }
        finally { if (!closed && compareA == null) automation.Resume(); }
    }

    void Settings()
    {
        UIElement Option(string title, string help, bool value, Action<bool> change)
        {
            var check = Check(value ? Lang.Tr("Yes") : "No", value, next =>
            {
                change(next);
                Draw();
            });
            check.MinWidth = 55;
            AutomationProperties.SetName(check, title);
            var row = Row(Stack(Text(title, 14, White, true, 4), Text(help, 13, Muted)), check);
            row.Margin = new Thickness(0, 8, 0, 10);
            return row;
        }
        void Persist(bool next, Action<bool> assign)
        {
            assign(next);
            try { Save(); }
            catch (Exception e) { assign(!next); Warn(e.Message); }
        }
        Appearance();
        Add(Subtitle(Lang.Tr("Startup & system tray")),
            Card(Stack(
                Option(Lang.Tr("Start with Windows"), Lang.Tr("Open Display Profiles in the system tray when you sign in."), StartupService.IsEnabled, next =>
                {
                    if (!ConfirmAutomation(next ? Lang.Tr("Create a shortcut in your Startup folder to launch Display Profiles with Windows?")
                        : Lang.Tr("Remove the Display Profiles shortcut from your Startup folder?"))) return;
                    if (StartupService.SetEnabled(next) is string error) Warn(error);
                }),
                Option(Lang.Tr("Minimize to tray"), Lang.Tr("Double-click the tray icon to open the app."), prefs.Tray,
                    next => Persist(next, value => prefs.Tray = value)),
                Option(Lang.Tr("Notifications"), Lang.Tr("Show profile changes and issues while the window is hidden."), prefs.Notifications,
                    next => Persist(next, value => prefs.Notifications = value)))),
            Subtitle(Lang.Tr("Layout & motion")),
            Card(Stack(
                Option(Lang.Tr("Compact view"), Lang.Tr("Reduce spacing between controls."), prefs.Compact,
                    next => Persist(next, value => prefs.Compact = value)),
                Option(Lang.Tr("Smooth transitions"), Lang.Tr("Gradually adjust built-in brightness and SDR color on supported profiles. Other settings change once."), prefs.Smooth,
                    next => Persist(next, value => prefs.Smooth = value)),
                Option(Lang.Tr("Animations"), Lang.Tr("Animate navigation when Windows allows motion."), prefs.Motion,
                    next => Persist(next, value => prefs.Motion = value)))));

        Add(
            Subtitle(Lang.Tr("Application")),
            Card(Row(Stack(Text("Display Profiles", 15, White, true, 4),
                Text(Lang.Tr("Quitting stops rules and releases global shortcuts."), 13, Muted)),
                Btn(Lang.Tr("Quit Display Profiles"), Close, false, "\uE7E8"))));
    }
}
