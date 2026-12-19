using System;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace DisplayProfiles;

public sealed record BatteryRange(int Minimum, int Maximum, bool UnpluggedOnly = true)
{
    [JsonIgnore] public bool Valid => Minimum >= 0 && Maximum <= 100 && Minimum <= Maximum;
    [JsonIgnore] public string Label => Lang.Format($"Battery · {Minimum}–{Maximum}%");
    public bool Overlaps(BatteryRange other) => Minimum <= other.Maximum && other.Minimum <= Maximum;
}

internal readonly record struct BatteryStatus(bool Notebook, int? Percent, bool? PluggedIn)
{
    // Only mobile PCs with a system battery. A desktop UPS must not enable laptop rules.
    private static readonly Lazy<bool> Mobile = new(() => PowerDeterminePlatformRoleEx(2) == 2 /* PlatformRoleMobile */);

    internal static BatteryStatus Read()
    {
        if (!Mobile.Value) return default;
        return GetSystemPowerStatus(out var status)
            ? Decode(status.Flags, status.Percent, status.AC)
            : new(true, null, null);
    }

    internal static BatteryStatus Decode(byte flags, byte percent, byte ac)
    {
        if (flags == 255) return new(true, null, null); // Unknown, not proof that the battery disappeared.
        if ((flags & 128) != 0) return default;
        return new(true, percent <= 100 ? percent : null, ac switch { 0 => false, 1 => true, _ => null });
    }

    internal AppRule? Select(AppRule[] rules, AppRule? current, Func<string, bool> onDisplay)
    {
        if (!Notebook) return null;
        foreach (var rule in rules)
        {
            if (rule.Battery is not { Valid: true } range || !onDisplay(rule.ProfileId)) continue;
            if (range.UnpluggedOnly && PluggedIn == true) continue;
            if (Percent is int p && (p < range.Minimum || p > range.Maximum)) continue;
            // Unknown data cannot trigger a change or end an otherwise matching rule.
            if (Percent == null || (range.UnpluggedOnly && PluggedIn == null))
            {
                if (rule == current) return rule;
                continue;
            }
            return rule;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AC, Flags, Percent, Saver;
        public uint Time, FullTime;
    }

    [DllImport("powrprof.dll")] private static extern int PowerDeterminePlatformRoleEx(uint version);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
