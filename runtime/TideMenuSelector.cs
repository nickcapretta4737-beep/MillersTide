using System;
using Assets.Scripts.UI;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MillersTide;

// Keep both choices reachable on the original home page, independent of the 3D scene.
internal sealed class TideMenuSelector : IDisposable
{
    private ConfigEntry<bool> preference;
    private bool loaded, tide = true, failed;
    private RectTransform bar, canvas;
    private Button coast, classic;
    private const float Height = 68f;

    internal bool UseTide(ConfigFile config)
    {
        if (!loaded)
        {
            loaded = true;
            try
            {
                preference = config.Bind("Client", "TidalMenu", true,
                    "Show the animated Miller's Tide main menu. Switch to Classic for the original Stationeers menu.");
            }
            catch (Exception ex) { Warn(ex); }
        }
        if (preference != null && preference.Value != tide)
        {
            tide = preference.Value;
            Refresh();
        }
        if (failed) return tide;
        try
        {
            if (!bar)
            {
                var menu = MainMenu.Instance;
                if (!menu) return tide;
                var window = menu.transform.Find("Panels/PanelMainMenu/MainWindow");
                if (!window || !window.gameObject.activeInHierarchy) return tide;
                var font = window.Find("ButtonList/NewGame/Title")?.GetComponent<TMP_Text>()?.font;
                if (!font) return tide;
                canvas = (RectTransform)menu.transform;
                bar = Rect(window, "Menu theme", 0, 552f);
                bar.pivot = Vector2.right;
                bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                var background = bar.gameObject.AddComponent<Image>();
                background.raycastTarget = false;
                background.color = new Color32(5, 19, 32, 241);
                Label(bar, font, "MENU", 123f, 22f).color = new Color32(172, 200, 213, 255);
                coast = Option(font, "Miller's Tide", 123f, 258f, true);
                classic = Option(font, "Classic", 381f, 171f, false);
                Refresh();
            }
            // MainWindow is a fixed-width left column. Anchor to the full canvas
            // while inheriting the page's visibility, including during transitions.
            if (bar.gameObject.activeInHierarchy)
            {
                var bounds = canvas.rect;
                bar.position = canvas.TransformPoint(new Vector3(bounds.xMax - 89f, bounds.yMin + 89f));
            }
        }
        catch (Exception ex)
        {
            failed = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide could not display the menu selector. {ex}");
        }
        return tide;
    }

    private Button Option(TMP_FontAsset font, string title, float x, float width, bool useTide)
    {
        var rect = Rect(bar, title, x, width);
        var image = rect.gameObject.AddComponent<Image>();
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = new Color32(21, 46, 63, 255);
        colors.highlightedColor = colors.selectedColor = new Color32(32, 104, 125, 255);
        colors.pressedColor = new Color32(12, 61, 75, 255);
        colors.disabledColor = new Color32(23, 78, 94, 255);
        colors.fadeDuration = .12f;
        button.colors = colors;
        Label(rect, font, title, width, 28f);
        var line = Rect(rect, "Selected", 0, width, 4f).gameObject.AddComponent<Image>();
        line.color = new Color32(111, 230, 240, 255);
        line.raycastTarget = false;
        button.onClick.AddListener(() =>
        {
            tide = useTide;
            Refresh();
            try
            {
                if (preference != null) preference.Value = tide;
            }
            catch (Exception ex) { preference = null; Warn(ex); }
        });
        return button;
    }

    private void Refresh()
    {
        if (!coast || !classic) return;
        coast.interactable = !tide;
        classic.interactable = tide;
        coast.transform.Find("Selected").gameObject.SetActive(tide);
        classic.transform.Find("Selected").gameObject.SetActive(!tide);
    }

    private static RectTransform Rect(Transform parent, string name, float x, float width, float height = Height)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(x, 0f);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static TMP_Text Label(Transform parent, TMP_FontAsset font, string title, float width, float size)
    {
        var text = Rect(parent, "Title", 0, width).gameObject.AddComponent<TextMeshProUGUI>();
        text.raycastTarget = false;
        text.font = font;
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Midline;
        text.enableWordWrapping = false;
        text.text = title;
        return text;
    }

    private static void Warn(Exception ex) =>
        Debug.LogWarning($"Miller's Tide will keep the menu choice for this session only. {ex}");

    public void Dispose()
    {
        if (bar) { bar.gameObject.SetActive(false); Object.Destroy(bar.gameObject); }
        bar = null;
        canvas = null;
        coast = classic = null;
    }
}
