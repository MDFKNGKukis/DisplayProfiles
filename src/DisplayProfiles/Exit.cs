using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    bool exitPending, exitConfirmed, sessionEnding;

    void SessionEnding(object? sender, SessionEndingCancelEventArgs e) => sessionEnding = !e.Cancel;

    void ClosingShell(CancelEventArgs e, bool confirmExit)
    {
        if (!sessionEnding)
        {
            if (exitPending) { e.Cancel = true; return; }
            if (writing)
            {
                e.Cancel = true;
                Warn(Lang.Tr("Wait for verification to finish before quitting."));
                return;
            }
            bool ask = confirmExit && !prefs.SkipExitWarning;
            if (!exitConfirmed && (ask || live != null))
            {
                e.Cancel = true;
                RequestExit(ask);
                return;
            }
        }
        closed = true;
        updateRequest?.Cancel();
        operation?.Cancel();
        liveStop?.Cancel();
        topology.Stop();
        automation?.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Icon?.Dispose();
        tray.Dispose();
    }

    // An update already asked the user to restart. A confirmed exit also comes
    // through Closing a second time, after the temporary preview was restored.
    void CloseConfirmed()
    {
        exitConfirmed = true;
        try { Close(); }
        finally { exitConfirmed = false; }
    }

    async void RequestExit(bool ask)
    {
        exitPending = true;
        try
        {
            // WPF does not allow hiding or closing a window during its Closing event.
            await Task.Yield();
            if (closed || writing || (ask && !AskToQuit())) return;
            if (closed || writing) return;
            if (live != null && !await FinishLive()) return;
        }
        finally { exitPending = false; }
        if (!closed) CloseConfirmed();
    }

    bool AskToQuit()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized;
        var dialog = new Window
        {
            Title = Lang.Tr("Exit") + " · Display Profiles", Icon = Icon, FontSize = 14,
            WindowStartupLocation = visible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = !visible, ResizeMode = ResizeMode.NoResize, Width = 472,
            SizeToContent = SizeToContent.Height, Background = Paint("Surface"), Foreground = Paint(White)
        };
        if (visible) dialog.Owner = this;
        ApplyTypography(dialog);
        dialog.Resources.MergedDictionaries.Add(Resources);
        dialog.SourceInitialized += (_, _) => SetTitleBar(dialog);

        var panel = Stack(
            Text(Lang.Tr("Quit Display Profiles?"), 22, White, true, 10),
            Text(Lang.Tr("Quitting stops automatic profile switching and global shortcuts until you reopen the app. Your games stay open."), 14, White, false, 10));
        if (editing)
            panel.Children.Add(Text(Lang.Tr("Rules stay paused while editing. Quitting discards unsaved changes."), 14, Yellow, false, 10));
        else if (compareA != null)
            panel.Children.Add(Text(Lang.Tr("Rules stay paused during diagnostics."), 14, Yellow, false, 10));
        else if (visible)
            panel.Children.Add(Text(Lang.Tr("Minimize instead to keep your rules and shortcuts active."), 14, Muted, false, 10));
        if (lastAutomatic != null)
            panel.Children.Add(Text(Lang.Tr("If you quit, the current rule will not restore your previous settings."), 14, Yellow, false, 10));
        var remember = Check(Lang.Tr("Don't show this again"), false);
        panel.Children.Add(remember);
        var hint = Text(Lang.Tr("Next time, closing the window will quit without asking."), 13, Muted);
        hint.Visibility = Visibility.Collapsed;
        remember.Checked += (_, _) => hint.Visibility = Visibility.Visible;
        remember.Unchecked += (_, _) => hint.Visibility = Visibility.Collapsed;
        panel.Children.Add(hint);
        panel.Children.Add(Divider());
        bool quit = false;
        var cancel = Btn(Lang.Tr("Cancel"), () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var exit = Btn(Lang.Tr("Exit"), () => { quit = true; dialog.DialogResult = true; });
        var minimize = Btn(visible ? Lang.Tr("Minimize") : Lang.Tr("Keep running"), () => dialog.DialogResult = true, true);
        minimize.IsDefault = true;
        var actions = Actions(cancel, exit, minimize);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(actions);
        dialog.Content = new System.Windows.Controls.Border { Child = panel, Padding = new Thickness(24, 22, 24, 16) };

        if (dialog.ShowDialog() != true || closed) return false;
        if (remember.IsChecked == true)
        {
            prefs.SkipExitWarning = true;
            try { Save(); }
            catch (Exception ex) { prefs.SkipExitWarning = false; Warn(ex.Message); return false; }
            if (page == 4 && !editing) Draw();
        }
        if (!quit && visible) WindowState = WindowState.Minimized;
        return quit;
    }
}
