using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace DisplayProfiles;

public sealed record AppRule
{
    public string Exe { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public bool ForegroundOnly { get; set; }
    public int Priority { get; set; }
    public bool RestoreDefault { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public BatteryRange? Battery { get; set; }
    [JsonIgnore] public string TriggerName => Battery?.Label ?? Exe;
}

public sealed record HotkeyBinding
{
    public string Gesture { get; set; } = "";
    public string Action { get; set; } = "profile";
    public string ProfileId { get; set; } = "";
}

/// <summary>Pure ranking and hysteresis. A null transition ends the whole rule session.</summary>
public sealed class RuleFilter
{
    private AppRule? _pending;
    private bool _hasPending;
    public AppRule? Active { get; private set; }

    public static AppRule? Select(IEnumerable<AppRule> rules, ISet<string> running, string? foreground)
    {
        AppRule? best=null;
        (int Priority,bool Foreground,bool Only) rank=default;
        foreach(var rule in rules)
        {
            if(rule.Battery != null)continue;
            bool focused=string.Equals(rule.Exe,foreground,StringComparison.OrdinalIgnoreCase);
            if(rule.ForegroundOnly ? !focused : !running.Contains(rule.Exe))continue;
            var next=(rule.Priority,focused,rule.ForegroundOnly);
            if(best!=null && next.CompareTo(rank)<=0)continue;
            best=rule;
            rank=next;
        }
        return best; // Equal keys keep configuration order.
    }

    public bool Observe(AppRule? winner)
    {
        if (winner == Active) { ForgetPending(); return false; }
        if (!_hasPending || _pending != winner)
        {
            _pending = winner;
            _hasPending = true;
            return false;
        }
        Active = winner;
        ForgetPending();
        return true;
    }

    public void ForgetPending() { _pending = null; _hasPending = false; }
    public void Clear() { Active = null; ForgetPending(); }
}

/// <summary>Bind to the main WPF HWND. All public calls and notifications use its UI dispatcher.</summary>
public sealed class AutomationService : IDisposable
{
    private readonly HwndSource _source;
    private readonly nint _handle;
    private readonly Action<HotkeyBinding> _hotkey;
    private readonly Action<AppRule?> _ruleChanged;
    private readonly Action<string> _error;
    private readonly RuleFilter _filter = new();
    private readonly DispatcherTimer _timer;
    private readonly bool _sessionNotifications;
    private AppRule[] _rules = [];
    private bool _batteryRules;
    internal Func<BatteryStatus> ReadBattery { get; set; } = BatteryStatus.Read;
    internal Func<string, bool> OnSelectedDisplay { get; init; } = _ => true;
    private HashSet<string> _wanted=new(StringComparer.OrdinalIgnoreCase);
    private bool _hasEnabledRules, _paused, _sleeping, _locked, _sampling, _disposed, _displayPending;
    private int _generation;
    private string? _lastError;
    private bool Paused => _paused || _sleeping || _locked || _displayPending;
    internal bool IsPolling => _timer.IsEnabled;
    public AppRule? Detected => _filter.Active;
    private int _nextId;
    private readonly record struct Chord(uint Mods, uint Vk);
    private sealed record Registration(int Id, HotkeyBinding Binding);
    private Dictionary<Chord, Registration> _registered = new();

    public AutomationService(Window window, Action<HotkeyBinding> hotkey,
        Action<AppRule?> ruleChanged, Action<string> error)
    {
        window.VerifyAccess();
        _handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle) ?? throw new InvalidOperationException(Lang.Tr("WPF window unavailable."));
        _hotkey = hotkey;
        _ruleChanged = ruleChanged;
        _error = error;
        _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(1250) };
        _timer.Tick += Sample;
        _source.AddHook(Messages);
        _sessionNotifications = WTSRegisterSessionNotification(_handle, 0);
    }

    private void VerifyAccess()
    {
        _source.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public string? SetRules(bool enabled, IEnumerable<AppRule> rules)
    {
        VerifyAccess();
        var proposed = new List<AppRule>();
        foreach (var r in rules)
        {
            string exe = r?.Exe?.Trim() ?? "";
            if (r?.Battery is { } range)
            {
                if (!range.Valid || exe.Length != 0 || r.ForegroundOnly)
                    return Lang.Tr("Use a battery range from 0 to 100%, with the lower value first.");
            }
            else if (r is null || exe.Length is <= 4 or >= 260 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return Lang.Tr("Enter the executable name with the .exe extension, without paths or wildcards.");
            if (string.IsNullOrWhiteSpace(r.ProfileId)) return Lang.Tr("Select a profile for the rule.");
            proposed.Add(r with { Exe = exe });
        }
        // The preference stays on even with an empty list. No work is scheduled until the first rule.
        bool hasEnabledRules = enabled && proposed.Count != 0;
        if (_hasEnabledRules == hasEnabledRules && _rules.SequenceEqual(proposed)) return null;
        _rules = proposed.ToArray();
        _batteryRules = _rules.Any(r => r.Battery != null);
        _wanted = _rules.Where(r => r.Battery == null).Select(r=>r.Exe).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _hasEnabledRules = hasEnabledRules;
        Refresh();
        if (!_hasEnabledRules && _filter.Active is not null)
        {
            _filter.Clear();
            if (!Paused) _ruleChanged(null);
        }
        return null;
    }

    public void Pause() { VerifyAccess(); if (!_paused) { _paused = true; Refresh(); } }
    public void Resume() { VerifyAccess(); if (_paused) { _paused = false; Refresh(); } }

    // A fullscreen transition can deliver several display changes before Dxva2 is usable.
    // Keep the last accepted rule. Only sample again after the new display is validated.
    public void SetDisplayReady(bool ready)
    {
        VerifyAccess();
        if (_displayPending == !ready) return;
        _displayPending = !ready;
        Refresh();
    }

    private void Refresh()
    {
        ++_generation;
        _filter.ForgetPending();
        _timer.Stop();
        if (_hasEnabledRules && !Paused) _timer.Start();
    }

    private async void Sample(object? sender, EventArgs args)
    {
        if (_sampling || !_hasEnabledRules || Paused || _disposed) return;
        _sampling = true;
        var generation = _generation;
        var rules = _rules;
        var wanted = _wanted;
        try
        {
            // A battery-only setup needs no process snapshot. Game rules always take priority.
            var winner = wanted.Count == 0 ? null : await Task.Run(() => ProcessSample.Read(rules,wanted));
            if (_disposed || generation != _generation) return;
            if (_batteryRules && (winner == null || !OnSelectedDisplay(winner.ProfileId)))
                winner = ReadBattery().Select(rules, _filter.Active, OnSelectedDisplay);
            _lastError = null;
            if (_filter.Observe(winner))
                _ruleChanged(winner is null ? null : winner with { });
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _generation) return;
            _filter.ForgetPending();
            // An enumeration failure isn't evidence that the game has exited.
            if (_lastError == ex.Message) return;
            _lastError = ex.Message;
            _error(Lang.Tr("Could not evaluate automatic switching. ") + ex.Message);
        }
        finally { _sampling = false; }
    }

    private static bool TryParse(string? gesture, out Chord chord)
    {
        chord = default;
        string[] parts = (gesture ?? "").ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length is < 2 or > 4) return false;
        uint mods = 0;
        foreach (var key in parts[..^1])
        {
            uint bit = key switch { "ALT" => 1, "CTRL" or "CONTROL" => 2, "SHIFT" or "MAYÚS" => 4, _ => 0 };
            if (bit == 0 || (mods & bit) != 0) return false;
            mods |= bit;
        }
        var last = parts[^1];
        uint vk;
        if (last.Length == 1 && char.IsAsciiLetterOrDigit(last[0])) vk = last[0];
        else if (last.Length is 2 or 3 && last[0] == 'F' && last[1..].All(char.IsAsciiDigit)
            && uint.TryParse(last.AsSpan(1), out var f) && f is >= 1 and <= 24 and not 12) vk = 0x70 + f - 1;
        else if (last.Length == 7 && last.StartsWith("NUMPAD", StringComparison.Ordinal) && char.IsAsciiDigit(last[6]))
            vk = 0x60u + (uint)(last[6] - '0');
        else return false;
        // Avoid swallowing regular shifted text or the system window-close command.
        if (mods == 4 || (mods == 1 && vk == 0x73)) return false;
        chord = new(mods, vk);
        return true;
    }

    public string? SetHotkeys(IEnumerable<HotkeyBinding> bindings)
    {
        VerifyAccess();
        var wanted = new Dictionary<Chord, HotkeyBinding>();
        foreach (var b in bindings)
        {
            if (b is null || !TryParse(b.Gesture, out var chord))
                return Lang.Tr("Use Ctrl or Alt with a letter, number, NumPad0–9 or F1–F24. Shift is optional. F12 and Alt+F4 are reserved.");
            if (b.Action is not ("profile" or "next" or "previous" or "default"))
                return Lang.Tr("Unknown shortcut action.");
            if (b.Action == "profile" && string.IsNullOrWhiteSpace(b.ProfileId))
                return Lang.Tr("Select a profile for the shortcut.");
            if (!wanted.TryAdd(chord, b with { })) return Lang.Tr("Duplicate shortcut in Display Profiles. ") + b.Gesture;
        }

        // Keep existing registrations until every new one succeeds. Windows reserves IDs above 0xbfff.
        var adopted = new Dictionary<Chord, Registration>();
        var added = new List<int>();
        var used = _registered.Values.Select(v => v.Id).ToHashSet();
        foreach (var (chord, binding) in wanted)
        {
            if (_registered.TryGetValue(chord, out var previous))
            {
                adopted.Add(chord, previous with { Binding = binding });
                continue;
            }
            if (used.Count == 0xbfff)
            {
                foreach (var id in added) UnregisterHotKey(_handle, id);
                return Lang.Tr("Shortcut ID limit reached.");
            }
            do { _nextId = _nextId % 0xbfff + 1; } while (!used.Add(_nextId));
            if (!RegisterHotKey(_handle, _nextId, chord.Mods | 0x4000, chord.Vk))
            {
                int code = Marshal.GetLastWin32Error();
                foreach (var id in added) UnregisterHotKey(_handle, id);
                return Lang.Format($"The shortcut {binding.Gesture} is in use or unavailable (Windows {code}).");
            }
            added.Add(_nextId);
            adopted.Add(chord, new(_nextId, binding));
        }
        foreach (var (chord, old) in _registered)
            if (!adopted.ContainsKey(chord)) UnregisterHotKey(_handle, old.Id);
        _registered = adopted;
        return null;
    }

    private nint Messages(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed) return 0;
        switch (msg)
        {
            case 0x0312: // WM_HOTKEY
                var chord = new Chord((uint)lParam & 0xf, ((uint)lParam >> 16) & 0xffff);
                if (_registered.TryGetValue(chord, out var item) && item.Id == (int)wParam)
                {
                    handled = true;
                    if (!Paused) _hotkey(item.Binding with { });
                }
                break;
            case 0x0218: // WM_POWERBROADCAST
                if ((int)wParam is 4 or 6 or 7 or 18) { _sleeping = (int)wParam == 4; Refresh(); }
                break;
            case 0x02B1: // WM_WTSSESSION_CHANGE
                if ((int)wParam is 7 or 8) { _locked = (int)wParam == 7; Refresh(); }
                break;
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        VerifyAccess();
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Sample;
        foreach (var item in _registered.Values) UnregisterHotKey(_handle, item.Id);
        _registered.Clear();
        if (_sessionNotifications) WTSUnRegisterSessionNotification(_handle);
        if (!_source.IsDisposed) _source.RemoveHook(Messages);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("wtsapi32.dll")] private static extern bool WTSRegisterSessionNotification(nint hwnd, uint flags);
    [DllImport("wtsapi32.dll")] private static extern bool WTSUnRegisterSessionNotification(nint hwnd);
}

internal static class ProcessSample
{
    // Only names in the configured rules survive this call. No process is opened.
    internal static AppRule? Read(AppRule[] rules,HashSet<string> names)
    {
        var wanted = names.GetAlternateLookup<ReadOnlySpan<char>>();
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hwnd = GetForegroundWindow();
        uint pid = 0;
        if (hwnd != 0) GetWindowThreadProcessId(hwnd, out pid);
        string? foreground = null;
        if (!ProcessIdToSessionId((uint)Environment.ProcessId, out var currentSession))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        using var snapshot = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (!Process32FirstW(snapshot, ref entry)) throw new Win32Exception(Marshal.GetLastWin32Error());
        do
        {
            var path=MemoryMarshal.Cast<byte,char>(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref entry.Exe,1)));
            int end=path.IndexOf((char)0);
            if(end<=0 || !wanted.TryGetValue(path[..end],out string? exe)) continue;
            if (!ProcessIdToSessionId(entry.Pid, out var session))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 87 /* ERROR_INVALID_PARAMETER, process already gone */) continue;
                throw new Win32Exception(error);
            }
            if (session != currentSession) continue;
            running.Add(exe);
            if (entry.Pid == pid) foreground = exe;
        } while (Process32NextW(snapshot, ref entry));
        int code = Marshal.GetLastWin32Error();
        if (code != 18 /* ERROR_NO_MORE_FILES */) throw new Win32Exception(code);
        return RuleFilter.Select(rules, running, foreground);
    }

    // PROCESSENTRY32W.szExeFile is WCHAR[260]. Compare the inline buffer
    // directly, without allocating a managed string for every process.
    [StructLayout(LayoutKind.Sequential,Size=520)] private struct NameBuffer { public ushort First; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage, Pid;
        public nuint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        public NameBuffer Exe;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint id);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)] private static extern bool Process32FirstW(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)] private static extern bool Process32NextW(SafeFileHandle snapshot, ref Entry entry);
}

/// <summary>Opt-in shortcut in the current user's Startup folder. No registry writes.</summary>
public static class StartupService
{
    private const string SpanishDescription = "Display Profiles · Inicio en la bandeja";
    private const string EnglishDescription = "Display Profiles · Start in system tray";
    private static string LinkPath
    {
        get
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(folder)) throw new IOException(Lang.Tr("Windows did not report a startup folder."));
            return Path.Combine(folder, "Display Profiles.lnk");
        }
    }

    public static bool IsEnabled
    {
        get
        {
            try { return File.Exists(LinkPath) && ReadOwnedTarget(LinkPath).Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }

    public static string? SetEnabled(bool enabled)
    {
        try
        {
            string path = LinkPath;
            bool exists = File.Exists(path);
            if (exists) _ = ReadOwnedTarget(path);
            if (!enabled)
            {
                if (exists) File.Delete(path);
                return null;
            }
            string exe = Environment.ProcessPath ?? throw new IOException(Lang.Tr("Executable not found."));
            if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                return Lang.Tr("Run DisplayProfiles.exe to set up automatic startup.");
            string folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".lnk");
            var link = CreateLink();
            try
            {
                link.SetPath(exe);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
                link.SetArguments("--tray");
                link.SetDescription(Lang.Spanish ? SpanishDescription : EnglishDescription);
                ((IPersistFile)link).Save(temp, false);
                File.Move(temp, path, exists);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
                if (File.Exists(temp)) File.Delete(temp);
            }
            return null;
        }
        catch (Exception ex) { return Lang.Tr("Could not change Windows startup settings. ") + ex.Message; }
    }

    private static string ReadOwnedTarget(string path)
    {
        var link = CreateLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var buffer = new StringBuilder(1024);
            link.GetDescription(buffer, buffer.Capacity);
            if (buffer.ToString() is not (SpanishDescription or EnglishDescription)) throw new IOException(Lang.Tr("Another shortcut already uses this name."));
            link.GetPath(buffer, buffer.Capacity, 0, 4 /* SLGP_RAWPATH */);
            return buffer.ToString();
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    private static IShellLinkW CreateLink()
        => (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), true)!)!;

    // IShellLinkW in COM vtable order up to SetPath.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count, nint data, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
