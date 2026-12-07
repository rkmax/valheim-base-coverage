using System.Collections.Generic;
using UnityEngine;

namespace BaseCoverage;

/// <summary>
///     The compact panel (key, layer selector, legend) and the hover tooltip, drawn with IMGUI while
///     the large map is open. Layout is in reference units for a 1000 px tall screen.
/// </summary>
internal sealed class Hud : MonoBehaviour
{
    private const float PanelW = 328f, Margin = 32f, Pad = 14f;

    private static Rect _panelScreen; // in screen pixels, origin bottom-left (like the pointer)
    private static bool _panelShown;

    private readonly List<Texture2D> _textures = new();
    private GUIStyle _panel, _keycap, _keyText, _hint, _segOn, _segOff, _legend, _tip, _tipBox;
    private Texture2D _white, _diamond;

    internal static bool PanelContains(Vector2 screen) => _panelShown && _panelScreen.Contains(screen);

    private static float UiScale => Plugin.PanelScale.Value * Screen.height / 1000f;

    private void OnGUI()
    {
        _panelShown = false;
        var map = Minimap.instance;
        if (Player.m_localPlayer == null || map == null || map.m_mode != Minimap.MapMode.Large) return;
        if (Event.current.type != EventType.Repaint && Event.current.type != EventType.Layout) return;
        EnsureStyles();

        var s = UiScale;
        var old = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        var w = Screen.width / s;
        var h = Screen.height / s;
        DrawPanel(w, s);
        DrawTooltip(w, h, s);
        GUI.matrix = old;
    }

    private void DrawPanel(float screenW, float s)
    {
        var layer = Coverage.Current;
        var height = layer == Layer.Apagado ? 84f : 142f;
        var r = new Rect(screenW - Margin - PanelW, Margin, PanelW, height);
        _panelShown = true;
        _panelScreen = new Rect(r.x * s, Screen.height - (r.y + r.height) * s, r.width * s, r.height * s);
        GUI.Box(r, GUIContent.none, _panel);

        var key = KeyName(Plugin.Key.Value);
        var keyW = Mathf.Max(26f, _keyText.CalcSize(new GUIContent(key)).x + 10f);
        var cap = new Rect(r.x + Pad, r.y + 10f, keyW, 26f);
        GUI.Box(cap, GUIContent.none, _keycap);
        GUI.Label(cap, key, _keyText);
        GUI.Label(new Rect(cap.xMax + 10f, cap.y, 200f, 26f), Lang.T("switches layer", "cambia de capa"), _hint);

        var segW = (PanelW - 2f * Pad - 4f) / 3f;
        string[] names =
        {
            Lang.T("Protection", "Protección"), Lang.T("Range", "Alcance"), Lang.T("Off", "Apagado")
        };
        for (var i = 0; i < 3; i++)
        {
            var seg = new Rect(r.x + Pad + i * (segW + 2f), r.y + 44f, segW, 27f);
            GUI.Box(seg, names[i], (int)layer == i ? _segOn : _segOff);
        }

        if (layer == Layer.Apagado) return;
        var row1 = new Rect(r.x + Pad, r.y + 84f, PanelW - 2f * Pad, 24f);
        var row2 = new Rect(row1.x, row1.y + 26f, row1.width, 24f);
        if (layer == Layer.Proteccion)
        {
            Swatch(row1, Style.ProtectEdge, WithAlpha(Style.ProtectFill, 0.45f));
            GUI.Label(Text(row1), Lang.T("Protected: monsters do not spawn", "Protegido: no aparecen monstruos"), _legend);
            Swatch(row2, new Color32(150, 150, 150, 255), new Color(0f, 0f, 0f, 0f));
            GUI.Label(Text(row2), Lang.T("No color: monsters can spawn", "Sin color: pueden aparecer monstruos"), _legend);
        }
        else
        {
            Swatch(row1, Style.RangeEdge, WithAlpha(Style.RangeFill, 0.3f));
            GUI.Label(Text(row1), Lang.T("Range to build and repair", "Alcance para construir y reparar"), _legend);
            var old = GUI.color;
            GUI.color = Style.RangeEdge;
            GUI.DrawTexture(new Rect(row2.x + 1f, row2.y + (row2.height - 16f) / 2f, 16f, 16f), _diamond);
            GUI.color = old;
            GUI.Label(Text(row2), Sources.Localize(Sources.WorkbenchName), _legend);
        }
    }

    private static Rect Text(Rect row) => new(row.x + 28f, row.y, row.width - 28f, row.height);

    private void Swatch(Rect row, Color border, Color fill)
    {
        var b = new Rect(row.x, row.y + (row.height - 18f) / 2f, 18f, 18f);
        Fill(b, border);
        var inner = new Rect(b.x + 2f, b.y + 2f, b.width - 4f, b.height - 4f);
        Fill(inner, Style.PanelBg);
        Fill(inner, fill);
    }

    private void Fill(Rect r, Color c)
    {
        var old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, _white);
        GUI.color = old;
    }

    private void DrawTooltip(float screenW, float screenH, float s)
    {
        if (string.IsNullOrEmpty(Hover.Text)) return;
        var p = ZInput.pointerPosition;
        var at = new Vector2(p.x / s, (Screen.height - p.y) / s);
        var content = new GUIContent(Hover.Text);
        var size = _tip.CalcSize(content);
        var box = new Rect(at.x + 16f, at.y + 14f, size.x + 22f, size.y + 10f);
        if (box.xMax > screenW - 4f) box.x = at.x - 12f - box.width;
        if (box.yMax > screenH - 4f) box.y = at.y - 10f - box.height;
        GUI.Box(box, GUIContent.none, _tipBox);
        Fill(new Rect(box.x + 3f, box.y + 4f, 3f, box.height - 8f), Hover.Accent);
        GUI.Label(new Rect(box.x + 14f, box.y + 5f, size.x, size.y), content, _tip);
    }

    private static string KeyName(KeyCode key) => key switch
    {
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)key - (int)KeyCode.Alpha0).ToString(),
        KeyCode.None => "—",
        _ => key.ToString()
    };

    private static Color WithAlpha(Color c, float a) => new(c.r, c.g, c.b, a);

    private void EnsureStyles()
    {
        if (_panel != null) return;
        _white = Texture2D.whiteTexture;
        _diamond = Diamond(32);
        _panel = Box(Rounded(8, Style.PanelBg, new Color32(72, 72, 76, 230)), 8);
        _keycap = Box(Rounded(4, new Color32(68, 68, 72, 255), new Color32(150, 150, 155, 255)), 4);
        _tipBox = Box(Rounded(4, new Color32(28, 28, 30, 240), new Color32(70, 70, 74, 240)), 4);
        _segOn = Box(Rounded(4, new Color32(232, 232, 232, 255), new Color32(232, 232, 232, 255)), 4);
        _segOff = Box(Rounded(4, new Color32(56, 56, 60, 255), new Color32(96, 96, 100, 255)), 4);
        _segOn.normal.textColor = new Color32(24, 24, 26, 255);
        _segOn.fontStyle = FontStyle.Bold;
        _segOff.normal.textColor = new Color32(205, 205, 208, 255);
        foreach (var st in new[] { _segOn, _segOff })
        {
            st.alignment = TextAnchor.MiddleCenter;
            st.fontSize = 13;
        }
        _keyText = Label(13, new Color32(240, 240, 240, 255), FontStyle.Bold, TextAnchor.MiddleCenter);
        _hint = Label(13, new Color32(200, 200, 204, 255), FontStyle.Normal, TextAnchor.MiddleLeft);
        _legend = Label(14, new Color32(236, 236, 238, 255), FontStyle.Normal, TextAnchor.MiddleLeft);
        _tip = Label(14, new Color32(246, 246, 246, 255), FontStyle.Bold, TextAnchor.UpperLeft);
    }

    private static GUIStyle Label(int size, Color color, FontStyle style, TextAnchor anchor)
    {
        var st = new GUIStyle(GUI.skin.label)
        {
            fontSize = size, fontStyle = style, alignment = anchor, wordWrap = false, richText = false,
            padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0)
        };
        st.normal.textColor = color;
        return st;
    }

    private static GUIStyle Box(Texture2D tex, int r) => new()
    {
        normal = { background = tex }, border = new RectOffset(r + 1, r + 1, r + 1, r + 1),
        padding = new RectOffset(0, 0, 0, 0)
    };

    // A 9-slice background: rounded corners of radius r, a one-pixel border, antialiased.
    private Texture2D Rounded(int r, Color fill, Color border)
    {
        var size = 2 * r + 4;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
        };
        var px = new Color[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            // Distance outside the rounded rectangle's inner corner circle.
            var cx = Mathf.Clamp(x + 0.5f, r, size - r);
            var cy = Mathf.Clamp(y + 0.5f, r, size - r);
            var d = new Vector2(x + 0.5f - cx, y + 0.5f - cy).magnitude - r; // <0 inside
            var coverage = Mathf.Clamp01(0.5f - d);
            var borderMix = Mathf.Clamp01(d + 1.5f); // last pixel ring is border
            var c = Color.Lerp(fill, border, borderMix);
            c.a *= coverage;
            px[y * size + x] = c;
        }
        tex.SetPixels(px);
        tex.Apply(false);
        _textures.Add(tex);
        return tex;
    }

    // A white antialiased diamond filling the texture, tinted with GUI.color when drawn.
    private Texture2D Diamond(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
        };
        var px = new Color[size * size];
        var h = size / 2f;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var d = Mathf.Abs(x + 0.5f - h) + Mathf.Abs(y + 0.5f - h) - (h - 2f); // <0 inside
            px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d));
        }
        tex.SetPixels(px);
        tex.Apply(false);
        _textures.Add(tex);
        return tex;
    }

    private void OnDestroy()
    {
        _panelShown = false;
        foreach (var t in _textures)
            if (t != null)
                Destroy(t);
        _textures.Clear();
    }
}
