using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DisplayProfiles;

internal static class Presets
{
    // Brightness, contrast and saturation are offsets in percentage points.
    // Gamma and warmth are offsets in the editor's native SDR units.
    readonly record struct Recipe(string Name, int Brightness, int Contrast, int Saturation, int Gamma, int Warmth);
    static readonly Recipe[] Recipes = [
        new("FPS",         12, -2, 10, 5, 0),
        new("MOBA",         6,  2,  7, 2, 0),
        new("Multimedia",  -6,  4,  4, 0, 2),
        new("Reading",    -20, -4, -8, 0, 9),
        new("Neutral",      0,  0,  0, 0, 0)
    ];

    // One set per display. The marker survives editing, renaming and deleting a preset.
    // This method only creates ordinary profiles. It never applies one or sets a default.
    internal static bool AddTo(Preferences prefs, Snapshot s, Profile? original,
        Func<byte, bool> blocked, bool panelBlocked, bool gpuBlocked)
    {
        var d = s.Monitor;
        if (!d.Unique || d.Id.Length is < 5 or > 120 || prefs.PresetDisplays.Contains(d.Id)) return false;
        if (original?.MonitorId != d.Id) original = null;
        var profiles = Recipes.Select(r => new Profile { MonitorId = d.Id, Name = Lang.Tr(r.Name) }).ToArray();

        bool Ddc(byte code, Func<Recipe,int> offset)
        {
            if (s.Error != null || s.Find(code) is not { Value: uint current, Max: uint max, Error: null } ||
                !Catalog.Accepts(s,code,current) || blocked(code)) return false;
            uint start = original?.Values.GetValueOrDefault(code,current) ?? current;
            if (!Catalog.Accepts(s,code,start)) start = current;
            // Never lower an already dim display below the brightness floor.
            double floor = code == 0x10 ? Math.Min(start, Math.Ceiling(max * .12)) : 0;
            for (int i=0; i<profiles.Length; ++i)
                profiles[i].Values[code] = (uint)Math.Clamp(Math.Round(start + offset(Recipes[i]) * max / 100d), floor, max);
            return true;
        }

        bool Color(int key, Func<Recipe,int> offset)
        {
            if (!s.Colors.TryGetValue(key,out var level) || !level.Accepts(level.Value) ||
                !ColorLevel.Valid(key,level.Min) || !ColorLevel.Valid(key,level.Max)) return false;
            int start = original?.Colors.GetValueOrDefault(key,level.Value) ?? level.Value;
            if (!level.Accepts(start)) start = level.Value;
            for (int i=0; i<profiles.Length; ++i)
            {
                double stepCount = Math.Round((double)offset(Recipes[i]) / level.Step);
                int next = Math.Clamp(start + (int)stepCount * level.Step, level.Min, level.Max);
                profiles[i].Colors[key] = next - (next - level.Min) % level.Step;
            }
            return true;
        }

        if (d.IsInternal && !panelBlocked && s.Panel is { } panel && panel.Supports(panel.Percent))
        {
            int start = original?.PanelBrightness is int saved && panel.Supports(saved) ? saved : panel.Percent;
            var levels = panel.Levels.Where(n => n >= Math.Min(12,start)).ToArray();
            for (int i=0; i<profiles.Length; ++i)
                profiles[i].PanelBrightness = levels.MinBy(n => Math.Abs(n - start - Recipes[i].Brightness));
        }
        else Ddc(0x10,r => r.Brightness);

        if (!gpuBlocked && d.Gpu is "NVIDIA" or "AMD" && s.Vibrance is { CanWrite:true, Error:null, Percent:>=0 and <=100 } gpu)
        {
            int start = original?.DigitalVibrance ?? gpu.Percent;
            for (int i=0; i<profiles.Length; ++i)
                profiles[i].DigitalVibrance = Math.Clamp(start + Recipes[i].Saturation,0,100);
        }
        else Ddc(0x8A,r => r.Saturation);

        bool contrast = Ddc(0x12,r => r.Contrast);
        if (d.IsInternal && d.Sdr)
        {
            Color(101,r => r.Gamma);
            Color(106,r => r.Warmth);
            if (!contrast) contrast = Color(102,r => r.Contrast);
        }
        if (!contrast && d.Gpu == "AMD" && s.Colors.TryGetValue(2,out var amd))
            Color(2,r => (int)Math.Round(r.Contrast * (amd.Max - amd.Min) / 100d));

        if (profiles.Any(p => !p.HasSettings() || p.Conflict(s) != null)) return false;
        var names = prefs.Profiles.Where(p => p.MonitorId == d.Id).Select(p => p.Name.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        prefs.Profiles.AddRange(profiles.Where(p => !names.Contains(p.Name)));
        prefs.PresetDisplays.Add(d.Id);
        return true;
    }
}

public partial class Shell
{
    void SeedPresets(Snapshot current)
    {
        string id = current.Monitor.Id;
        if (!current.Monitor.Unique || prefs.PresetDisplays.Contains(id)) return;
        Profile? original = null;
        string path = Path.Combine(dataRoot, "inicial-" + id + ".json");
        if (File.Exists(path))
        {
            try
            {
                var saved = Files.Load<Profile>(path);
                saved.Validate();
                original = saved;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Leave damaged or older backups untouched and use the current readings.
                Program.Log(e.Message,dataRoot);
            }
        }
        int count = prefs.Profiles.Count;
        if (!Presets.AddTo(prefs,current,original,IsBlocked,PanelBlocked(),VibranceBlocked())) return;
        try { Save(); }
        catch (Exception e)
        {
            prefs.PresetDisplays.Remove(id);
            prefs.Profiles.RemoveRange(count,prefs.Profiles.Count - count);
            Warn(e.Message);
        }
    }
}
