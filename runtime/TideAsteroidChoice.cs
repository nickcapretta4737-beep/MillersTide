using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideAsteroidChoice : IDisposable
{
    private GameObject panel;
    private Image islands, nightfall, moon;
    private bool joining;
    private string selected;

    internal void Show(UI.MainMenuPage page)
    {
        string name = page.gameObject.name;
        if (name != "PanelJoinServer" && name != "PanelStartConditions" && name != "PanelMainMenu") return;
        Dispose();
        joining = name == "PanelJoinServer";
        if (!joining && (name != "PanelStartConditions" ||
            NewWorldMenu.SelectedWorld?.WorldSetting?.Id != TidePlugin.WorldId ||
            NewWorldMenu.SelectedStartLocation?.Data?.Id != TideAsteroidStart.Rotation))
            return;

        Transform window = page.transform.Find("MainWindow");
        TMP_FontAsset font = window?.Find("PageTitle")?.GetComponent<TMP_Text>()?.font;
        if (!font) return;

        // The game's height-matched menu canvas uses a 1,664-unit reference height.
        // Fit the gap between Refresh and Join, or below the starting supplies list.
        var root = Create(window, "Miller's Tide arrival", 0f, joining ? 85f : 228f, 870f, 96f);
        panel = root.gameObject;
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
        var heading = Label(root, font, "MILLER'S TIDE    /    ROUND ROBIN    /    FIRST ARRIVAL", 30f, 840f, 31f);
        heading.color = new Color(0.8f, 0.9f, 0.95f);
        heading.fontSize = 25f;
        islands = Option(root, font, "Island rotation", -291f, null);
        nightfall = Option(root, font, "Nightfall asteroid", 0f, TideAsteroidStart.Nightfall);
        moon = Option(root, font, "Miller's Moon", 291f, TideAsteroidStart.Moon);
        Select(null);
    }

    internal static RectTransform Create(Transform parent, string name, float x, float y, float width, float height)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.gameObject.layer = parent.gameObject.layer;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
        return rect;
    }

    internal static TextMeshProUGUI Label(Transform parent, TMP_FontAsset font, string text, float y, float width, float height)
    {
        var label = Create(parent, "Label", 0f, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget = false;
        label.font = font;
        label.text = text;
        label.fontSize = 29f;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 21f;
        label.fontSizeMax = 29f;
        label.enableWordWrapping = false;
        return label;
    }

    private Image Option(Transform parent, TMP_FontAsset font, string name, float x, string site)
    {
        var rect = Create(parent, name, x, -17f, 277f, 55f);
        var image = rect.gameObject.AddComponent<Image>();
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
        button.colors = colors;
        button.onClick.AddListener(() => Select(site));
        Label(rect, font, name, 0f, 264f, 51f);
        return image;
    }

    private void Select(string site)
    {
        selected = site;
        var on = new Color(0.05f, 0.45f, 0.53f);
        var off = new Color(0.12f, 0.17f, 0.2f);
        islands.color = selected == null ? on : off;
        nightfall.color = selected == TideAsteroidStart.Nightfall ? on : off;
        moon.color = selected == TideAsteroidStart.Moon ? on : off;
    }

    internal string Take(bool forJoin)
    {
        if (forJoin != joining) return null;
        string site = selected;
        selected = null;
        return site;
    }

    public void Dispose()
    {
        selected = null;
        if (panel) Object.Destroy(panel);
        panel = null;
    }
}
