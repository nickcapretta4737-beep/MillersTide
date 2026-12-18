using System;
using System.Collections.Generic;
using Assets.Scripts.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Mark = MillersTide.TideMenuGlyph.Mark;

namespace MillersTide;

// Skin the original controls. Leave the button events, localisation,
// navigation, launchpad hooks and the other menu pages under game control.
internal sealed class TideMenuTheme : IDisposable
{
    private readonly List<Action> restore = new();
    private readonly List<GameObject> additions = new();
    private readonly Color aqua = new Color32(111, 230, 240, 255);
    private readonly Color silver = new Color32(181, 215, 231, 255);
    private Transform window;
    private TideMenuPanel glass;
    private RectTransform list;
    private float refresh;
    private bool failed;

    internal void Tick(float time)
    {
        if (failed) return;
        try
        {
            if (!window)
            {
                if (!MainMenu.Instance) return;
                var page = MainMenu.Instance.transform.Find("Panels/PanelMainMenu");
                var frame = page?.Find("MainWindow");
                if (!frame || !frame.gameObject.activeInHierarchy) return;
                window = frame;
                list = (RectTransform)window.Find("ButtonList");
                var font = list.Find("NewGame/Title").GetComponent<TMP_Text>().font;
                if (!font) throw new InvalidOperationException("Missing title font");
                Hide(page);
                Hide(window);
                Hide(window.Find("Image"));
                Hide(list);
                Hide(window.Find("SmallButtonList"));
                glass = Add<TideMenuPanel>(window, "Midnight glass", 560.5f, 0f, 1121f, 1600f);
                glass.transform.SetAsFirstSibling();
                Icon(window, Mark.Wave, aqua, 153f, 622f, 181f);
                Label(font, "STATIONEERS", silver, 273f, 677f, 733f, 54f, 33f, 20f);
                Label(font, "MILLER'S <color=#79E9EF>TIDE</color>", Color.white, 270f, 584f, 794f, 121f, 99f, 1f);
                Style("ButtonList/NewGame", Mark.New);
                Style("ButtonList/LoadSave", Mark.Load);
                Style("ButtonList/Tutorials", Mark.Tutorials);
                Style("ButtonList/JoinServer", Mark.Join);
                Style("SmallButtonList/WorkshopModsButton", Mark.Workshop, true);
                Style("SmallButtonList/Scenarios", Mark.Scenarios, true);
                Style("SmallButtonList/Settings", Mark.Settings, true);
                Style("SmallButtonList/ChangeAppearance", Mark.Appearance, true);
                Tint(window.Find("ChangelogButton"), true);
                Tint(window.Find("ExitButton"), true);
            }
            if ((time >= refresh || time < refresh-.06f) && window.gameObject.activeInHierarchy)
            {
                refresh = time + .05f;
                glass.Swell(time, list.rect.height < 780f);
            }
        }
        catch (Exception error)
        {
            failed = true;
            Dispose();
            Debug.LogWarning($"Miller's Tide kept the original menu buttons. {error}");
        }
    }

    private void Hide(Transform t)
    {
        var image = t ? t.GetComponent<Image>() : null;
        if (!image) return;
        Color original = image.color;
        restore.Add(() => { if (image) image.color = original; });
        image.color = Color.clear;
    }

    private void Tint(Transform t, bool secondary)
    {
        if (!t) return;
        var image = t.GetComponent<Image>();
        var button = t.GetComponent<Button>();
        if (!button || !image) return;
        var sprite = image.sprite;
        var type = image.type;
        var oldColor = image.color;
        var old = button.colors;
        restore.Add(() =>
        {
            if (button) button.colors = old;
            if (image) { image.sprite = sprite; image.type = type; image.color = oldColor; }
        });
        image.sprite = null;
        image.type = Image.Type.Simple;
        image.color = Color.white;
        var colors = old;
        colors.colorMultiplier = 1f;
        colors.normalColor = secondary ? new Color32(21, 52, 70, 147) : new Color32(18, 55, 76, 171);
        colors.highlightedColor = new Color32(20, 113, 136, 226);
        colors.selectedColor = new Color32(19, 85, 106, 211);
        colors.pressedColor = new Color32(13, 58, 77, 245);
        colors.disabledColor = new Color32(15, 29, 43, 125);
        colors.fadeDuration = .14f;
        button.colors = colors;
    }

    private void Style(string path, Mark mark, bool small = false)
    {
        var t = window.Find(path);
        if (!t) return;
        Tint(t, small);
        var group = t.GetComponent<VerticalLayoutGroup>();
        var label = t.Find("Title")?.GetComponent<TMP_Text>();
        if (!group || !label) return;
        var padding = group.padding;
        var anchor = group.childAlignment;
        var oldColor = label.color;
        var oldSize = label.fontSize;
        restore.Add(() =>
        {
            if (group) { group.padding = padding; group.childAlignment = anchor; }
            if (label) { label.color = oldColor; label.fontSize = oldSize; }
        });
        group.childAlignment = TextAnchor.MiddleLeft;
        group.padding = new RectOffset(small ? 93 : 153, small ? 12 : 94, padding.top, padding.bottom);
        label.color = small ? new Color32(207, 230, 240, 255) : new Color32(237, 249, 255, 255);
        if (small) label.fontSize = 29;
        Icon(t, mark, small ? silver : aqua, small ? 49 : 78, 0f, small ? 40 : 64);
        if (!small) Icon(t, Mark.Arrow, silver, 904f, 0f, 28f);
        var rule = Add<Image>(t, "Waterline", small ? 243f : 486.5f, small ? 49f : 82.5f, small ? 486 : 973, 2f);
        rule.color = new Color32(114, 216, 237, 80);
    }

    private T Add<T>(Transform parent, string name, float x, float y, float width, float height) where T : Graphic
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var graphic = go.AddComponent<T>();
        Place(graphic,x,y,width,height);
        return graphic;
    }

    private void Place(Graphic g, float x, float y, float width, float height)
    {
        var go = g.gameObject;
        additions.Add(go);
        go.layer = g.transform.parent.gameObject.layer;
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        g.raycastTarget = false;
        var r = g.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0f,.5f);
        r.pivot = new Vector2(.5f,.5f);
        r.sizeDelta = new Vector2(width,height);
        r.anchoredPosition = new Vector2(x,y);
    }

    private void Icon(Transform parent, Mark mark, Color color, float x, float y, float size) =>
        Place(TideMenuGlyph.Add(parent, mark, color), x, y, size, size);

    private void Label(TMP_FontAsset font, string title, Color color, float x, float y, float width, float height,
        float size, float spacing)
    {
        var text = Add<TextMeshProUGUI>(window, title, x+width*.5f, y, width, height);
        text.font = font;
        text.color = color;
        text.fontSize = size;
        text.fontSizeMax = size;
        text.fontSizeMin = size*.65f;
        text.enableAutoSizing = true;
        text.enableWordWrapping = false;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.characterSpacing = spacing;
        text.fontStyle = FontStyles.Bold;
        text.text = title;
    }

    public void Dispose()
    {
        foreach (var go in additions)
            if (go) { go.SetActive(false); Object.Destroy(go); }
        additions.Clear();
        for (int i=restore.Count-1; i>=0; i--) restore[i]();
        restore.Clear();
        window = null;
        glass = null;
    }
}

// A dark, edge-lit pane and a slowly travelling family of tidal curves.
// Draw all the contours in one mesh instead of creating animated UI objects.
internal sealed class TideMenuPanel : MaskableGraphic
{
    private float time;
    private bool space;
    internal void Swell(float seconds, bool clear)
    {
        time = seconds;
        space = clear;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        void Strip(float x, float y, float end, float top, Color32 a, Color32 b)
        {
            int i = vh.currentVertCount;
            vh.AddVert(new Vector3(x,y), a, Vector2.zero);
            vh.AddVert(new Vector3(x,top), a, Vector2.zero);
            vh.AddVert(new Vector3(end,top), b, Vector2.zero);
            vh.AddVert(new Vector3(end,y), b, Vector2.zero);
            vh.AddTriangle(i,i+1,i+2);
            vh.AddTriangle(i,i+2,i+3);
        }
        Color32 accent = new(109,232,240,255), line = new(110,216,236,108);
        Strip(-640,-900, 514,900, new(2,13,25,251), new(3,22,39,228));
        Strip(514,-900, 721,900, new(3,22,39,228), new(3,22,39,0));
        Strip(-486,491, 486,493,line,line);
        Strip(-486,489,-348,495,accent,accent);
        Strip(-486,-680,486,-678,line,line);
        if (!space) return;
        const int steps = 152;
        for (int n=0; n<10; n++)
        for (int j=0; j<=steps; j++)
        {
            float u = j/(float)steps;
            float envelope = Mathf.Sin(u * Mathf.PI);
            float phase = u*9.5f - time*.47f + n*.14f;
            float y = -324f + (n-4.5f)*5f + envelope*(Mathf.Sin(phase)*26f +
                Mathf.Sin(phase*1.8f + time*.4f)*8f);
            float x = (u-.5f)*972f;
            Color32 tone = new(104,226,242,(byte)(Mathf.Max(0f,envelope)*(n==5 ? 205 : 22+n*7)));
            int i = vh.currentVertCount;
            var edge = tone;
            edge.a = 0;
            float half = n==5 ? 2.9f : 1.75f;
            vh.AddVert(new Vector3(x,y-half),edge,Vector2.zero);
            vh.AddVert(new Vector3(x,y),tone,Vector2.zero);
            vh.AddVert(new Vector3(x,y+half),edge,Vector2.zero);
            if (j==0) continue;
            vh.AddTriangle(i-3,i-2,i);
            vh.AddTriangle(i,i-2,i+1);
            vh.AddTriangle(i-2,i-1,i+1);
            vh.AddTriangle(i+1,i-1,i+2);
        }
    }
}
