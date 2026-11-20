using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BaseCoverage;

/// <summary>
///     The current layer projected on the terrain around the player: a vertex-coloured grid on the
///     same samples as the map field (heights from the loaded heightmaps), plus the edge as flat
///     ribbons. Rebuilt when the field changes or the player moves a few metres.
/// </summary>
internal static class Ground3D
{
    private const float Lift = 0.12f;
    private const float FadeMetres = 6f;
    private const float RebuildDistance = 4f;
    private const float ProtectEdgeMetres = 0.25f;
    private const float RangeEdgeMetres = 0.3f;
    private const float HaloMetres = 0.8f;

    private static GameObject _go;
    private static Mesh _mesh;
    private static Material _material;
    private static int _version = -1;
    private static bool _invalid = true;
    private static Vector3 _center;

    private static readonly List<Vector3> Verts = new();
    private static readonly List<Color32> Colors = new();
    private static readonly List<int> Tris = new();

    internal static void Invalidate() => _invalid = true;

    internal static void Hide()
    {
        if (_go != null && _go.activeSelf) _go.SetActive(false);
    }

    internal static void Tick(Player player, bool visible)
    {
        if (!visible || !Plugin.GroundLayer.Value || Coverage.Current == Layer.Apagado || Coverage.Field.Empty ||
            player.InInterior())
        {
            Hide();
            return;
        }
        if (!Ensure()) return;
        var pos = player.transform.position;
        var dx = pos.x - _center.x;
        var dz = pos.z - _center.z;
        if (_invalid || _version != Coverage.Version || dx * dx + dz * dz > RebuildDistance * RebuildDistance)
        {
            _invalid = false;
            _version = Coverage.Version;
            _center = pos;
            ApplyDepth();
            Build(pos);
        }
        if (!_go.activeSelf) _go.SetActive(true);
    }

    private static bool Ensure()
    {
        if (_material == null)
        {
            // Internal-Colored exposes blend, cull and depth state; Sprites/Default is the fallback.
            var shader = Shader.Find("Hidden/Internal-Colored");
            var full = shader != null;
            if (!full) shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                Plugin.Log.LogError("No shader for the ground layer (Hidden/Internal-Colored, Sprites/Default); it is not drawn.");
                Plugin.GroundLayer.Value = false;
                return false;
            }
            _material = new Material(shader) { name = "BaseCoverageGround", hideFlags = HideFlags.HideAndDontSave };
            if (full)
            {
                _material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                _material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                _material.SetInt("_Cull", (int)CullMode.Off);
                _material.SetInt("_ZWrite", 0);
            }
            Plugin.Log.LogInfo("Ground layer shader: " + shader.name);
        }
        if (_mesh == null)
        {
            _mesh = new Mesh { name = "BaseCoverageGround", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
        }
        if (_go == null)
        {
            _go = new GameObject("BaseCoverageGround");
            _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var r = _go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _invalid = true;
        }
        return true;
    }

    private static void ApplyDepth()
    {
        if (_material == null) return;
        var onTop = Plugin.GroundOnTop.Value;
        if (_material.HasProperty("_ZTest"))
            _material.SetInt("_ZTest", (int)(onTop ? CompareFunction.Always : CompareFunction.LessEqual));
        _material.renderQueue = onTop ? 3900 : 3000;
    }

    private static void Build(Vector3 pos)
    {
        Verts.Clear();
        Colors.Clear();
        Tris.Clear();
        var f = Coverage.Field;
        var protect = Coverage.Current == Layer.Proteccion;
        var radius = Plugin.GroundRadius.Value;
        var step = f.Step;
        var fill = (Color32)(protect ? Style.ProtectFill : Style.RangeFill);
        var fillAlpha = protect ? Style.ProtectFillWorld : Style.RangeFillWorld;

        // The grid shares the field's samples, so in-world and map agree point by point.
        var ci = Mathf.RoundToInt((pos.x - f.X0) / step);
        var cj = Mathf.RoundToInt((pos.z - f.Z0) / step);
        var n = Mathf.CeilToInt(radius / step);
        var side = 2 * n + 1;
        for (var jj = -n; jj <= n; jj++)
        for (var ii = -n; ii <= n; ii++)
        {
            int i = ci + ii, j = cj + jj;
            var x = f.X0 + i * step;
            var z = f.Z0 + j * step;
            var inGrid = i >= 0 && j >= 0 && i < f.W && j < f.H;
            var v = inGrid ? f.Values[j * f.W + i] : Field.Outside;
            var y = inGrid ? f.HeightAt(i, j) : float.NaN;
            if (float.IsNaN(y) || float.IsInfinity(y)) y = Ground.Height(x, z, out var h) ? h : pos.y;
            var a = v > 0f ? fillAlpha * Fade(x, z, pos, radius) : 0f;
            Verts.Add(new Vector3(x, y + Lift, z));
            Colors.Add(new Color32(fill.r, fill.g, fill.b, (byte)(a * 255f)));
        }
        for (var j = 0; j < side - 1; j++)
        for (var i = 0; i < side - 1; i++)
        {
            var k = j * side + i;
            if (Colors[k].a == 0 && Colors[k + 1].a == 0 && Colors[k + side].a == 0 && Colors[k + side + 1].a == 0)
                continue;
            Tris.Add(k);
            Tris.Add(k + side);
            Tris.Add(k + side + 1);
            Tris.Add(k + side + 1);
            Tris.Add(k + 1);
            Tris.Add(k);
        }

        if (protect)
        {
            AddEdges(f, pos, radius, ProtectEdgeMetres, Style.ProtectEdge);
        }
        else
        {
            AddEdges(f, pos, radius, HaloMetres, Style.Halo);
            AddEdges(f, pos, radius, RangeEdgeMetres, Style.RangeEdge);
        }

        _mesh.Clear();
        _mesh.SetVertices(Verts);
        _mesh.SetColors(Colors);
        _mesh.SetTriangles(Tris, 0, true);
    }

    // Flat ribbons along the edge, lifted a bit more than the fill so they read over it.
    private static void AddEdges(Field f, Vector3 pos, float radius, float width, Color32 c)
    {
        var e = f.Edges;
        var half = width * 0.5f;
        for (var i = 0; i + 1 < e.Count; i += 2)
        {
            var a = e[i];
            var b = e[i + 1];
            var mid = (a + b) * 0.5f;
            var fade = Fade(mid.x, mid.y, pos, radius);
            if (fade <= 0f) continue;
            var d = b - a;
            var len = d.magnitude;
            if (len < 1e-4f) continue;
            var dir = d / len;
            a -= dir * half; // overlap neighbours so joints have no gaps
            b += dir * half;
            var nrm = new Vector2(-dir.y, dir.x) * half;
            var ya = (Ground.Height(a.x, a.y, out var ha) ? ha : pos.y) + Lift * 1.5f;
            var yb = (Ground.Height(b.x, b.y, out var hb) ? hb : pos.y) + Lift * 1.5f;
            var k = Verts.Count;
            Verts.Add(new Vector3(a.x - nrm.x, ya, a.y - nrm.y));
            Verts.Add(new Vector3(a.x + nrm.x, ya, a.y + nrm.y));
            Verts.Add(new Vector3(b.x + nrm.x, yb, b.y + nrm.y));
            Verts.Add(new Vector3(b.x - nrm.x, yb, b.y - nrm.y));
            var col = new Color32(c.r, c.g, c.b, (byte)(c.a * fade));
            for (var q = 0; q < 4; q++) Colors.Add(col);
            Tris.Add(k);
            Tris.Add(k + 1);
            Tris.Add(k + 2);
            Tris.Add(k + 2);
            Tris.Add(k + 3);
            Tris.Add(k);
        }
    }

    // 1 inside the radius, fading to 0 over the last metres.
    private static float Fade(float x, float z, Vector3 pos, float radius)
    {
        var dx = x - pos.x;
        var dz = z - pos.z;
        return Mathf.Clamp01((radius - Mathf.Sqrt(dx * dx + dz * dz)) / FadeMetres);
    }

    internal static void Destroy()
    {
        if (_go != null) Object.Destroy(_go);
        if (_mesh != null) Object.Destroy(_mesh);
        if (_material != null) Object.Destroy(_material);
        _go = null;
        _mesh = null;
        _material = null;
        _version = -1;
        _invalid = true;
    }
}
