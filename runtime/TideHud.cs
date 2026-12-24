using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using ImGuiNET;
using UnityEngine;

namespace MillersTide;

// LaunchPad owns the mouse in the editor. Gameplay only reads three cached
// screen rectangles. No input hooks, cursor changes or server settings.
internal sealed class TideHud
{
    internal const int Forecast = 0, Wave = 1, Immunity = 2;
    private const string Popup = "Storm timer layout##MillerTide";
    private const float Range = 10000f, Margin = 6f;
    private static readonly string[] Labels = { "Forecast", "Wave", "Immunity" };
    private static readonly string[] Numbers = { "1", "2", "3" };
    private static readonly uint[] Colors = { 0xFF78513B, 0xFF954918, 0xFF63551A };
    private readonly ConfigEntry<string> setting;
    private readonly Rect[] panels = new Rect[3];
    private int width, height, moved, dragging = -1;
    private Vector2 grab, start;
    private bool custom;

    internal TideHud(ConfigFile config)
    {
        var drawer = new KeyValuePair<string, Func<ConfigEntryBase, bool>>("CustomDrawer", Draw);
        setting = config.Bind("HUD", "Storm timers", "Default", new ConfigDescription(
            "Drag the forecast, wave countdown and wave immunity timer on the preview. Positions are saved on this computer.",
            null, drawer));
        setting.SettingChanged += (_, _) => width = 0;
    }

    internal Rect Place(int id, Rect standard)
    {
        if (width != Screen.width || height != Screen.height) Load();
        if (!custom) return standard;
        var panel = panels[id];
        // Keep space for all four advisory rows. At the bottom of the screen
        // the forecast expands upward instead of running off the display.
        if (id == Forecast)
            panel.y += (panel.height - standard.height) * panel.y / Math.Max(1f, height - panel.height);
        return new Rect(panel.x, panel.y, standard.width, standard.height);
    }

    private void Load()
    {
        dragging = -1;
        width = Screen.width;
        height = Screen.height;
        var layout = new TideCountdownLayout(width, true, true);
        panels[Forecast] = new Rect(layout.StatusX, layout.StatusY, layout.StatusWidth, 52f + 4f * 24f);
        panels[Wave] = new Rect(layout.WaveX, TideCountdownLayout.Top, layout.TimerWidth, TideCountdownLayout.Height);
        panels[Immunity] = new Rect(layout.ImmunityX, TideCountdownLayout.Top, layout.TimerWidth, TideCountdownLayout.Height);
        custom = false;
        moved = 0;
        if (string.IsNullOrEmpty(setting.Value) || setting.Value == "Default") return;
        string[] values = setting.Value.Split(',');
        if (values.Length != 6) return;
        Span<int> positions = stackalloc int[6];
        for (int i = 0; i < positions.Length; ++i)
        {
            if (values[i].Length == 0 && values[i ^ 1].Length == 0) { positions[i] = -1; continue; }
            if (!int.TryParse(values[i], NumberStyles.None, CultureInfo.InvariantCulture, out positions[i]) ||
                positions[i] < 0 || positions[i] > Range) return;
        }
        for (int i = 0; i < panels.Length; ++i)
        {
            if (positions[2 * i] < 0) continue;
            moved |= 1 << i;
            panels[i].x = Margin + (float)Math.Round(positions[2 * i] / Range * Space(width, panels[i].width));
            panels[i].y = Margin + (float)Math.Round(positions[2 * i + 1] / Range * Space(height, panels[i].height));
        }
        // Retain the saved layout for a return to the original monitor.
        custom = moved != 0 && !Overlap();
    }

    private static float Space(int size, float panel) => Math.Max(0f, size - panel - 2 * Margin);

    private bool Overlap() => panels[0].Overlaps(panels[1]) || panels[0].Overlaps(panels[2]) ||
        panels[1].Overlaps(panels[2]);

    private static string Encode(float value, float extent) =>
        Math.Round(Mathf.Clamp01((value - Margin) / Math.Max(1f, extent)) * Range).ToString(CultureInfo.InvariantCulture);

    private void Save()
    {
        moved |= 1 << dragging;
        var values = new string[6];
        for (int i = 0; i < panels.Length; ++i)
        {
            if ((moved & (1 << i)) == 0) continue; // Keep automatic panels responsive to width changes.
            values[2 * i] = Encode(panels[i].x, Space(width, panels[i].width));
            values[2 * i + 1] = Encode(panels[i].y, Space(height, panels[i].height));
        }
        setting.Value = string.Join(",", values);
    }

    private bool Draw(ConfigEntryBase entry)
    {
        if (ImGui.Button("Move timers"))
        {
            Load();
            ImGui.OpenPopup(Popup);
        }
        if (!ImGui.BeginPopup(Popup)) return false;
        string before = setting.Value;
        try
        {
            if (width != Screen.width || height != Screen.height) Load();
            ImGui.TextUnformatted("Drag a panel to move it. Release to save.");
            ImGui.TextUnformatted("1  Forecast       2  Wave       3  Immunity");
            float scale = Math.Min(.78f, Math.Min(ImGui.GetFontSize() * 42f / Math.Max(1, width),
                Math.Min(ImGui.GetFontSize() * 25f, height * .6f) / Math.Max(1, height)));
            if (scale <= 0f || width < 1) return false;
            Vector2 origin = ImGui.GetCursorScreenPos();
            Vector2 size = new(width * scale, height * scale);
            ImGui.InvisibleButton("##tidePreview", size);
            Vector2 mouse = (ImGui.GetMousePos() - origin) / scale;
            if (ImGui.IsItemClicked())
            {
                dragging = -1;
                for (int i = 0; i < panels.Length; ++i)
                {
                    if (!panels[i].Contains(mouse)) continue;
                    dragging = i;
                    start = panels[i].position;
                    grab = mouse - start;
                    break;
                }
            }
            if (dragging >= 0)
            {
                bool released = ImGui.IsItemDeactivated();
                if (ImGui.IsItemActive() || released)
                {
                    ref Rect moving = ref panels[dragging];
                    moving.x = (float)Math.Round(Mathf.Clamp(mouse.x - grab.x, Margin, Margin + Space(width, moving.width)));
                    moving.y = (float)Math.Round(Mathf.Clamp(mouse.y - grab.y, Margin, Margin + Space(height, moving.height)));
                    if (released && !Overlap() && (Math.Abs(moving.x - start.x) >= 2f ||
                        Math.Abs(moving.y - start.y) >= 2f)) Save();
                }
                if (released || !ImGui.IsItemActive()) Load();
            }
            var list = ImGui.GetWindowDrawList();
            list.AddRectFilled(origin, origin + size, 0xFF221A12);
            list.AddRect(origin, origin + size, 0xFF79614A);
            bool overlap = Overlap();
            for (int i = 0; i < panels.Length; ++i)
            {
                Rect panel = panels[i];
                var min = origin + panel.position * scale;
                var max = min + panel.size * scale;
                list.AddRectFilled(min, max, overlap ? 0xFF38309A : Colors[i]);
                list.AddRect(min, max, i == dragging ? 0xFFFFFFFF : 0xFFE5C78D);
                string label = ImGui.CalcTextSize(Labels[i]).x + 6 <= max.x - min.x ? Labels[i] : Numbers[i];
                list.AddText((min + max - ImGui.CalcTextSize(label)) * .5f, 0xFFFFFFFF, label);
            }
            ImGui.TextUnformatted(overlap ? "Move the panels apart to save." : "The forecast reserves space for weather alerts.");
            if (ImGui.Button("Reset layout")) { setting.Value = "Default"; Load(); }
            ImGui.SameLine();
            if (ImGui.Button("Done")) ImGui.CloseCurrentPopup();
            return before != setting.Value;
        }
        finally { ImGui.EndPopup(); }
    }
}
