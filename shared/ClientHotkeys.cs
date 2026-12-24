using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ImGuiNET;
using UnityEngine;

namespace ClientControls;

// Compiled into each client separately. LaunchPad saves the ordinary KeyCode
// entries. Only the row waiting for a key needs to inspect the keyboard.
internal sealed class ClientHotkeys
{
    private readonly ConfigFile config;
    private readonly List<ConfigEntry<KeyCode>> entries = new();
    private readonly List<KeyCode> defaults = new();
    private ConfigEntry<KeyCode> listening;
    private int lastDraw = -1;
    private static readonly KeyCode[] Keys = (KeyCode[])Enum.GetValues(typeof(KeyCode));

    internal ClientHotkeys(ConfigFile config) => this.config = config;

    private static bool Selectable(KeyCode key) =>
        (int)key > 0 && (int)key < (int)KeyCode.Mouse0 &&
        key != KeyCode.Escape && key != KeyCode.LeftAlt && key != KeyCode.RightAlt;

    private ConfigEntry<KeyCode> Owner(KeyCode key, ConfigEntry<KeyCode> except)
    {
        foreach (var item in entries)
            if (item != except && item.Value == key) return item;
        return null;
    }

    internal void Bind(string name, KeyCode initial, string help, Action<KeyCode> apply)
    {
        var drawer = new KeyValuePair<string, Func<ConfigEntryBase, bool>>("CustomDrawer",
            row => Draw((ConfigEntry<KeyCode>)row, initial));
        var entry = config.Bind("Hotkeys", name, initial, new ConfigDescription(
            help + " Click the key and press a replacement. A key already used here swaps the two actions.",
            null, drawer));
        defaults.Add(initial);
        // Recover from hand-edited duplicates without breaking a valid swap on reload.
        if (!Selectable(entry.Value) || !Enum.IsDefined(typeof(KeyCode), entry.Value) || Owner(entry.Value, entry) != null)
            entry.Value = Owner(initial, entry) == null ? initial : defaults.Find(key => Owner(key, entry) == null);
        entries.Add(entry);
        var current = entry.Value;
        apply(current);
        entry.SettingChanged += (_, _) =>
        {
            var next = entry.Value;
            if (current == next) return;
            if (!Selectable(next) || !Enum.IsDefined(typeof(KeyCode), next))
            {
                entry.Value = current;
                return;
            }
            var other = Owner(next, entry);
            if (other != null) other.Value = current;
            current = next;
            apply(current);
        };
    }

    private bool Draw(ConfigEntry<KeyCode> entry, KeyCode initial)
    {
        int frame = Time.frameCount;
        if (!Application.isFocused || frame - lastDraw > 1) listening = null;
        bool capturing = listening == entry;
        var before = entry.Value;
        if (capturing)
        {
            lastDraw = frame;
            if (Input.GetKeyDown(KeyCode.Escape))
                listening = null;
            else if (Input.anyKeyDown)
                foreach (var key in Keys)
                {
                    if (!Selectable(key) || !Input.GetKeyDown(key)) continue;
                    listening = null;
                    if (entry.Value != key) entry.Value = key;
                    break;
                }
        }
        if (ImGui.Button(listening == entry ? "Press a key (Esc cancels)" : entry.Value.ToString()) &&
            Application.isFocused && before == entry.Value)
        {
            listening = capturing ? null : entry;
            lastDraw = frame;
        }
        if (entry.Value != initial && listening != entry)
        {
            ImGui.SameLine();
            if (ImGui.Button("Default"))
            {
                listening = null;
                entry.Value = initial;
            }
        }
        return before != entry.Value;
    }
}
