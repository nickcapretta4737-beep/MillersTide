using UnityEngine;

namespace BepInEx.Configuration
{
    internal sealed class ConfigDescription
    {
        internal readonly Func<ConfigEntryBase, bool> Drawer;
        internal ConfigDescription(string description, object bounds, params object[] tags)
        {
            var tag = tags.OfType<KeyValuePair<string, Func<ConfigEntryBase, bool>>>()
                .Single(t => t.Key == "CustomDrawer");
            Drawer = tag.Value;
        }
    }

    internal class ConfigEntryBase { }
    internal sealed class ConfigEntry<T>(T initial) : ConfigEntryBase
    {
        public event EventHandler SettingChanged;
        private T value = initial;
        internal T Value
        {
            get => this.value;
            set
            {
                if (EqualityComparer<T>.Default.Equals(this.value, value)) return;
                this.value = value;
                SettingChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    internal sealed class ConfigFile(string saved = null)
    {
        internal ConfigEntry<string> Entry;
        internal int Changes;
        internal Func<bool> Draw;
        internal ConfigEntry<string> Bind(string section, string key, string initial, ConfigDescription description)
        {
            if (section != "HUD" || key != "Storm timers" || initial != "Default") throw new Exception("HUD config binding");
            Entry = new(saved ?? initial);
            Entry.SettingChanged += (_, _) => Changes++;
            Draw = () => description.Drawer(Entry);
            return Entry;
        }
    }
}

namespace UnityEngine
{
    internal static class Screen { internal static int width = 1920, height = 1080; }
    internal static class Mathf
    {
        public static float Clamp(float v, float low, float high) => Math.Clamp(v, low, high);
        public static float Clamp01(float v) => Clamp(v, 0, 1);
    }

    internal readonly record struct Vector2(float x, float y)
    {
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 v, float scale) => new(v.x * scale, v.y * scale);
        public static Vector2 operator /(Vector2 v, float scale) => new(v.x / scale, v.y / scale);
    }

    internal record struct Rect(float x, float y, float width, float height)
    {
        internal Vector2 position => new(x, y);
        internal Vector2 size => new(width, height);
        internal bool Contains(Vector2 v) => v.x >= x && v.y >= y && v.x < x + width && v.y < y + height;
        internal bool Overlaps(Rect r) => r.x < x + width && r.y < y + height && x < r.x + r.width && y < r.y + r.height;
    }
}

namespace ImGuiNET
{
    internal enum Gesture { Idle, Press, Held, Release }

    internal sealed class DrawList
    {
        internal readonly List<Rect> Fills = new();
        internal readonly List<string> Labels = new();
        internal void AddRectFilled(Vector2 a, Vector2 b, uint color) => Fills.Add(new(a.x, a.y, b.x-a.x, b.y-a.y));
        internal void AddRect(Vector2 a, Vector2 b, uint color) { }
        internal void AddText(Vector2 at, uint color, string text) => Labels.Add(text);
    }

    // Replay clicks through the registered LaunchPad drawer, including the
    // scaled ImGui canvas and a nonzero window offset. Never call HUD internals.
    internal static class ImGui
    {
        private static readonly Vector2 Origin = new(143.25f, 61.5f);
        private static readonly DrawList Draw = new();
        private static string button, popup;
        private static Gesture gesture;
        private static Vector2 pointer;
        private static float scale;
        private static bool inside;
        internal static bool Open => popup != null;
        internal static int Panels => Draw.Labels.Count;
        internal static Rect Preview(int id)
        {
            var r = Draw.Fills[id + 1];
            return new((r.x-Origin.x)/scale, (r.y-Origin.y)/scale, r.width/scale, r.height/scale);
        }
        internal static bool Frame(Func<bool> drawer, string click = null, Gesture action = Gesture.Idle, Vector2 at = default)
        {
            Draw.Fills.Clear();
            Draw.Labels.Clear();
            button = click;
            gesture = action;
            pointer = at;
            bool changed = drawer();
            if (inside || button != null) throw new Exception("Popup unbalanced or button missing " + button);
            return changed;
        }
        internal static bool Button(string label)
        {
            if (button != label) return false;
            button = null;
            return true;
        }
        internal static void OpenPopup(string id) => popup = id;
        internal static bool BeginPopup(string id) => inside = popup == id;
        internal static void CloseCurrentPopup() => popup = null;
        internal static void EndPopup()
        {
            if (!inside) throw new Exception("Unbalanced EndPopup");
            inside = false;
        }
        internal static float GetFontSize() => 16;
        internal static Vector2 GetCursorScreenPos() => Origin;
        internal static void InvisibleButton(string id, Vector2 size)
        {
            scale = size.x / Screen.width;
            if (!(scale > 0) || Math.Abs(size.y - scale * Screen.height) > .01f)
                throw new Exception("Preview must preserve screen aspect ratio");
        }
        internal static Vector2 GetMousePos() => Origin + pointer * scale;
        internal static bool IsItemClicked() => gesture == Gesture.Press;
        internal static bool IsItemActive() => gesture is Gesture.Press or Gesture.Held;
        internal static bool IsItemDeactivated() => gesture == Gesture.Release;
        internal static DrawList GetWindowDrawList() => Draw;
        internal static Vector2 CalcTextSize(string text) => new(text.Length * 8, 16);
        internal static void TextUnformatted(string text) { }
        internal static void SameLine() { }
    }
}
