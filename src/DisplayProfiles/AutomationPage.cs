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
    static readonly string[] shortcutLabels = ["Aplicar un perfil", "Perfil siguiente", "Perfil anterior", "Perfil predeterminado"];

    Profile? ByProfileId(string id) => prefs.Profiles.FirstOrDefault(p => p.Id == id);
    void LogRules()
    {
        string state = !prefs.Auto || prefs.Rules.Count == 0 ? "desactivadas" :
            RulesReady ? "activadas" : "en espera de pantalla";
        Program.Log($"Reglas {state} · {prefs.Rules.Count} configuradas.", dataRoot);
    }

    void Hotkey(HotkeyBinding binding)
    {
        if (closed || suspended || busy || compareA != null) return;
        Profile? choice;
        if (binding.Action is "previous" or "next")
        {
            var available = prefs.Profiles.Where(Usable).ToList();
            int count = available.Count;
            if (count == 0) { Warn("No hay perfiles disponibles para esta pantalla."); return; }
            int index = available.FindIndex(p => p.Id == active?.Id);
            choice = binding.Action == "next" ? available[(index + 1) % count]
                : available[index < 0 ? count - 1 : (index + count - 1) % count];
        }
        else if (binding.Action == "profile") choice = ByProfileId(binding.ProfileId);
        else if (binding.Action == "default") choice = ByProfileId(prefs.DefaultId);
        else return;
        if (choice == null) { Warn("El atajo requiere un perfil disponible. Revisa Reglas y atajos."); return; }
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
            if (winner != null) Warn("Regla omitida. No hay una pantalla identificada y disponible.");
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
            Program.Log($"Regla detectada · {winner.Exe} → {profile?.Name ?? "sin perfil"}", dataRoot);
            if (profile == null || !Usable(profile))
            {
                Warn($"Regla omitida para {winner.Exe}. El perfil no está disponible en esta pantalla.");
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
        if (!restoreDefault)
        {
            // A partial desktop profile can omit a control changed by a rule.
            // Recover those extras from the pre-game snapshot without editing the saved profile.
            Dictionary<byte, uint> values = previousProfile == null ? [] : new(previousProfile.Values);
            foreach (byte code in ruleCodes)
            {

                if (beforeRules.Find(code)?.Value is uint n) values.TryAdd(code, n);
            }
            if (values.Count > (previousProfile?.Values.Count ?? 0))
            {
                restore = new Profile { Name = previousProfile?.Name ?? "Ajustes anteriores",
                    MonitorId = beforeRules.Monitor.Id, Values = values, Colors=new(previousProfile?.Colors??[]), DigitalVibrance = previousProfile?.DigitalVibrance,
                    PanelBrightness = previousProfile?.PanelBrightness };
                if (previousProfile != null) restore.Id = previousProfile.Id;
            }
        }
        // An explicit desktop value takes priority. A legacy profile remains unchanged on disk.
        if ((ruleColors.Count>0 || ruleVibrance.HasValue || rulePanel.HasValue) && (restore != null || fromSnapshot))
        {
            restore = new Profile
            {
                Id = restore?.Id ?? Guid.NewGuid().ToString("N"), Name = restore?.Name ?? "Ajustes anteriores",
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
            Warn("Falta una lectura para volver al escritorio. Actualiza la pantalla.");
            return;
        }
        EndRuleSession();
        if (restore == null || !Usable(restore))
        {
            Warn("No se pudo restaurar el perfil. Revisa el predeterminado y la compatibilidad del monitor.");
            return;
        }
        Program.Log($"Fin de la regla · restaurando {restore.Name}", dataRoot);
        Apply(restore, fromSnapshot);
    }

    string? ChangeRules(bool enabled, List<AppRule> rules)
    {
        enabled &= rules.Count != 0;
        if (enabled && rules.Any(r => r.RestoreDefault && ByProfileId(prefs.DefaultId)?.MonitorId != ByProfileId(r.ProfileId)?.MonitorId))
            return "Elige un perfil predeterminado de la misma pantalla que la regla.";
        if (automation.SetRules(enabled, rules) is string problem) return problem;
        var previous = (prefs.Auto, prefs.Rules);
        (prefs.Auto, prefs.Rules) = (enabled, rules);
        try { Save(); }
        catch (Exception e)
        {
            (prefs.Auto, prefs.Rules) = previous;
            automation.SetRules(prefs.Auto, prefs.Rules);
            return "No se guardaron las reglas. " + e.Message;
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
            return "No se guardaron los atajos. " + e.Message;
        }
        return null;
    }

    void AutomationPage()
    {
        var toggle = Check("Activar reglas", prefs.Auto, enabled =>
        {
            if (ChangeRules(enabled, prefs.Rules) is string problem) Warn(problem);
            Draw();
        });
        toggle.IsEnabled = prefs.Rules.Count != 0;
        var all = prefs.Profiles;
        string[] options = ["Sin predeterminado", .. all.Select(p => p.Name + (p.MonitorId == prefs.Monitor ? "" : " · otra pantalla"))];
        var preset = Choose(options, 236, all.FindIndex(p => p.Id == prefs.DefaultId) + 1);
        AutomationProperties.SetName(preset, "Perfil predeterminado");
        preset.SelectionChanged += (_, _) =>
        {
            if (preset.SelectedIndex < 0) return;
            var old = prefs.DefaultId;
            var selected = preset.SelectedIndex == 0 ? null : all[preset.SelectedIndex - 1];
            if (prefs.Rules.Any(r => r.RestoreDefault && ByProfileId(r.ProfileId)?.MonitorId != selected?.MonitorId)
                || (selected == null && prefs.Keys.Any(k => k.Action == "default")))
                Warn("El predeterminado está en uso. Cambia antes la restauración de las reglas o los atajos.");
            else
            {
                prefs.DefaultId = selected?.Id ?? "";
                try { Save(); } catch (Exception e) { prefs.DefaultId = old; Warn(e.Message); }
            }
            Draw();
        };
        string state = prefs.Rules.Count == 0 ? "Cambio por aplicación" :
            !prefs.Auto ? "Reglas desactivadas" :
            !RulesReady ? "Esperando al monitor" : "Reglas activas";
        string hint = prefs.Rules.Count == 0 ? "Añade una regla y activa el cambio automático." :
            !prefs.Auto ? "Las reglas están guardadas. Marca «Activar reglas» para usarlas." :
            !RulesReady ? "La detección se reanudará al confirmar la pantalla y sus controles." :
            automation.Detected is AppRule detected ? $"Detectado · {detected.Exe}" :
            "Esperando una aplicación. Se requieren dos detecciones consecutivas.";
        Add(Card(Stack(
            Row(Stack(Text(state, 16, prefs.Rules.Count == 0 ? White : prefs.Auto && RulesReady ? Green : Yellow, true, 4),
                Text(hint, 13, Muted, false, 16)), toggle),
            Row(Text("Perfil predeterminado", 14, White, true), preset))));

        bool available = all.Any(p => p.MonitorId == prefs.Monitor);
        if (!available) Add(Card(Row(Text("Guarda un perfil de esta pantalla para asociarlo a una aplicación.", 13, Muted),
            Btn("Ir a Mis perfiles", () => Navigate(1))), 14));
        var addRule = Btn("Añadir regla", () => EditAppRule(-1), true, "\uE710");
        addRule.IsEnabled = available;
        Add(Row(Subtitle("Aplicaciones"), addRule),
            Hint("Gana la prioridad más alta. En caso de empate se prefiere la ventana en primer plano."));
        if (prefs.Rules.Count == 0)
            Add(Card(Row(Text("Asocia el ejecutable del juego con su perfil y elige qué restaurar al salir.", 13, Muted),
                Glyph("\uE7FC", Muted, 20)), 16));
        foreach (var (rule, index) in prefs.Rules.Select((r, i) => (r, i)))
        {
            var profile = ByProfileId(rule.ProfileId);
            string trigger = rule.ForegroundOnly ? "Primer plano" : "En ejecución";
            string restore = rule.RestoreDefault ? $"Volver a {ByProfileId(prefs.DefaultId)?.Name ?? "predeterminado"}" : "Estado anterior";
            var details = Stack(Text(rule.Exe, 14, White, true, 3),
                Text(profile?.Name ?? "Perfil eliminado", 13, profile != null && Usable(profile) ? Accent : Yellow, true, 3),
                Text($"{trigger}  ·  Prioridad {rule.Priority}  ·  {restore}", 12, Muted));
            Add(Card(Row(details, Actions(Btn("Editar", () => EditAppRule(index)), Btn("Quitar", () =>
            {
                if (!ConfirmAutomation($"¿Quitar la regla de {rule.Exe}?")) return;
                var list = prefs.Rules.ToList();
                list.RemoveAt(index);
                if (ChangeRules(prefs.Auto, list) is string problem) Warn(problem);
                Draw();
            }))), 14));
        }
        var addKey = Btn("Añadir atajo", () => EditShortcut(-1), false, "\uE765");
        addKey.IsEnabled = available;
        Add(Row(Subtitle("Atajos globales"), addKey), Hint("Los atajos funcionan con la aplicación minimizada y son independientes de las reglas."));
        if (prefs.Keys.Count == 0) Add(Card(Text("Puedes elegir una combinación para aplicar un perfil o recorrer los disponibles.", 13, Muted), 16));
        foreach (var (key, index) in prefs.Keys.Select((k, i) => (k, i)))
        {
            int action = Array.IndexOf(shortcutActions, key.Action);
            string label = key.Action == "profile" ? ByProfileId(key.ProfileId)?.Name ?? "Perfil eliminado"
                : action >= 0 ? shortcutLabels[action] : "Acción desconocida";
            var details = Stack(Text(key.Gesture, 14, Accent, true, 3), Text(label, 13, Muted));
            Add(Card(Row(details, Actions(Btn("Editar", () => EditShortcut(index)), Btn("Quitar", () =>
            {
                if (!ConfirmAutomation($"¿Quitar el atajo {key.Gesture}?")) return;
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
        AutomationProperties.SetName(exe, "Ejecutable");
        var browse = Btn("Examinar", () =>
        {
            var open = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Elegir aplicación", Filter = "Aplicaciones de Windows (*.exe)|*.exe",
                DefaultExt = ".exe", CheckFileExists = true, RestoreDirectory = true
            };
            if (open.ShowDialog(Window.GetWindow(exe)) == true) exe.Text = Path.GetFileName(open.FileName);
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        var profile = RuleProfiles(rule?.ProfileId);
        var condition = Choose(new[] { "Mientras esté en ejecución", "Solo en primer plano" }, 285, rule?.ForegroundOnly == true ? 1 : 0);
        var priority = Field((rule?.Priority ?? 1).ToString(), 108, 11);
        var restore = Choose(new[] { "Perfil o ajustes anteriores", "Perfil predeterminado" }, 410, rule?.RestoreDefault == true ? 1 : 0);
        var body = Stack(AutoField("Ejecutable (.exe)", Line(exe, browse)),
            Hint("Se compara el nombre del archivo. No se guarda la ruta."),
            AutoField("Perfil", profile), Row(AutoField("Activación", condition), AutoField("Prioridad", priority)),
            AutoField("Al dejar de cumplirse todas las reglas", restore));
        var enableNow = Check("Activar las reglas al guardar", false);
        if (!prefs.Auto)
        {
            body.Children.Add(Text("Las reglas están desactivadas.", 13, Yellow, true, 3));
            body.Children.Add(enableNow);
        }
        AutomationDialog(rule == null ? "Añadir regla" : "Editar regla", body, exe, () =>
        {
            if (profile.SelectedItem is not Profile p) return "Elige un perfil para asociarlo a la aplicación.";
            if (!int.TryParse(priority.Text, out int rank)) return "La prioridad debe ser un número entero.";
            var update = new AppRule { Exe = exe.Text.Trim(), ProfileId = p.Id, ForegroundOnly = condition.SelectedIndex == 1,
                Priority = rank, RestoreDefault = restore.SelectedIndex == 1 };
            if (update.RestoreDefault && ByProfileId(prefs.DefaultId)?.MonitorId != p.MonitorId)
                return "Elige primero un perfil predeterminado de la misma pantalla en Reglas y atajos.";
            if (prefs.Rules.Where((_, i) => i != index).Any(r => r.Exe.Equals(update.Exe, StringComparison.OrdinalIgnoreCase)
                && r.ForegroundOnly == update.ForegroundOnly))
                return "Ya hay una regla para ese ejecutable con la misma activación.";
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
        var field = AutoField("Perfil", profile);
        field.Visibility = action.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        action.SelectionChanged += (_, _) => field.Visibility = action.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        var body = Stack(AutoField("Combinación de teclas", gesture),
            Hint("Pulsa la combinación o escribe, por ejemplo, Ctrl+Alt+F7. Windows reserva F12."),
            AutoField("Acción", action), field);
        AutomationDialog(key == null ? "Añadir atajo" : "Editar atajo", body, gesture, () =>
        {
            if (action.SelectedIndex == 0 && profile.SelectedItem == null) return "Selecciona un perfil.";
            if (action.SelectedIndex == 3 && ByProfileId(prefs.DefaultId) == null) return "Elige primero un perfil predeterminado.";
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
        var cancel = Btn("Cancelar", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var apply = Btn("Guardar", () =>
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
            var check = Check(value ? "Sí" : "No", value, next =>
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
        Add(Subtitle("Inicio y bandeja"),
            Card(Stack(
                Option("Iniciar con Windows", "Abre Display Profiles en la bandeja al iniciar sesión.", StartupService.IsEnabled, next =>
                {
                    if (!ConfirmAutomation(next ? "¿Crear un acceso directo en tu carpeta Inicio para abrir Display Profiles con Windows?"
                        : "¿Quitar el acceso directo de Display Profiles de tu carpeta Inicio?")) return;
                    if (StartupService.SetEnabled(next) is string error) Warn(error);
                }),
                Option("Minimizar a la bandeja", "Haz doble clic en el icono para volver a la aplicación.", prefs.Tray,
                    next => Persist(next, value => prefs.Tray = value)),
                Option("Notificaciones", "Avisa al aplicar un perfil o detectar problemas con la ventana oculta.", prefs.Notifications,
                    next => Persist(next, value => prefs.Notifications = value)))),
            Subtitle("Vista y movimiento"),
            Card(Stack(
                Option("Vista compacta", "Reduce el espacio entre los elementos de la interfaz.", prefs.Compact,
                    next => Persist(next, value => prefs.Compact = value)),
                Option("Transiciones suaves", "Cambio gradual del brillo interno y del color SDR en perfiles compatibles. Los demás controles se aplican una sola vez.", prefs.Smooth,
                    next => Persist(next, value => prefs.Smooth = value)),
                Option("Animaciones", "Suaviza la transición entre secciones si Windows permite el movimiento.", prefs.Motion,
                    next => Persist(next, value => prefs.Motion = value)))));

        Add(
            Subtitle("Aplicación"),
            Card(Row(Stack(Text("Display Profiles", 15, White, true, 4),
                Text("Al salir se detienen las reglas y se liberan los atajos globales.", 13, Muted)),
                Btn("Salir de la aplicación", Close, false, "\uE7E8"))));
    }
}
