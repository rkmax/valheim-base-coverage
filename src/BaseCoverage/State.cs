using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BaseCoverage;

/// <summary>The current layer, its shapes and its sampled field. Version changes on every recompute.</summary>
internal static class Coverage
{
    private const int SelfCheckSamples = 24;
    private const int SelfCheckReportAfter = 5;
    private const int MaxMismatchLogs = 10;

    internal static Layer Current = Layer.Apagado;
    internal static readonly Field Field = new();
    internal static readonly List<Shape> Shapes = new();
    internal static int Version;

    private static int _checks, _agree, _refreshes, _mismatchLogs;
    private static bool _reported;
    private static readonly System.Random Rng = new();
    private static readonly List<(Shape shape, float v)> Hits = new();

    internal static void Cycle()
    {
        Current = Current switch
        {
            Layer.Proteccion => Layer.Alcance,
            Layer.Alcance => Layer.Apagado,
            _ => Layer.Proteccion
        };
        if (Current == Layer.Apagado) Clear();
    }

    internal static void Refresh()
    {
        Sources.Collect(Current, Shapes);
        Field.Compute(Shapes, Plugin.GridStep.Value, Current == Layer.Proteccion);
        Version++;
        if (Current == Layer.Proteccion && Plugin.SelfCheck.Value) SelfCheck();
    }

    internal static void Clear()
    {
        Shapes.Clear();
        Field.Compute(Shapes, 1f, false);
        Version++;
    }

    /// <summary>Hover text for a world point on the protection layer, or null when nothing is known there.</summary>
    internal static string ProtectionAt(float x, float z, out bool covered)
    {
        covered = false;
        if (ZNetScene.instance == null || ZNetScene.instance.OutsideActiveArea(new Vector3(x, 0f, z))) return null;
        if (!Ground.Height(x, z, out var y)) return null;
        var p = new Vector3(x, y, z);
        var hits = Hits;
        hits.Clear();
        foreach (var s in Shapes)
        {
            if (x < s.MinX || x > s.MaxX || z < s.MinZ || z > s.MaxZ) continue;
            var v = s.Value(p);
            if (v <= 0f) continue;
            var same = -1;
            for (var i = 0; i < hits.Count; i++)
                if (hits[i].shape.Owner == s.Owner)
                    same = i;
            if (same < 0) hits.Add((s, v));
            else if (v > hits[same].v) hits[same] = (s, v);
        }
        if (hits.Count == 0) return Lang.T("Monsters can spawn here", "Aquí pueden aparecer monstruos");
        covered = true;
        hits.Sort((a, b) => b.v.CompareTo(a.v));
        var sb = new StringBuilder(Lang.T("Protected by: ", "Protegido por: "));
        for (var i = 0; i < hits.Count && i < 2; i++)
        {
            if (i > 0) sb.Append(Lang.T(" and ", " y "));
            sb.Append(hits[i].shape.Label).Append(" (").Append(Sources.Metres(hits[i].shape.Shown)).Append(')');
        }
        if (hits.Count > 2) sb.Append(" +").Append(hits.Count - 2).Append(Lang.T(" more", " más"));
        return sb.ToString();
    }

    // Compares the grid with the game's own test (EffectArea.IsPointInsideArea, a physics overlap) at
    // random sampled ground points away from the edge. Disagreement means the geometry copy is wrong.
    private static void SelfCheck()
    {
        var f = Field;
        if (f.Empty) return;
        for (var n = 0; n < SelfCheckSamples * 4 && n < f.W * f.H; n++)
        {
            var i = Rng.Next(f.W);
            var j = Rng.Next(f.H);
            var y = f.HeightAt(i, j);
            var v = f.Values[j * f.W + i];
            if (float.IsNaN(y) || float.IsInfinity(y) || v == Field.Outside || Mathf.Abs(v) < 0.5f) continue;
            var p = new Vector3(f.X0 + i * f.Step, y, f.Z0 + j * f.Step);
            var game = EffectArea.IsPointInsideArea(p, EffectArea.Type.PlayerBase) != null;
            _checks++;
            if (game == v > 0f) _agree++;
            else if (_mismatchLogs++ < MaxMismatchLogs)
                Plugin.Log.LogWarning($"Self-check mismatch at {p}: grid says {(v > 0f ? "protected" : "open")} ({v:0.00} m), " +
                                      $"EffectArea.IsPointInsideArea says {(game ? "protected" : "open")}.");
            if (_checks % SelfCheckSamples == 0) break;
        }
        if (!_reported && ++_refreshes >= SelfCheckReportAfter && _checks > 0)
        {
            _reported = true;
            Plugin.Log.LogInfo($"Self-check: {_agree} of {_checks} sampled ground points agree with EffectArea.IsPointInsideArea.");
        }
    }
}

/// <summary>What the cursor points at on the large map.</summary>
internal static class Hover
{
    private const float WorkbenchPickPx = 12f;

    internal static string Text;
    internal static Color Accent;
    internal static Object Workbench;

    internal static void Clear()
    {
        Text = null;
        Workbench = null;
    }

    internal static void Update(Minimap map)
    {
        Clear();
        if (Coverage.Current == Layer.Apagado) return;
        var image = map.m_mapImageLarge;
        if (image == null) return;
        Vector2 mouse = ZInput.pointerPosition;
        if (Hud.PanelContains(mouse)) return;
        var rt = image.rectTransform;
        if (!RectTransformUtility.RectangleContainsScreenPoint(rt, mouse, null) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, mouse, null, out var local)) return;
        var frame = new MapFrame(map, image, rt.rect);

        if (Coverage.Current == Layer.Proteccion)
        {
            var w = frame.ToWorld(local);
            Text = Coverage.ProtectionAt(w.x, w.y, out var covered);
            Accent = covered ? Style.ProtectEdge : Style.OpenAccent;
            return;
        }

        var best = WorkbenchPickPx * WorkbenchPickPx;
        foreach (var s in Coverage.Shapes)
        {
            if (s.Owner == null) continue;
            var d = (frame.ToLocal(s.A.x, s.A.z) - local).sqrMagnitude;
            if (d > best) continue;
            best = d;
            Workbench = s.Owner;
            Text = Sources.Localize(Sources.WorkbenchName) + " · " + Sources.Metres(s.R) +
                   Lang.T(" to build and repair", " para construir y reparar");
            Accent = Style.RangeEdge;
        }
    }
}
