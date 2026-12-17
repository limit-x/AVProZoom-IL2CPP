using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

// build provenance: limit-x​‌‌​‌‌​​​‌‌​‌​​‌​‌‌​‌‌​‌​‌‌​‌​​‌​‌‌‌​‌​​​​‌​‌‌​‌​‌‌‌‌​​​

namespace AVProZoomIL2CPP
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class ZoomPlugin : BasePlugin
    {
        public const string PluginGuid = "com.limit-x.avprozoom.il2cpp";
        public const string PluginName = "AVProZoomIL2CPP";
        public const string PluginVersion = "1.0.0";
        public const string AuthorTag = "limit-x|github.com/limit-x/AVProZoom-IL2CPP|avprozoom-il2cpp-2026";

        internal static ZoomPlugin Instance;

        private ZoomLog _log;
        private DisplayZoomController _controller;
        private ConfigEntry<bool> _cfgEnabled;
        private ConfigEntry<float> _cfgStep;
        private ConfigEntry<float> _cfgMaxZoom;
        private ConfigEntry<bool> _cfgRightClickReset;
        private ConfigEntry<bool> _cfgResetOnMediaChange;
        private ConfigEntry<bool> _cfgLeftDragPan;
        private ConfigEntry<bool> _cfgVerbose;

        public override void Load()
        {
            Instance = this;
            _log = new ZoomLog(Log);
            _log.Info("============================================================");
            _log.Info(PluginName + " v" + PluginVersion + " | build=" + AuthorTag);
            _log.Info("Log file: " + _log.FilePath);
            try
            {
                _log.Info("OS: " + SystemInfo.operatingSystem +
                          " | unity=" + Application.unityVersion +
                          " | product=" + Application.productName + " v" + Application.version);
                _log.Info("CPU: " + SystemInfo.processorType + " (" + SystemInfo.processorCount + " threads)" +
                          " | GPU: " + SystemInfo.graphicsDeviceName);
                _log.Info("Screen: " + Screen.width + "x" + Screen.height + " fullscreen=" + Screen.fullScreen);
            }
            catch (Exception ex)
            {
                _log.Warn("Environment info failed: " + ex.Message);
            }

            _cfgEnabled = Config.Bind("General", "Enabled", true, "Enable zoom controls.");
            _cfgStep = Config.Bind("Zoom", "Step", 1.15f, "Zoom multiplier per mouse-wheel notch.");
            _cfgMaxZoom = Config.Bind("Zoom", "MaxZoom", 4f, "Maximum zoom factor.");
            _cfgRightClickReset = Config.Bind("Zoom", "RightClickReset", true, "Right mouse button resets zoom to 1x.");
            _cfgResetOnMediaChange = Config.Bind("Zoom", "ResetOnMediaChange", true, "Reset zoom to 1x when the playing video changes.");
            _cfgLeftDragPan = Config.Bind("Zoom", "LeftDragPan", true, "While zoomed, hold left mouse button and drag to pan the picture.");
            _cfgVerbose = Config.Bind("Log", "Verbose", true, "Write extra diagnostic details to the log.");

            _log.Info("Config: Enabled=" + _cfgEnabled.Value +
                      " Step=" + _cfgStep.Value.ToString("0.00") +
                      " MaxZoom=" + _cfgMaxZoom.Value.ToString("0.00") +
                      " RightClickReset=" + _cfgRightClickReset.Value +
                      " ResetOnMediaChange=" + _cfgResetOnMediaChange.Value +
                      " LeftDragPan=" + _cfgLeftDragPan.Value +
                      " Verbose=" + _cfgVerbose.Value);

            _controller = new DisplayZoomController(_log);
            SyncConfig();

            try
            {
                Harmony harmony = new Harmony(PluginGuid);
                MethodInfo update = typeof(EventSystem).GetMethod("Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (update == null)
                {
                    _log.Warn("EventSystem.Update not found; zoom loop disabled.");
                }
                else
                {
                    MethodInfo postfix = typeof(ZoomTickPatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
                    harmony.Patch(update, postfix: new HarmonyMethod(postfix));
                    _log.Info("Harmony patched EventSystem.Update (per-frame tick).");
                }
            }
            catch (Exception ex)
            {
                _log.Error("Harmony patch failed: " + ex);
            }

            _log.Info("Plugin loaded.");
        }

        internal void Tick()
        {
            if (_controller == null)
            {
                return;
            }
            try
            {
                SyncConfig();
                _controller.Tick();
            }
            catch (Exception ex)
            {
                _controller.ReportError(ex);
            }
        }

        private void SyncConfig()
        {
            _controller.Enabled = _cfgEnabled.Value;
            _controller.ZoomStep = _cfgStep.Value;
            _controller.MaxZoom = _cfgMaxZoom.Value;
            _controller.RightClickReset = _cfgRightClickReset.Value;
            _controller.ResetOnMediaChange = _cfgResetOnMediaChange.Value;
            _controller.LeftDragPan = _cfgLeftDragPan.Value;
            _controller.Verbose = _cfgVerbose.Value;
        }

        public override bool Unload()
        {
            try
            {
                if (_controller != null)
                {
                    _controller.Shutdown();
                }
            }
            catch
            {
            }
            if (_log != null)
            {
                _log.Info("AVProZoomIL2CPP shutting down");
            }
            return true;
        }
    }

    public static class ZoomTickPatch
    {
        private static void Postfix()
        {
            ZoomPlugin p = ZoomPlugin.Instance;
            if (p != null)
            {
                p.Tick();
            }
        }
    }
}
