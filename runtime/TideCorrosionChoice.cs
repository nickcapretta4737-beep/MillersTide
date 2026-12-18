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
    private static bool selected;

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
            var row = Create(window, "Miller's Tide saltwater corrosion", 445f, 88f, 760f, 76f);
            row.anchorMin = row.anchorMax = Vector2.zero;
            panel = row.gameObject;
            var background = panel.AddComponent<Image>();
            background.color = new Color(0.12f, 0.17f, 0.20f);
            var box = Create(row, "Checkbox", -340f, 0f, 40f, 40f);
            box.gameObject.AddComponent<Image>().color = new Color(0.78f, 0.87f, 0.90f);
            var inset = Create(box, "Inset", 0f, 0f, 34f, 34f);
            inset.gameObject.AddComponent<Image>().color = new Color(0.06f, 0.10f, 0.12f);
            var mark = Create(inset, "Selected", 0f, 0f, 24f, 24f).gameObject.AddComponent<Image>();
            mark.color = new Color(0.12f, 0.87f, 0.90f);
            var caption = Label(row, font, "Saltwater corrosion", 15f, 650f, 34f);
            var hint = Label(row, font, "Paint slows wear on exposed iron and steel.", -16f, 650f, 30f);
            caption.alignment = hint.alignment = TextAlignmentOptions.Left;
            caption.rectTransform.anchoredPosition = new Vector2(30f, 15f);
            hint.rectTransform.anchoredPosition = new Vector2(30f, -16f);
            hint.fontSizeMax = 23f;
            hint.color = new Color(0.8f, 0.9f, 0.95f);

            var toggle = panel.AddComponent<Toggle>();
            toggle.targetGraphic = background;
            toggle.graphic = mark;
            toggle.toggleTransition = Toggle.ToggleTransition.None;
            // AddComponent enables the toggle before it has its check graphic.
            // Force a transition so the empty box is visible on the first frame.
            toggle.SetIsOnWithoutNotify(true);
            toggle.SetIsOnWithoutNotify(false);
            toggle.onValueChanged.AddListener(value => selected = value);
        }
        catch (Exception error)
        {
            Clear();
            Debug.LogWarning($"Miller's Tide could not show the corrosion option. {error}");
        }
    }

    internal static bool Take()
    {
        bool enabled = Application.isBatchMode || GameManager.IsBatchMode
            ? Array.Exists(Environment.GetCommandLineArgs(), static arg =>
                string.Equals(arg, "-MillerTideCorrosion", StringComparison.OrdinalIgnoreCase))
            : selected;
        selected = false;
        return enabled;
    }

    internal static void Clear()
    {
        selected = false;
        if (panel) Object.Destroy(panel);
        panel = null;
    }
}
