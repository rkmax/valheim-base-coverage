using UnityEngine;
using UnityEngine.UI;

namespace BaseCoverage;

/// <summary>World (x,z) to positions inside a map image, the same arithmetic as Minimap.WorldToMapPoint + MapPointToLocalGuiPos.</summary>
internal readonly struct MapFrame
{
    private readonly float _texSize, _pixelSize;
    private readonly Rect _uv, _rect;

    internal MapFrame(Minimap map, RawImage image, Rect rect)
    {
        _texSize = map.m_textureSize;
        _pixelSize = map.m_pixelSize;
        _uv = image.uvRect;
        _rect = rect;
    }

    internal Vector2 ToLocal(float x, float z)
    {
        var mx = (x / _pixelSize + _texSize * 0.5f) / _texSize;
        var my = (z / _pixelSize + _texSize * 0.5f) / _texSize;
        return new Vector2(_rect.xMin + (mx - _uv.xMin) / _uv.width * _rect.width,
            _rect.yMin + (my - _uv.yMin) / _uv.height * _rect.height);
    }

    internal Vector2 ToWorld(Vector2 local)
    {
        var mx = _uv.xMin + (local.x - _rect.xMin) / _rect.width * _uv.width;
        var my = _uv.yMin + (local.y - _rect.yMin) / _rect.height * _uv.height;
        return new Vector2((mx * _texSize - _texSize * 0.5f) * _pixelSize, (my * _texSize - _texSize * 0.5f) * _pixelSize);
    }

    /// <summary>UI pixels per world metre.</summary>
    internal float Scale => _rect.width / (_uv.width * _texSize * _pixelSize);
}

/// <summary>The coverage fill: one textured quad over the map image, clipped to it.</summary>
internal sealed class MapFill : MaskableGraphic
{
    internal Minimap Map;
    internal RawImage Image;
    private Texture2D _tex;
    private Color32[] _pixels = new Color32[0];
    private int _version = -1;
    private Rect _lastUv;
    private Vector2 _lastSize;
    private Layer _layer;

    public override Texture mainTexture => _tex != null ? _tex : s_WhiteTexture;

    private void LateUpdate()
    {
        if (Map == null || Image == null) return;
        var uv = Image.uvRect;
        var size = rectTransform.rect.size;
        if (Coverage.Version == _version && uv == _lastUv && size == _lastSize) return;
        if (Coverage.Version != _version)
        {
            _version = Coverage.Version;
            RebuildTexture();
        }
        _lastUv = uv;
        _lastSize = size;
        SetVerticesDirty();
    }

    private void RebuildTexture()
    {
        var f = Coverage.Field;
        _layer = Coverage.Current;
        if (f.Empty || _layer == Layer.Apagado) return;
        if (_tex == null || _tex.width != f.W || _tex.height != f.H)
        {
            if (_tex != null) Destroy(_tex);
            _tex = new Texture2D(f.W, f.H, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "BaseCoverageFill"
            };
        }
        var n = f.W * f.H;
        if (_pixels.Length != n) _pixels = new Color32[n];
        var c = (Color32)(_layer == Layer.Proteccion ? Style.ProtectFill : Style.RangeFill);
        var inside = new Color32(c.r, c.g, c.b, 255);
        // Outside keeps the colour with alpha 0 so bilinear filtering does not darken the edge.
        var outside = new Color32(c.r, c.g, c.b, 0);
        for (var k = 0; k < n; k++) _pixels[k] = f.Values[k] > 0f ? inside : outside;
        _tex.SetPixels32(_pixels);
        _tex.Apply(false);
        color = new Color(1f, 1f, 1f, _layer == Layer.Proteccion ? Style.ProtectFill.a : Style.RangeFill.a);
        SetMaterialDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var f = Coverage.Field;
        if (Map == null || Image == null || _tex == null || f.Empty || Coverage.Current == Layer.Apagado ||
            _tex.width != f.W || _tex.height != f.H) return;
        var rect = rectTransform.rect;
        var frame = new MapFrame(Map, Image, rect);
        // Pixel centres sit on the samples, so the texture spans half a step past the outer samples.
        var x0 = f.X0 - f.Step * 0.5f;
        var z0 = f.Z0 - f.Step * 0.5f;
        var x1 = x0 + f.W * f.Step;
        var z1 = z0 + f.H * f.Step;
        var a = frame.ToLocal(x0, z0);
        var b = frame.ToLocal(x1, z1);
        var q = Rect.MinMaxRect(Mathf.Max(a.x, rect.xMin), Mathf.Max(a.y, rect.yMin), Mathf.Min(b.x, rect.xMax),
            Mathf.Min(b.y, rect.yMax));
        if (q.width <= 0f || q.height <= 0f) return;
        Vector2 Uv(Vector2 p) => new((p.x - a.x) / (b.x - a.x), (p.y - a.y) / (b.y - a.y));
        var v = UIVertex.simpleVert;
        v.color = color;
        foreach (var p in new[] { q.min, new Vector2(q.xMin, q.yMax), q.max, new Vector2(q.xMax, q.yMin) })
        {
            v.position = p;
            v.uv0 = Uv(p);
            vh.AddVert(v);
        }
        vh.AddTriangle(0, 1, 2);
        vh.AddTriangle(2, 3, 0);
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (_tex != null) Destroy(_tex);
    }
}

/// <summary>Edges, workbench diamonds and the hovered workbench circle, as vertex-coloured quads.</summary>
internal sealed class MapLines : MaskableGraphic
{
    private const int MaxVerts = 65000;
    private const int CircleSegments = 72;

    internal Minimap Map;
    internal RawImage Image;
    private int _version = -1;
    private Rect _lastUv;
    private Vector2 _lastSize;
    private Object _lastHover;
    private bool _warned;
    private Rect _clip;

    private void LateUpdate()
    {
        if (Map == null || Image == null) return;
        var uv = Image.uvRect;
        var size = rectTransform.rect.size;
        var hover = Hover.Workbench;
        if (Coverage.Version == _version && uv == _lastUv && size == _lastSize && hover == _lastHover) return;
        _version = Coverage.Version;
        _lastUv = uv;
        _lastSize = size;
        _lastHover = hover;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var f = Coverage.Field;
        if (Map == null || Image == null || Coverage.Current == Layer.Apagado) return;
        var rect = rectTransform.rect;
        _clip = rect;
        var frame = new MapFrame(Map, Image, rect);

        if (Coverage.Current == Layer.Proteccion)
        {
            AddEdges(vh, f, frame, Style.ProtectEdgeWidth, Style.ProtectEdge);
            return;
        }

        AddEdges(vh, f, frame, (Style.RangeEdgeWidth + 2f * Style.HaloWidth), Style.Halo);
        AddEdges(vh, f, frame, Style.RangeEdgeWidth, Style.RangeEdge);
        foreach (var shape in Coverage.Shapes)
        {
            if (shape.Owner == null) continue;
            var hovered = shape.Owner == Hover.Workbench;
            var c = frame.ToLocal(shape.A.x, shape.A.z);
            if (hovered)
            {
                var r = shape.R * frame.Scale;
                AddCircle(vh, c, r, (Style.HoverCircleWidth + 2f * Style.HaloWidth), Style.Halo);
                AddCircle(vh, c, r, Style.HoverCircleWidth, Style.HoverCircle);
            }
            var d = (hovered ? Style.DiamondHover : Style.Diamond);
            AddDiamond(vh, c, d + 1.5f, Style.Halo);
            AddDiamond(vh, c, d, hovered ? Style.HoverCircle : Style.RangeEdge);
        }
    }

    private void AddEdges(VertexHelper vh, Field f, MapFrame frame, float width, Color32 c)
    {
        var e = f.Edges;
        var half = width * 0.5f;
        for (var i = 0; i + 1 < e.Count; i += 2)
        {
            var a = frame.ToLocal(e[i].x, e[i].y);
            var b = frame.ToLocal(e[i + 1].x, e[i + 1].y);
            if (!ClipSegment(ref a, ref b, _clip)) continue;
            if (!AddSegment(vh, a, b, half, c)) return;
        }
    }

    private void AddCircle(VertexHelper vh, Vector2 c, float r, float width, Color32 col)
    {
        var prev = c + new Vector2(r, 0f);
        for (var i = 1; i <= CircleSegments; i++)
        {
            var t = i * Mathf.PI * 2f / CircleSegments;
            var p = c + new Vector2(Mathf.Cos(t) * r, Mathf.Sin(t) * r);
            var a = prev;
            var b = p;
            prev = p;
            if (ClipSegment(ref a, ref b, _clip) && !AddSegment(vh, a, b, width * 0.5f, col)) return;
        }
    }

    private void AddDiamond(VertexHelper vh, Vector2 c, float r, Color32 col)
    {
        if (!_clip.Contains(c) || vh.currentVertCount + 4 > MaxVerts) return;
        var i = vh.currentVertCount;
        var v = UIVertex.simpleVert;
        v.color = col;
        v.position = c + new Vector2(0f, r);
        vh.AddVert(v);
        v.position = c + new Vector2(r, 0f);
        vh.AddVert(v);
        v.position = c + new Vector2(0f, -r);
        vh.AddVert(v);
        v.position = c + new Vector2(-r, 0f);
        vh.AddVert(v);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i + 2, i + 3, i);
    }

    // A quad of width 2*half from a to b, extended by half at both ends so joints have no gaps.
    private bool AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float half, Color32 c)
    {
        if (vh.currentVertCount + 4 > MaxVerts)
        {
            if (!_warned) Plugin.Log.LogWarning("Too many edge segments on screen; some are not drawn.");
            _warned = true;
            return false;
        }
        var d = b - a;
        var len = d.magnitude;
        var dir = len > 1e-4f ? d / len : Vector2.right;
        var n = new Vector2(-dir.y, dir.x) * half;
        a -= dir * half;
        b += dir * half;
        var i = vh.currentVertCount;
        var v = UIVertex.simpleVert;
        v.color = c;
        v.position = a - n;
        vh.AddVert(v);
        v.position = a + n;
        vh.AddVert(v);
        v.position = b + n;
        vh.AddVert(v);
        v.position = b - n;
        vh.AddVert(v);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i + 2, i + 3, i);
        return true;
    }

    // Liang-Barsky: trims a..b to the part inside r; false when none of it is.
    private static bool ClipSegment(ref Vector2 a, ref Vector2 b, Rect r)
    {
        float t0 = 0f, t1 = 1f;
        var d = b - a;
        if (!ClipEdge(-d.x, a.x - r.xMin, ref t0, ref t1) || !ClipEdge(d.x, r.xMax - a.x, ref t0, ref t1) ||
            !ClipEdge(-d.y, a.y - r.yMin, ref t0, ref t1) || !ClipEdge(d.y, r.yMax - a.y, ref t0, ref t1))
            return false;
        var start = a;
        a = start + t0 * d;
        b = start + t1 * d;
        return true;
    }

    private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
    {
        if (p == 0f) return q >= 0f;
        var t = q / p;
        if (p < 0f)
        {
            if (t > t1) return false;
            if (t > t0) t0 = t;
        }
        else
        {
            if (t < t0) return false;
            if (t < t1) t1 = t;
        }
        return true;
    }
}

/// <summary>Creates the two map graphics under the large map image, below the pins.</summary>
internal static class MapLayer
{
    private static MapFill _fill;
    private static MapLines _lines;

    internal static void Ensure(Minimap map)
    {
        if (_fill != null && _fill.Map == map) return;
        Destroy();
        var image = map.m_mapImageLarge;
        if (image == null) return;
        _lines = Create<MapLines>(image, "BaseCoverageLines");
        _lines.Map = map;
        _lines.Image = image;
        _fill = Create<MapFill>(image, "BaseCoverageFill");
        _fill.Map = map;
        _fill.Image = image;
    }

    private static T Create<T>(RawImage image, string name) where T : MaskableGraphic
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = image.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(image.transform, false);
        rt.SetAsFirstSibling(); // the fill ends up first, the lines above it, pins above both
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var g = go.AddComponent<T>();
        g.raycastTarget = false;
        g.color = Color.white;
        return g;
    }

    internal static void Destroy()
    {
        if (_fill != null) Object.Destroy(_fill.gameObject);
        if (_lines != null) Object.Destroy(_lines.gameObject);
        _fill = null;
        _lines = null;
    }
}
