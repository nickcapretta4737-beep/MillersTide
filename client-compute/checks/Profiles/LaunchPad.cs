using BepInEx.Configuration;
using System.Reflection;

namespace BepInEx
{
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
        internal readonly ConfigEntry<bool> Enabled = new();
        Func<ConfigEntryBase, bool> draw;
        internal ConfigEntry<T> Bind<T>(string section, string key, T initial, string description) =>
            new ConfigEntry<T> { Value = initial };
        internal ConfigEntry<bool> Bind(string section, string key, bool initial, string description)
        {
            if (section == "Graphics") return new ConfigEntry<bool> { Value = initial };
            if (section!="Lighting" || key!="Enabled" || !initial) throw new Exception("Wrong checkbox default");
            Enabled.Value=initial;
            return Enabled;
        }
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
    sealed class ConfigDescription
    {
        internal readonly Func<ConfigEntryBase,bool> Drawer;
        internal ConfigDescription(string description,object values,params object[] tags)
        {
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
        internal static readonly List<string> Text = new();
        internal static void PushTextWrapPos() { }
        internal static void PopTextWrapPos() { }
        internal static void TextUnformatted(string text) => Text.Add(text);
    }
}
