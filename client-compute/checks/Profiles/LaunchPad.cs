using BepInEx.Configuration;
using System.Reflection;
using UnityEngine;

namespace BepInEx
{
    internal static class Paths
    {
        internal static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "diagnostic-tests", Guid.NewGuid().ToString("N"));
    }
    [AttributeUsage(AttributeTargets.Class)]
    sealed class BepInPlugin : Attribute
    {
        internal BepInPlugin(string id, string name, string version) { }
    }

    public class BaseUnityPlugin
    {
        internal readonly ConfigFile Config = new();
        internal readonly TestLogger Logger = new();
        internal void InvokeUnity(string callback) =>
            GetType().GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(this, null);
    }

    sealed class TestLogger
    {
        internal readonly List<string> Entries = new();
        internal void LogInfo(string value) => Entries.Add(value);
    }
}
namespace BepInEx.Configuration
{
    sealed class ConfigFile
    {
        internal string ConfigFilePath;
        internal int? Prior;
        internal ConfigEntry<int> Target;
        internal readonly Dictionary<string,ConfigEntry<bool>> Features = new();
        internal readonly ConfigEntry<bool> Enabled = new();
        internal readonly Dictionary<string,KeyCode> Saved = new();
        internal readonly Dictionary<string,Func<bool>> Hotkeys = new();
        Func<ConfigEntryBase, bool> draw;
        internal ConfigEntry<KeyCode> Bind(string section, string key, KeyCode initial, ConfigDescription description)
        {
            if (section!="Hotkeys") throw new Exception("Wrong hotkey group");
            var entry = new ConfigEntry<KeyCode> { Value = Saved.GetValueOrDefault(key, initial) };
            entry.SettingChanged += (_, _) => Saved[key] = entry.Value;
            Hotkeys[key] = () => description.Drawer(entry);
            return entry;
        }
        internal ConfigEntry<T> Bind<T>(string section, string key, T initial, string description) =>
            new ConfigEntry<T> { Value = initial };
        internal ConfigEntry<bool> Bind(string section, string key, bool initial, string description)
        {
            if (section == "Graphics" || section == "All maps") return Features[key] = new ConfigEntry<bool> { Value = initial };
            if (section!="Lighting" || key!="Enabled" || !initial) throw new Exception("Wrong checkbox default");
            Enabled.Value=initial;
            return Enabled;
        }
        internal ConfigEntry<int> Bind(string section,string key,int initial,ConfigDescription description) =>
            Target = new ConfigEntry<int> { Value = Prior ?? initial };
        internal void Bind(string section, string key, string initial, ConfigDescription description)
        {
            if (section!="Lighting" || key!="GPU status" || initial!="Automatic") throw new Exception("Wrong status entry");
            draw=description.Drawer;
        }
        internal string Status
        {
            get
            {
                ImGuiNET.ImGui.Text.Clear();
                if (draw(null)) throw new Exception("Read-only drawer reported an edit");
                return string.Join(" ",ImGuiNET.ImGui.Text);
            }
        }
    }
    sealed class AcceptableValueRange<T> { internal AcceptableValueRange(T low,T high) { } }
    sealed class ConfigDescription
    {
        internal readonly Func<ConfigEntryBase,bool> Drawer;
        internal ConfigDescription(string description,object values,params object[] tags)
        {
            if (values is AcceptableValueRange<int> && tags.Length==0) return;
            var tag=(KeyValuePair<string,Func<ConfigEntryBase,bool>>)tags.Single();
            if (tag.Key!="CustomDrawer") throw new Exception("Unsupported drawer tag");
            Drawer=tag.Value;
        }
    }
    class ConfigEntryBase { }
    sealed class ConfigEntry<T> : ConfigEntryBase
    {
        public event EventHandler SettingChanged;
        private T current;
        internal T Value
        {
            get => current;
            set { current=value; SettingChanged?.Invoke(this, EventArgs.Empty); }
        }
    }
}

namespace ImGuiNET
{
    static class ImGui
    {
        internal static string Click;
        internal static bool Button(string label) => label == Click;
        internal static void SameLine() { }
        internal static readonly List<string> Text = new();
        internal static void PushTextWrapPos() { }
        internal static void PopTextWrapPos() { }
        internal static void TextUnformatted(string text) => Text.Add(text);
    }
}
