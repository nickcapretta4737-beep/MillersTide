using System;
using Assets.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static MillersTide.TideAsteroidChoice;

namespace MillersTide;

internal static class TideCorrosionChoice
{
    private static GameObject panel;
    private static bool corrosion, seasons = true, seepage = true;

    internal static void Show(UI.MainMenuPage __instance)
    {
        string name = __instance.gameObject.name;
        if (name is not ("PanelStartConditions" or "PanelMainMenu" or "PanelJoinServer")) return;
        Clear();
        if (name != "PanelStartConditions" || NewWorldMenu.SelectedWorld?.WorldSetting?.Id != TidePlugin.WorldId)
            return;

        try
        {
            var window = __instance.transform.Find("MainWindow");
            var font = window?.Find("PageTitle")?.GetComponent<TMP_Text>()?.font;
            if (!font) return;

            // The native 1121-wide window leaves this strip to the left of Start
            // and below both the difficulty list and the Round Robin controls.
            var row = Create(window, "Miller's Tide world options", 445f, 88f, 760f, 76f);
            row.anchorMin = row.anchorMax = Vector2.zero;
            panel = row.gameObject;
            // Leave 8 units between options. Give the longest caption more space.
            Option(row, font, -234f, 292f, "Saltwater corrosion", "Paint slows wear.", corrosion)
                .onValueChanged.AddListener(value => corrosion = value);
            Option(row, font, 22f, 204f, "Seasons", "Winter ice.", seasons)
                .onValueChanged.AddListener(value => seasons = value);
            Option(row, font, 256f, 248f, "Water seepage", "Below sea level.", seepage)
                .onValueChanged.AddListener(value => seepage = value);
        }
        catch (Exception error)
        {
            Clear();
            Debug.LogWarning($"Miller's Tide could not show the world options. {error}");
        }
    }

    private static Toggle Option(RectTransform row, TMP_FontAsset font, float x, float width,
        string title, string description, bool initial)
    {
        var option = Create(row, title, x, 0f, width, 76f);
        var background = option.gameObject.AddComponent<Image>();
        background.color = new Color(0.12f, 0.17f, 0.20f);
        var box = Create(option, "Checkbox", 28f - width / 2f, 0f, 40f, 40f);
        box.gameObject.AddComponent<Image>().color = new Color(0.78f, 0.87f, 0.90f);
        var inset = Create(box, "Inset", 0f, 0f, 34f, 34f);
        inset.gameObject.AddComponent<Image>().color = new Color(0.06f, 0.10f, 0.12f);
        var mark = TideMenuGlyph.Add(inset, TideMenuGlyph.Mark.Check, new Color(0.12f, 0.87f, 0.90f));
        mark.gameObject.layer = inset.gameObject.layer;
        mark.rectTransform.sizeDelta = new Vector2(30f, 30f);
        mark.rectTransform.anchoredPosition = Vector2.zero;
        var caption = Label(option, font, title, 15f, width - 68f, 34f);
        var hint = Label(option, font, description, -16f, width - 68f, 28f);
        caption.alignment = hint.alignment = TextAlignmentOptions.Left;
        caption.rectTransform.anchoredPosition = new Vector2(25f, 15f);
        hint.rectTransform.anchoredPosition = new Vector2(25f, -16f);
        caption.fontSizeMin = hint.fontSizeMin = 18f;
        caption.fontSizeMax = 25f;
        hint.fontSizeMax = 22f;
        hint.color = new Color(0.8f, 0.9f, 0.95f);

        var toggle = option.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = background;
        toggle.graphic = mark;
        toggle.toggleTransition = Toggle.ToggleTransition.None;
        // AddComponent enables the toggle before it has its check graphic.
        toggle.SetIsOnWithoutNotify(!initial);
        toggle.SetIsOnWithoutNotify(initial);
        return toggle;
    }

    internal static (bool Corrosion, bool Seasons, bool Seepage) Take()
    {
        var options = (corrosion, seasons, seepage);
        ResetChoices();
        if (Application.isBatchMode || GameManager.IsBatchMode)
            return (Array.Exists(Environment.GetCommandLineArgs(), static arg =>
                string.Equals(arg, "-MillerTideCorrosion", StringComparison.OrdinalIgnoreCase)), true, true);
        return options;
    }

    private static void ResetChoices()
    {
        corrosion = false;
        seasons = seepage = true;
    }

    internal static void Clear()
    {
        ResetChoices();
        if (panel) Object.Destroy(panel);
        panel = null;
    }
}
