using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BaseCoverage;

internal enum Layer
{
    Proteccion,
    Alcance,
    Apagado
}

/// <summary>
///     One covering shape. Protection shapes copy the collider PhysX tests in
///     EffectArea.IsPointInsideArea (sphere or capsule, world scale applied); build-range shapes are
///     the horizontal circle CraftingStation.HaveBuildStationInRange tests.
/// </summary>
internal sealed class Shape
{
    internal enum Kind
    {
        Sphere,
        Capsule,
        Collider,
        Circle
    }

    internal Kind Type;
    internal Vector3 A, B; // sphere/circle centre, or capsule segment ends
    internal float R;
    internal Collider Col; // Kind.Collider only
    internal float MinX, MaxX, MinZ, MaxZ;
    internal UnityEngine.Object Owner; // the piece (or object) the shape belongs to, for the hover label
    internal string Label;
    internal float Shown; // radius or range shown to the player, in metres

    /// <summary>Positive inside (metres to the edge for analytic shapes), negative outside.</summary>
    internal float Value(Vector3 p)
    {
        switch (Type)
        {
            case Kind.Sphere:
                return R - (p - A).magnitude;
            case Kind.Capsule:
                return R - DistanceToSegment(p, A, B);
            case Kind.Circle:
                var dx = p.x - A.x;
                var dz = p.z - A.z;
                return R - Mathf.Sqrt(dx * dx + dz * dz);
            default:
                if (Col == null) return -1f;
                return (Col.ClosestPoint(p) - p).sqrMagnitude < 1e-6f ? 0.5f : -0.5f;
        }
    }

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len2 = ab.sqrMagnitude;
        if (len2 < 1e-8f) return (p - a).magnitude;
        var t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return (p - (a + ab * t)).magnitude;
    }
}

/// <summary>Collects the shapes of the current layer from what the client has loaded.</summary>
internal static class Sources
{
    internal const string WorkbenchName = "$piece_workbench";

    private static readonly List<CraftingStation> AllStations =
        AccessTools.Field(typeof(CraftingStation), "m_allStations")?.GetValue(null) as List<CraftingStation>;

    private static int _triggerMask;
    private static readonly HashSet<string> LoggedKinds = new();

    internal static bool Bound => AllStations != null;

    /// <summary>Cheap fingerprint of the loaded areas and stations, to notice placed or removed pieces.</summary>
    internal static int Signature()
    {
        unchecked
        {
            var areas = EffectArea.GetAllAreas();
            var h = areas.Count * 397;
            foreach (var a in areas)
                if (a != null)
                    h = h * 31 + a.GetInstanceID();
            if (AllStations != null)
            {
                h = h * 31 + AllStations.Count;
                foreach (var s in AllStations)
                    if (s != null)
                        h = h * 31 + s.GetInstanceID();
            }
            return h;
        }
    }

    internal static void Collect(Layer layer, List<Shape> into)
    {
        into.Clear();
        if (layer == Layer.Proteccion) CollectProtection(into);
        else if (layer == Layer.Alcance) CollectWorkbenches(into);
    }

    private static void CollectProtection(List<Shape> into)
    {
        if (_triggerMask == 0) _triggerMask = LayerMask.GetMask("character_trigger");
        foreach (var area in EffectArea.GetAllAreas())
        {
            if (area == null || (area.m_type & EffectArea.Type.PlayerBase) == 0) continue;
            var col = area.GetComponent<Collider>();
            // IsPointInsideArea is a physics overlap on the character_trigger layer: a disabled,
            // inactive or re-layered collider (a placement ghost) does not count.
            if (col == null || !col.enabled || !area.gameObject.activeInHierarchy ||
                ((1 << col.gameObject.layer) & _triggerMask) == 0) continue;
            var shape = FromCollider(col);
            if (shape == null) continue;
            var piece = area.GetComponentInParent<Piece>();
            shape.Owner = piece != null ? piece : area.transform.root.gameObject;
            shape.Label = piece != null ? Localize(piece.m_name) : CleanName(area.transform.root.name);
            shape.Shown = shape.Type == Shape.Kind.Collider ? area.GetRadius() : shape.R;
            into.Add(shape);
        }
    }

    private static Shape FromCollider(Collider col)
    {
        var t = col.transform;
        var s = t.lossyScale;
        s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        Shape shape;
        switch (col)
        {
            case SphereCollider sphere:
                shape = new Shape
                {
                    Type = Shape.Kind.Sphere,
                    A = t.TransformPoint(sphere.center),
                    R = sphere.radius * Mathf.Max(s.x, Mathf.Max(s.y, s.z))
                };
                shape.B = shape.A;
                break;
            case CapsuleCollider capsule:
            {
                Vector3 axis;
                float axisScale, radial;
                switch (capsule.direction)
                {
                    case 0:
                        axis = Vector3.right;
                        axisScale = s.x;
                        radial = Mathf.Max(s.y, s.z);
                        break;
                    case 2:
                        axis = Vector3.forward;
                        axisScale = s.z;
                        radial = Mathf.Max(s.x, s.y);
                        break;
                    default:
                        axis = Vector3.up;
                        axisScale = s.y;
                        radial = Mathf.Max(s.x, s.z);
                        break;
                }
                var r = capsule.radius * radial;
                var half = Mathf.Max(capsule.height * axisScale * 0.5f - r, 0f);
                var c = t.TransformPoint(capsule.center);
                var dir = t.TransformDirection(axis).normalized;
                shape = new Shape { Type = Shape.Kind.Capsule, A = c + dir * half, B = c - dir * half, R = r };
                break;
            }
            case BoxCollider:
            case MeshCollider { convex: true }:
                shape = new Shape { Type = Shape.Kind.Collider, Col = col };
                var b = col.bounds;
                shape.MinX = b.min.x;
                shape.MaxX = b.max.x;
                shape.MinZ = b.min.z;
                shape.MaxZ = b.max.z;
                LogKind(col);
                return shape;
            default:
                LogKind(col);
                return null;
        }
        shape.MinX = Mathf.Min(shape.A.x, shape.B.x) - shape.R;
        shape.MaxX = Mathf.Max(shape.A.x, shape.B.x) + shape.R;
        shape.MinZ = Mathf.Min(shape.A.z, shape.B.z) - shape.R;
        shape.MaxZ = Mathf.Max(shape.A.z, shape.B.z) + shape.R;
        return shape;
    }

    private static void LogKind(Collider col)
    {
        var kind = col.GetType().Name;
        if (LoggedKinds.Add(kind))
            Plugin.Log.LogInfo($"PlayerBase area with a {kind} on {col.transform.root.name}: " +
                               (col is BoxCollider or MeshCollider { convex: true }
                                   ? "tested with Collider.ClosestPoint (edge not interpolated)"
                                   : "not drawn (shape not supported)"));
    }

    private static void CollectWorkbenches(List<Shape> into)
    {
        if (AllStations == null) return;
        foreach (var st in AllStations)
        {
            if (st == null || st.m_name != WorkbenchName) continue;
            var p = st.transform.position;
            var range = st.GetStationBuildRange();
            into.Add(new Shape
            {
                Type = Shape.Kind.Circle, A = p, B = p, R = range, Owner = st, Label = Localize(st.m_name),
                Shown = range, MinX = p.x - range, MaxX = p.x + range, MinZ = p.z - range, MaxZ = p.z + range
            });
        }
    }

    internal static string Localize(string token) =>
        Localization.instance != null ? Localization.instance.Localize(token) : token;

    private static string CleanName(string name)
    {
        var i = name.IndexOf("(Clone)", StringComparison.Ordinal);
        return (i >= 0 ? name.Substring(0, i) : name).Trim();
    }

    internal static string Metres(float m) => Mathf.RoundToInt(m).ToString(CultureInfo.InvariantCulture) + " m";
}

/// <summary>Terrain height from the loaded heightmaps, without physics, caching the last heightmap hit.</summary>
internal static class Ground
{
    private static Heightmap _last;

    internal static bool Height(float x, float z, out float h)
    {
        var p = new Vector3(x, 0f, z);
        if (_last != null && _last.IsPointInside(p) && _last.GetWorldHeight(p, out h)) return true;
        _last = Heightmap.FindHeightmap(p);
        if (_last != null && _last.GetWorldHeight(p, out h)) return true;
        h = 0f;
        return false;
    }
}

/// <summary>
///     Coverage of the current layer sampled on a regular grid over the loaded shapes: each sample is
///     the largest "metres inside" of any shape at the ground point (Protección) or at the station's
///     height (Alcance, horizontal distance). Level 0 is the edge, traced with marching squares.
/// </summary>
internal sealed class Field
{
    internal const float Outside = -1000f;
    private const int MaxCells = 1024 * 1024;

    internal float X0, Z0, Step; // world position of sample (0,0) and spacing
    internal int W, H;
    internal float[] Values = Array.Empty<float>();
    private float[] _heights = Array.Empty<float>();
    internal readonly List<Vector2> Edges = new(); // pairs of world (x,z) points
    internal bool Empty => W == 0;

    internal void Compute(List<Shape> shapes, float step, bool atGround)
    {
        Edges.Clear();
        W = H = 0;
        if (shapes.Count == 0) return;

        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var s in shapes)
        {
            minX = Mathf.Min(minX, s.MinX);
            maxX = Mathf.Max(maxX, s.MaxX);
            minZ = Mathf.Min(minZ, s.MinZ);
            maxZ = Mathf.Max(maxZ, s.MaxZ);
        }
        // Loaded shapes sit within a few hundred metres; a huge spread only coarsens the grid.
        while ((maxX - minX) / step * ((maxZ - minZ) / step) > MaxCells) step *= 2f;
        Step = step;
        // Snap to multiples of the step so the grid does not shimmer between refreshes.
        X0 = Mathf.Floor(minX / step) * step - step;
        Z0 = Mathf.Floor(minZ / step) * step - step;
        W = Mathf.CeilToInt((maxX - X0) / step) + 2;
        H = Mathf.CeilToInt((maxZ - Z0) / step) + 2;
        var n = W * H;
        if (Values.Length < n)
        {
            Values = new float[n];
            _heights = new float[n];
        }
        for (var i = 0; i < n; i++)
        {
            Values[i] = Outside;
            _heights[i] = float.NaN;
        }

        foreach (var s in shapes)
        {
            var i0 = Mathf.Max(0, Mathf.FloorToInt((s.MinX - X0) / step));
            var i1 = Mathf.Min(W - 1, Mathf.CeilToInt((s.MaxX - X0) / step));
            var j0 = Mathf.Max(0, Mathf.FloorToInt((s.MinZ - Z0) / step));
            var j1 = Mathf.Min(H - 1, Mathf.CeilToInt((s.MaxZ - Z0) / step));
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var k = j * W + i;
                float y;
                if (atGround)
                {
                    y = _heights[k];
                    if (float.IsNaN(y))
                    {
                        y = Ground.Height(X0 + i * step, Z0 + j * step, out var h) ? h : float.PositiveInfinity;
                        _heights[k] = y;
                    }
                    if (float.IsPositiveInfinity(y)) continue; // no terrain loaded here
                }
                else
                {
                    y = s.A.y;
                }
                var v = s.Value(new Vector3(X0 + i * step, y, Z0 + j * step));
                if (v > Values[k]) Values[k] = v;
            }
        }
        Trace();
    }

    /// <summary>Ground height used for sample (i,j), or NaN when it was never needed.</summary>
    internal float HeightAt(int i, int j) => _heights[j * W + i];

    /// <summary>Bilinear sample at a world point; Outside beyond the grid.</summary>
    internal float Sample(float x, float z)
    {
        if (W < 2) return Outside;
        var fx = (x - X0) / Step;
        var fz = (z - Z0) / Step;
        var i = Mathf.FloorToInt(fx);
        var j = Mathf.FloorToInt(fz);
        if (i < 0 || j < 0 || i >= W - 1 || j >= H - 1) return Outside;
        var tx = fx - i;
        var tz = fz - j;
        var k = j * W + i;
        var a = Mathf.Lerp(Values[k], Values[k + 1], tx);
        var b = Mathf.Lerp(Values[k + W], Values[k + W + 1], tx);
        return Mathf.Lerp(a, b, tz);
    }

    // Marching squares at level 0 with linear interpolation along each cell side.
    private void Trace()
    {
        for (var j = 0; j < H - 1; j++)
        for (var i = 0; i < W - 1; i++)
        {
            var k = j * W + i;
            float v00 = Values[k], v10 = Values[k + 1], v01 = Values[k + W], v11 = Values[k + W + 1];
            var c = (v00 > 0f ? 1 : 0) | (v10 > 0f ? 2 : 0) | (v11 > 0f ? 4 : 0) | (v01 > 0f ? 8 : 0);
            if (c == 0 || c == 15) continue;
            var x = X0 + i * Step;
            var z = Z0 + j * Step;
            // Crossing points on the bottom, right, top and left sides.
            var bottom = new Vector2(x + Cross(v00, v10) * Step, z);
            var right = new Vector2(x + Step, z + Cross(v10, v11) * Step);
            var top = new Vector2(x + Cross(v01, v11) * Step, z + Step);
            var left = new Vector2(x, z + Cross(v00, v01) * Step);
            switch (c)
            {
                case 1:
                case 14: Add(left, bottom); break;
                case 2:
                case 13: Add(bottom, right); break;
                case 3:
                case 12: Add(left, right); break;
                case 4:
                case 11: Add(right, top); break;
                case 6:
                case 9: Add(bottom, top); break;
                case 7:
                case 8: Add(left, top); break;
                case 5:
                case 10:
                    // Saddle: the cell centre decides which corners connect.
                    var centreIn = (v00 + v10 + v01 + v11) * 0.25f > 0f;
                    if ((c == 5) == centreIn)
                    {
                        Add(left, top);
                        Add(bottom, right);
                    }
                    else
                    {
                        Add(left, bottom);
                        Add(right, top);
                    }
                    break;
            }
        }
    }

    private static float Cross(float a, float b)
    {
        var d = a - b;
        return Mathf.Abs(d) < 1e-6f ? 0.5f : Mathf.Clamp01(a / d);
    }

    private void Add(Vector2 a, Vector2 b)
    {
        Edges.Add(a);
        Edges.Add(b);
    }
}
