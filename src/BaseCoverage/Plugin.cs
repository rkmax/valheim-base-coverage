using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace BaseCoverage;

[BepInPlugin(Guid, Name, Version)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "rkmax.BaseCoverage";
    public const string Name = "BaseCoverage";
    public const string Version = "0.1.0";

    private const float SignatureInterval = 0.25f;
    private const float ConfigPollInterval = 2f;

    internal static ManualLogSource Log;

    internal static ConfigEntry<KeyCode> Key;
    internal static ConfigEntry<float> RefreshSeconds;
    internal static ConfigEntry<float> GridStep;
    internal static ConfigEntry<bool> GroundLayer;
    internal static ConfigEntry<float> GroundRadius;
    internal static ConfigEntry<bool> GroundOnTop;
    internal static ConfigEntry<float> PanelScale;
    internal static ConfigEntry<bool> SelfCheck;

    private Hud _hud;
    private bool _dirty = true;
    private float _nextRefresh, _nextSignature, _nextConfigPoll;
    private int _signature;
    private DateTime _configWrite;

    private void Awake()
    {
        Log = Logger;
        Key = Config.Bind("General", "Key", KeyCode.F7,
            "Cycles the layer: Protección (ground where monsters cannot spawn) -> Alcance (workbench build range) -> Apagado.");
        RefreshSeconds = Config.Bind("General", "RefreshSeconds", 1.5f,
            new ConfigDescription("Seconds between recomputes while a layer is shown. Placed or removed pieces also recompute at once.",
                new AcceptableValueRange<float>(0.5f, 10f)));
        GridStep = Config.Bind("General", "GridStep", 1f,
            new ConfigDescription("Spacing of the coverage samples, in metres. Smaller is finer and slower.",
                new AcceptableValueRange<float>(0.5f, 4f)));
        GroundLayer = Config.Bind("Ground", "Enabled", true,
            "Also draw the current layer on the terrain around you, outside the map.");
        GroundRadius = Config.Bind("Ground", "Radius", 60f,
            new ConfigDescription("Radius of the ground layer around you, in metres.", new AcceptableValueRange<float>(10f, 120f)));
        GroundOnTop = Config.Bind("Ground", "OnTop", true,
            "Draw the ground layer over buildings and plants so they do not hide it. Off: it hides behind them.");
        PanelScale = Config.Bind("Map", "PanelScale", 1f,
            new ConfigDescription("Size of the panel and tooltip on the large map.", new AcceptableValueRange<float>(0.5f, 2.5f)));
        SelfCheck = Config.Bind("Debug", "SelfCheck", true,
            "Compare a few protected/open samples with the game's own test (EffectArea.IsPointInsideArea) and log mismatches.");

        RefreshSeconds.SettingChanged += (_, _) => _dirty = true;
        GridStep.SettingChanged += (_, _) => _dirty = true;
        GroundLayer.SettingChanged += (_, _) => _dirty = true;
        GroundRadius.SettingChanged += (_, _) => Ground3D.Invalidate();
        GroundOnTop.SettingChanged += (_, _) => Ground3D.Invalidate();
        _configWrite = ConfigWriteTime();

        if (!Sources.Bound)
            Log.LogError("CraftingStation.m_allStations not found in this game version; the Alcance layer stays empty.");
        _hud = gameObject.AddComponent<Hud>();
    }

    private void Update()
    {
        var now = Time.unscaledTime;
        if (now >= _nextConfigPoll)
        {
            _nextConfigPoll = now + ConfigPollInterval;
            ReloadIfEdited();
        }

        if (Player.m_localPlayer == null)
        {
            if (!Coverage.Field.Empty) Coverage.Clear();
            Hover.Clear();
            Ground3D.Hide();
            return;
        }

        var key = Key.Value;
        if (key != KeyCode.None && ZInput.GetKeyDown(key, false) && !Typing())
        {
            Coverage.Cycle();
            _dirty = true;
        }

        var map = Minimap.instance;
        var mapLarge = map != null && map.m_mode == Minimap.MapMode.Large;
        if (map != null) MapLayer.Ensure(map);

        if (Coverage.Current != Layer.Apagado && (mapLarge || GroundLayer.Value))
        {
            if (now >= _nextSignature)
            {
                _nextSignature = now + SignatureInterval;
                var sig = Sources.Signature();
                if (sig != _signature)
                {
                    _signature = sig;
                    _dirty = true;
                }
            }
            if (_dirty || now >= _nextRefresh)
            {
                _dirty = false;
                _nextRefresh = now + RefreshSeconds.Value;
                Coverage.Refresh();
            }
        }

        if (mapLarge) Hover.Update(map);
        else Hover.Clear();
        Ground3D.Tick(Player.m_localPlayer, !mapLarge);
    }

    private static bool Typing() =>
        Console.IsVisible() || TextInput.IsVisible() || Minimap.InTextInput() || Menu.IsVisible() ||
        (Chat.instance != null && Chat.instance.HasFocus());

    private DateTime ConfigWriteTime()
    {
        var path = Config.ConfigFilePath;
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
    }

    private void ReloadIfEdited()
    {
        var write = ConfigWriteTime();
        if (write == _configWrite) return;
        _configWrite = write;
        Config.Reload();
        Log.LogInfo("Config reloaded");
    }

    // Undoes Awake so the plugin can be hot-reloaded: no Harmony patches, RPCs or files to release.
    private void OnDestroy()
    {
        if (_hud != null) Destroy(_hud);
        MapLayer.Destroy();
        Ground3D.Destroy();
        Hover.Clear();
        Coverage.Current = Layer.Apagado;
        Coverage.Clear();
    }
}

/// <summary>Colours and sizes from the approved mockups.</summary>
internal static class Style
{
    internal static readonly Color ProtectFill = new Color32(38, 140, 255, 41); // ~16 %
    internal const float ProtectFillWorld = 0.28f;
    internal static readonly Color32 ProtectEdge = new(70, 165, 255, 255);
    internal static readonly Color RangeFill = new Color32(245, 226, 140, 26); // ~10 %
    internal const float RangeFillWorld = 0.18f;
    internal static readonly Color32 RangeEdge = new(250, 236, 168, 255);
    internal static readonly Color32 Halo = new(18, 16, 10, 170);
    internal static readonly Color32 HoverCircle = new(255, 255, 250, 255);
    internal static readonly Color32 OpenAccent = new(150, 150, 150, 255);
    internal static readonly Color32 PanelBg = new(36, 36, 38, 219); // ~86 %

    // Map widths in UI units.
    internal const float ProtectEdgeWidth = 2f;
    internal const float RangeEdgeWidth = 2.5f;
    internal const float HaloWidth = 1.5f;
    internal const float HoverCircleWidth = 3f;
    internal const float Diamond = 5f;
    internal const float DiamondHover = 7f;
}
