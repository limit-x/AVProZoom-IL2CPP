using System;
using System.Collections.Generic;
using RenderHeads.Media.AVProVideo;
using UnityEngine;
using UnityEngine.UI;

namespace AVProZoomIL2CPP
{
    /// <summary>
    /// Zoom / drag-pan controller for AVProVideo's DisplayUGUI in an IL2CPP Unity game.
    /// Runs from a Harmony postfix on EventSystem.Update (no custom MonoBehaviour injection needed).
    /// Only modifies DisplayUGUI.uvRect (the video texture sampling window); never touches the
    /// Transform, Canvas, game scripts or video files.
    /// </summary>
    internal sealed class DisplayZoomController
    {
        private sealed class Entry
        {
            public DisplayUGUI Comp;
            public int InstanceId;
            public string Hierarchy;
            public string TransformInfo;
            public string CanvasInfo;
            public string ScaleModeName;
            public ScaleMode ScaleModeValue;
            public Rect BaseUv;
            public Rect RectLocal;
            public float ScreenArea;

            public bool Active;
            public bool Eligible;
            public bool HasValidTexture;
            public Texture Texture;
            public MediaPlayer Player;
            public string MediaPath;
            public bool LoggedEligible;
        }

        private sealed class ZoomState
        {
            public int InstanceId;
            public DisplayUGUI Comp;
            public string Hierarchy;
            public Rect BaseUv;
            public float Zoom = 1f;
            public float CenterX = 0.5f;
            public float CenterY = 0.5f;
            public string LastMedia;
            public List<Button> SuppressedButtons = new List<Button>();
        }

        private struct Geometry
        {
            public Rect LocalQuad;     // displayed image area in display local coordinates
            public Rect E0;            // base visible UV window
            public float FW;
            public float FH;
            public bool CopyUvDirect;  // ScaleToFit / StretchToFill: raw uvRect == visible window
            public float TexAspect;
        }

        private const float Eps = 0.0001f;

        private readonly ZoomLog _log;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Dictionary<int, ZoomState> _states = new Dictionary<int, ZoomState>();
        private float _nextScan;
        private int _lastFrame = -1;
        private float _nextErrorLog;
        private float _nextBoundaryLog;
        private bool _lastEnabled = true;

        public bool Enabled = true;
        public float ZoomStep = 1.15f;
        public float MaxZoom = 4f;
        public bool RightClickReset = true;
        public bool ResetOnMediaChange = true;
        public bool LeftDragPan = true;
        public bool Verbose = true;

        private bool _dragActive;
        private int _dragInstanceId = -1;
        private bool _dragMoved;
        private float _dragLastLocalX;
        private float _dragLastLocalY;

        public DisplayZoomController(ZoomLog log)
        {
            _log = log;
        }

        public void Shutdown()
        {
            try
            {
                RestoreAllStates("plugin shutdown");
            }
            catch (Exception ex)
            {
                _log.Error("Shutdown error: " + ex);
            }
        }

        public void ReportError(Exception ex)
        {
            float now = Time.unscaledTime;
            if (now >= _nextErrorLog)
            {
                _nextErrorLog = now + 5f;
                _log.Error("Tick exception: " + ex);
            }
        }

        public void Tick()
        {
            int frame = Time.frameCount;
            if (frame == _lastFrame)
            {
                return;
            }
            _lastFrame = frame;
            float now = Time.unscaledTime;

            if (now >= _nextScan)
            {
                _nextScan = now + 0.25f;
                Scan();
            }

            if (!Enabled && _lastEnabled && _states.Count > 0)
            {
                RestoreAllStates("config disabled");
            }
            _lastEnabled = Enabled;

            CleanupStates();

            if (Enabled)
            {
                HandleInput(now);
                HandleDrag(now);
            }
            else if (_dragActive)
            {
                EndDrag("config disabled");
            }

            ApplyStates();
        }

        // ---------- discovery ----------

        private void Scan()
        {
            var found = UnityEngine.Object.FindObjectsOfType<DisplayUGUI>();
            if (found == null)
            {
                return;
            }
            List<Entry> previous = new List<Entry>(_entries);
            List<Entry> next = new List<Entry>(found.Length);
            HashSet<int> seen = new HashSet<int>();

            for (int i = 0; i < found.Length; i++)
            {
                DisplayUGUI comp = found[i];
                if (comp == null)
                {
                    continue;
                }
                int id;
                try
                {
                    id = comp.GetInstanceID();
                }
                catch
                {
                    continue;
                }
                if (!seen.Add(id))
                {
                    continue;
                }
                Entry entry = FindEntry(previous, id);
                if (entry == null)
                {
                    entry = DescribeEntry(comp, id);
                    if (entry != null)
                    {
                        _log.Info("[display] new active DisplayUGUI '" + entry.Hierarchy + "'" +
                                  " mode=" + entry.ScaleModeName +
                                  " uv=(" + FmtRect(entry.BaseUv) + ")" +
                                  " " + entry.TransformInfo +
                                  " canvas={" + entry.CanvasInfo + "}");
                    }
                }
                if (entry != null)
                {
                    RefreshEntry(entry, comp);
                    next.Add(entry);
                }
            }

            for (int i = 0; i < previous.Count; i++)
            {
                if (!seen.Contains(previous[i].InstanceId))
                {
                    _log.Info("[display] removed/inactive DisplayUGUI '" + previous[i].Hierarchy + "'");
                }
            }

            _entries.Clear();
            _entries.AddRange(next);
        }

        private Entry DescribeEntry(DisplayUGUI comp, int id)
        {
            try
            {
                Entry e = new Entry();
                e.Comp = comp;
                e.InstanceId = id;
                e.Hierarchy = BuildHierarchy(comp.transform);
                try { e.ScaleModeValue = comp.ScaleMode; } catch { e.ScaleModeValue = ScaleMode.ScaleToFit; }
                e.ScaleModeName = e.ScaleModeValue.ToString();
                try { e.BaseUv = comp.uvRect; } catch { e.BaseUv = new Rect(0f, 0f, 1f, 1f); }
                e.TransformInfo = DescribeTransform(comp);
                e.CanvasInfo = DescribeCanvas(comp);
                e.Active = false;
                return e;
            }
            catch (Exception ex)
            {
                _log.Warn("DescribeEntry failed: " + ex.Message);
                return null;
            }
        }

        private void RefreshEntry(Entry e, DisplayUGUI comp)
        {
            try
            {
                e.Comp = comp;
                e.Active = IsActiveDisplay(comp);
                RectTransform rt = GetRectTransform(comp);
                e.RectLocal = rt != null ? rt.rect : new Rect(0f, 0f, 1f, 1f);
                e.ScreenArea = GetScreenArea(rt);
                e.ScaleModeValue = comp.ScaleMode;
                e.ScaleModeName = e.ScaleModeValue.ToString();
                e.HasValidTexture = comp.HasValidTexture();
                e.Texture = comp.mainTexture;
                e.Player = GetPlayer(comp);
                e.MediaPath = GetMediaPath(e.Player);

                bool eligible = e.Active && e.HasValidTexture && e.Texture != null && e.Texture.width > 0 && e.Texture.height > 0;
                if (eligible != e.Eligible || (eligible && !e.LoggedEligible))
                {
                    _log.Info("[display] '" + e.Hierarchy + "' eligible=" + eligible +
                              " active=" + e.Active +
                              " hasValidTexture=" + e.HasValidTexture +
                              " texture=" + (e.Texture != null ? e.Texture.width + "x" + e.Texture.height : "null") +
                              " media='" + (e.MediaPath ?? "") + "'" +
                              " area=" + e.ScreenArea.ToString("0"));
                    if (eligible)
                    {
                        e.LoggedEligible = true;
                    }
                }
                e.Eligible = eligible;
            }
            catch (Exception ex)
            {
                e.Eligible = false;
                e.Active = false;
                if (Verbose)
                {
                    _log.Warn("RefreshEntry failed: " + ex.Message);
                }
            }
        }

        private static RectTransform GetRectTransform(DisplayUGUI comp)
        {
            if (comp == null)
            {
                return null;
            }
            try
            {
                Transform tr = comp.transform;
                if (tr == null)
                {
                    return null;
                }
                return tr.TryCast<RectTransform>();
            }
            catch
            {
                return null;
            }
        }

        private static bool IsActiveDisplay(DisplayUGUI comp)
        {
            if (comp == null)
            {
                return false;
            }
            try
            {
                if (comp.gameObject == null || !comp.gameObject.activeInHierarchy)
                {
                    return false;
                }
                return comp.enabled;
            }
            catch
            {
                try
                {
                    return comp.gameObject != null && comp.gameObject.activeInHierarchy;
                }
                catch
                {
                    return false;
                }
            }
        }

        private static float GetScreenArea(RectTransform rt)
        {
            if (rt == null)
            {
                return 0f;
            }
            try
            {
                Rect r = rt.rect;
                Vector3 s = rt.lossyScale;
                return Mathf.Abs(r.width * r.height * s.x * s.y);
            }
            catch
            {
                return 0f;
            }
        }

        private static MediaPlayer GetPlayer(DisplayUGUI comp)
        {
            try
            {
                MediaPlayer p = comp.CurrentMediaPlayer;
                if (p != null)
                {
                    return p;
                }
            }
            catch
            {
            }
            try
            {
                return comp.Player;
            }
            catch
            {
                return null;
            }
        }

        private static string GetMediaPath(MediaPlayer player)
        {
            if (player == null)
            {
                return string.Empty;
            }
            try
            {
                MediaPath mp = player.MediaPath;
                if (mp != null)
                {
                    return mp.Path ?? string.Empty;
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        private static Entry FindEntry(List<Entry> list, int id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].InstanceId == id)
                {
                    return list[i];
                }
            }
            return null;
        }

        private Entry FindEntry(int id)
        {
            return FindEntry(_entries, id);
        }

        private bool IsPointerInside(Entry e, float mouseX, float mouseY)
        {
            if (e == null || e.Comp == null)
            {
                return false;
            }
            try
            {
                RectTransform rt = GetRectTransform(e.Comp);
                if (rt == null)
                {
                    return false;
                }
                Camera cam = GetCanvasCamera(e.Comp);
                return RectTransformUtility.RectangleContainsScreenPoint(rt, new Vector2(mouseX, mouseY), cam);
            }
            catch
            {
                return false;
            }
        }

        private static Camera GetCanvasCamera(DisplayUGUI comp)
        {
            try
            {
                Canvas canvas = comp.GetComponentInParent<Canvas>();
                if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    return null;
                }
                return canvas.worldCamera;
            }
            catch
            {
                return null;
            }
        }

        private Entry SelectTarget(float mouseX, float mouseY)
        {
            Entry bestContaining = null;
            float bestContainingArea = -1f;
            Entry bestAny = null;
            float bestAnyArea = -1f;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (!e.Eligible)
                {
                    continue;
                }
                float area = e.ScreenArea;
                if (area > bestAnyArea)
                {
                    bestAnyArea = area;
                    bestAny = e;
                }
                if (area > bestContainingArea && IsPointerInside(e, mouseX, mouseY))
                {
                    bestContainingArea = area;
                    bestContaining = e;
                }
            }
            return bestContaining ?? bestAny;
        }

        // ---------- input ----------

        private void HandleInput(float now)
        {
            float wheel;
            bool rmbDown = false;
            try
            {
                wheel = Input.mouseScrollDelta.y;
                if (RightClickReset)
                {
                    rmbDown = Input.GetMouseButtonDown(1);
                }
            }
            catch (Exception ex)
            {
                if (now >= _nextBoundaryLog)
                {
                    _nextBoundaryLog = now + 30f;
                    _log.Warn("Input read failed: " + ex.Message);
                }
                return;
            }

            if (Mathf.Abs(wheel) < 0.001f && !rmbDown)
            {
                return;
            }

            Vector3 mouse = Input.mousePosition;
            Entry target = SelectTarget(mouse.x, mouse.y);
            if (target == null)
            {
                if (Verbose && Mathf.Abs(wheel) >= 0.001f && now >= _nextBoundaryLog)
                {
                    _nextBoundaryLog = now + 5f;
                    _log.Verbose("Wheel input ignored: no eligible DisplayUGUI with a valid video texture.");
                }
                return;
            }

            ZoomState state;
            if (!_states.TryGetValue(target.InstanceId, out state))
            {
                if (rmbDown)
                {
                    return;
                }
                state = CreateState(target);
            }

            if (rmbDown)
            {
                RemoveState(target, state, "right-click reset");
                return;
            }

            if (Mathf.Abs(wheel) < 0.001f)
            {
                return;
            }

            Geometry g = ComputeGeometry(target);
            if (g.LocalQuad.width <= 0f || g.LocalQuad.height <= 0f)
            {
                return;
            }

            float fx = 0.5f;
            float fy = 0.5f;
            RectTransform rt = GetRectTransform(target.Comp);
            if (rt != null)
            {
                bool got;
                Vector2 localMouse;
                Camera cam = GetCanvasCamera(target.Comp);
                got = RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, new Vector2(mouse.x, mouse.y), cam, out localMouse);
                if (got)
                {
                    float nx = (localMouse.x - g.LocalQuad.x) / g.LocalQuad.width;
                    float ny = (localMouse.y - g.LocalQuad.y) / g.LocalQuad.height;
                    if (nx >= 0f && nx <= 1f && ny >= 0f && ny <= 1f)
                    {
                        fx = nx;
                        fy = ny;
                    }
                }
            }

            Rect current = ComputeWindow(g.E0, state.Zoom, state.CenterX, state.CenterY);
            float qx = current.x + fx * current.width;
            float qy = current.y + fy * current.height;

            float dir = wheel > 0f ? 1f : -1f;
            float oldZoom = state.Zoom;
            float newZoom = Mathf.Clamp(oldZoom * (dir > 0f ? ZoomStep : 1f / ZoomStep), 1f, MaxZoom);
            if (Mathf.Abs(newZoom - oldZoom) < Eps)
            {
                if (Verbose && now >= _nextBoundaryLog)
                {
                    _nextBoundaryLog = now + 1f;
                    _log.Verbose("Zoom limit reached: " + oldZoom.ToString("0.00") + "x (min=1 max=" + MaxZoom.ToString("0.00") + ")");
                }
                return;
            }

            float w2 = g.E0.width / newZoom;
            float h2 = g.E0.height / newZoom;
            float cx = qx + (0.5f - fx) * w2;
            float cy = qy + (0.5f - fy) * h2;
            cx = Mathf.Clamp(cx, g.E0.x + w2 * 0.5f, g.E0.x + g.E0.width - w2 * 0.5f);
            cy = Mathf.Clamp(cy, g.E0.y + h2 * 0.5f, g.E0.y + g.E0.height - h2 * 0.5f);

            state.Zoom = newZoom;
            state.CenterX = cx;
            state.CenterY = cy;
            state.LastMedia = target.MediaPath;

            ApplyState(target, state, g);

            Rect window = ComputeWindow(g.E0, newZoom, cx, cy);
            Rect raw = ToRawUv(window, g);
            _log.Info("zoom " + oldZoom.ToString("0.00") + "x -> " + newZoom.ToString("0.00") + "x" +
                      " anchor=(" + fx.ToString("0.00") + "," + fy.ToString("0.00") + ")" +
                      " window=(" + FmtRect(window) + ")" +
                      " rawUv=(" + FmtRect(raw) + ")" +
                      " mode=" + target.ScaleModeName +
                      " texAspect=" + g.TexAspect.ToString("0.000") +
                      " media='" + (target.MediaPath ?? "") + "'" +
                      " target='" + target.Hierarchy + "'");

            if (newZoom <= 1f + Eps)
            {
                RemoveState(target, state, "zoomed back to 1x");
            }
        }

        private void HandleDrag(float now)
        {
            if (!LeftDragPan)
            {
                if (_dragActive)
                {
                    EndDrag("drag-pan disabled");
                }
                return;
            }

            bool held;
            try
            {
                held = Input.GetMouseButton(0);
            }
            catch
            {
                return;
            }

            if (!held)
            {
                if (_dragActive)
                {
                    EndDrag("released");
                }
                return;
            }

            if (!_dragActive)
            {
                bool down;
                try
                {
                    down = Input.GetMouseButtonDown(0);
                }
                catch
                {
                    return;
                }
                if (!down)
                {
                    return;
                }

                Vector3 mouseDown = Input.mousePosition;
                Entry target = SelectTarget(mouseDown.x, mouseDown.y);
                if (target == null || !IsPointerInside(target, mouseDown.x, mouseDown.y))
                {
                    return;
                }
                ZoomState st;
                if (!_states.TryGetValue(target.InstanceId, out st) || st.Zoom <= 1f + Eps)
                {
                    return;
                }
                RectTransform rt = GetRectTransform(target.Comp);
                if (rt == null)
                {
                    return;
                }
                Vector2 local;
                Camera cam = GetCanvasCamera(target.Comp);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, new Vector2(mouseDown.x, mouseDown.y), cam, out local))
                {
                    return;
                }
                _dragActive = true;
                _dragInstanceId = target.InstanceId;
                _dragMoved = false;
                _dragLastLocalX = local.x;
                _dragLastLocalY = local.y;
                return;
            }

            Entry entry = FindEntry(_dragInstanceId);
            ZoomState state;
            if (entry == null || !entry.Eligible || !_states.TryGetValue(_dragInstanceId, out state))
            {
                EndDrag("zoom target lost");
                return;
            }
            if (state.Zoom <= 1f + Eps)
            {
                EndDrag("zoom back to 1x");
                return;
            }
            RectTransform rt2 = GetRectTransform(entry.Comp);
            if (rt2 == null)
            {
                EndDrag("target transform lost");
                return;
            }
            Vector3 mouseNow = Input.mousePosition;
            Vector2 localNow;
            Camera cam2 = GetCanvasCamera(entry.Comp);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt2, new Vector2(mouseNow.x, mouseNow.y), cam2, out localNow))
            {
                return;
            }
            float dx = localNow.x - _dragLastLocalX;
            float dy = localNow.y - _dragLastLocalY;
            _dragLastLocalX = localNow.x;
            _dragLastLocalY = localNow.y;
            if (Mathf.Abs(dx) < 1e-5f && Mathf.Abs(dy) < 1e-5f)
            {
                return;
            }

            Geometry g = ComputeGeometry(entry);
            if (g.LocalQuad.width <= 0f || g.LocalQuad.height <= 0f)
            {
                return;
            }
            Rect window = ComputeWindow(g.E0, state.Zoom, state.CenterX, state.CenterY);
            float w = g.E0.width / state.Zoom;
            float h = g.E0.height / state.Zoom;
            // Dragging the picture right moves the view window left in image UV space.
            float cx = state.CenterX - dx / g.LocalQuad.width * window.width;
            float cy = state.CenterY - dy / g.LocalQuad.height * window.height;
            cx = Mathf.Clamp(cx, g.E0.x + w * 0.5f, g.E0.x + g.E0.width - w * 0.5f);
            cy = Mathf.Clamp(cy, g.E0.y + h * 0.5f, g.E0.y + g.E0.height - h * 0.5f);

            if (!_dragMoved)
            {
                _dragMoved = true;
                _log.Info("drag start target='" + entry.Hierarchy + "' zoom=" + state.Zoom.ToString("0.00") + "x center=(" + state.CenterX.ToString("0.000") + "," + state.CenterY.ToString("0.000") + ")");
            }

            if (Mathf.Abs(cx - state.CenterX) > 1e-6f || Mathf.Abs(cy - state.CenterY) > 1e-6f)
            {
                state.CenterX = cx;
                state.CenterY = cy;
                ApplyState(entry, state, g);
            }
        }

        private void EndDrag(string reason)
        {
            if (!_dragActive)
            {
                return;
            }
            ZoomState st;
            bool hasState = _states.TryGetValue(_dragInstanceId, out st);
            bool moved = _dragMoved;
            _dragActive = false;
            _dragMoved = false;
            _dragInstanceId = -1;
            if (hasState && moved)
            {
                _log.Info("drag end (" + reason + ") zoom=" + st.Zoom.ToString("0.00") + "x center=(" + st.CenterX.ToString("0.000") + "," + st.CenterY.ToString("0.000") + ")");
            }
            else if (Verbose)
            {
                _log.Verbose("drag end (" + reason + ")" + (moved ? "" : " without movement"));
            }
        }

        private ZoomState CreateState(Entry target)
        {
            ZoomState st = new ZoomState();
            st.InstanceId = target.InstanceId;
            st.Comp = target.Comp;
            st.Hierarchy = target.Hierarchy;
            st.BaseUv = target.BaseUv;
            st.LastMedia = target.MediaPath;
            st.Zoom = 1f;
            st.CenterX = 0.5f;
            st.CenterY = 0.5f;
            _states[target.InstanceId] = st;
            SuppressBackgroundClickButtons(target, st);
            _log.Info("zoom session start target='" + st.Hierarchy + "'" +
                      " baseUv=(" + FmtRect(st.BaseUv) + ")" +
                      " scaleMode=" + target.ScaleModeName +
                      " media='" + (target.MediaPath ?? "") + "'");
            if (Mathf.Abs(st.BaseUv.x) > 0.001f || Mathf.Abs(st.BaseUv.y) > 0.001f ||
                Mathf.Abs(st.BaseUv.width - 1f) > 0.001f || Mathf.Abs(st.BaseUv.height - 1f) > 0.001f)
            {
                _log.Warn("DisplayUGUI base uvRect is not (0,0,1,1): (" + FmtRect(st.BaseUv) + "); zoom math assumes full-image base and will restore this base on reset.");
            }
            return st;
        }

        // ---------- state lifecycle ----------

        private void CleanupStates()
        {
            if (_states.Count == 0)
            {
                return;
            }
            List<int> keys = new List<int>(_states.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                ZoomState st;
                if (!_states.TryGetValue(keys[i], out st))
                {
                    continue;
                }
                Entry e = FindEntry(keys[i]);
                if (e == null || !e.Active)
                {
                    if (e == null)
                    {
                        try
                        {
                            if (st.Comp != null)
                            {
                                SetUv(st.Comp, st.BaseUv);
                                _log.Info("zoom state dropped (display disappeared) target='" + st.Hierarchy + "' restored base uv");
                            }
                        }
                        catch (Exception ex)
                        {
                            _log.Warn("restore on disappeared display failed: " + ex.Message);
                        }
                        _states.Remove(st.InstanceId);
                        RestoreBackgroundClickButtons(st, "display disappeared");
                        if (_dragActive && _dragInstanceId == st.InstanceId)
                        {
                            _dragActive = false;
                            _dragMoved = false;
                            _dragInstanceId = -1;
                        }
                    }
                    else
                    {
                        RemoveState(e, st, "display inactive");
                    }
                    continue;
                }

                if (ResetOnMediaChange && !string.IsNullOrEmpty(st.LastMedia) && !string.IsNullOrEmpty(e.MediaPath) &&
                    !string.Equals(st.LastMedia, e.MediaPath, StringComparison.Ordinal))
                {
                    RemoveState(e, st, "media changed '" + st.LastMedia + "' -> '" + e.MediaPath + "'");
                }
            }
        }

        private void ApplyStates()
        {
            if (_states.Count == 0)
            {
                return;
            }
            List<int> keys = new List<int>(_states.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                ZoomState st;
                if (!_states.TryGetValue(keys[i], out st))
                {
                    continue;
                }
                Entry e = FindEntry(keys[i]);
                if (e == null || !e.Eligible)
                {
                    continue;
                }
                Geometry g = ComputeGeometry(e);
                ApplyState(e, st, g);
            }
        }

        private void ApplyState(Entry e, ZoomState st, Geometry g)
        {
            if (e == null || e.Comp == null || !IsActiveDisplay(e.Comp))
            {
                return;
            }
            Rect window = ComputeWindow(g.E0, st.Zoom, st.CenterX, st.CenterY);
            Rect raw = ToRawUv(window, g);
            Rect current;
            try
            {
                current = e.Comp.uvRect;
            }
            catch
            {
                current = st.BaseUv;
            }
            if (!ApproxEqual(current, raw))
            {
                SetUv(e.Comp, raw);
            }
        }

        private void RemoveState(Entry e, ZoomState st, string reason)
        {
            try
            {
                if (e != null && e.Comp != null)
                {
                    if (IsActiveDisplay(e.Comp))
                    {
                        SetUv(e.Comp, st.BaseUv);
                    }
                }
                else if (st.Comp != null && IsActiveDisplay(st.Comp))
                {
                    SetUv(st.Comp, st.BaseUv);
                }
            }
            catch (Exception ex)
            {
                _LogRestoreWarning(st, ex);
            }
            _states.Remove(st.InstanceId);
            RestoreBackgroundClickButtons(st, reason);
            if (_dragActive && _dragInstanceId == st.InstanceId)
            {
                _dragActive = false;
                _dragMoved = false;
                _dragInstanceId = -1;
            }
            _log.Info("zoom reset to 1.00x (" + reason + ")" +
                      " target='" + (e != null ? e.Hierarchy : st.Hierarchy) + "'" +
                      " restoredUv=(" + FmtRect(st.BaseUv) + ")");
        }

        private void RestoreAllStates(string reason)
        {
            if (_states.Count == 0)
            {
                return;
            }
            List<int> keys = new List<int>(_states.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                ZoomState st;
                if (!_states.TryGetValue(keys[i], out st))
                {
                    continue;
                }
                Entry e = FindEntry(keys[i]);
                RemoveState(e, st, reason);
            }
        }

        /// <summary>
        /// 番外篇 PlayForm has a full-screen transparent sibling Image+Button used as the
        /// "click video to toggle control bar / dimmer" click catcher. Disable such full-screen
        /// sibling buttons while zoomed so releasing the left button after panning does not
        /// summon the controls; restore them as soon as zoom returns to 1x.
        /// </summary>
        private void SuppressBackgroundClickButtons(Entry target, ZoomState st)
        {
            if (target == null || target.Comp == null)
            {
                return;
            }
            try
            {
                Transform tr = target.Comp.transform;
                Transform parent = tr != null ? tr.parent : null;
                if (parent == null)
                {
                    return;
                }
                int count = parent.childCount;
                for (int i = 0; i < count; i++)
                {
                    Transform child = parent.GetChild(i);
                    if (child == null || child == tr)
                    {
                        continue;
                    }
                    Button btn = child.GetComponent<Button>();
                    if (btn == null || !btn.enabled)
                    {
                        continue;
                    }
                    RectTransform crt = child.TryCast<RectTransform>();
                    if (crt == null)
                    {
                        continue;
                    }
                    Vector2 amin = crt.anchorMin;
                    Vector2 amax = crt.anchorMax;
                    bool fullStretch = amin.x <= 0.01f && amin.y <= 0.01f && amax.x >= 0.99f && amax.y >= 0.99f;
                    bool huge = false;
                    if (!fullStretch)
                    {
                        Rect c = crt.rect;
                        huge = c.width >= 800f && c.height >= 600f;
                    }
                    if (!fullStretch && !huge)
                    {
                        continue;
                    }
                    btn.enabled = false;
                    st.SuppressedButtons.Add(btn);
                    _log.Info("suppressed background click button '" + child.name + "' while zoomed (stretch=" + fullStretch + ")");
                }
            }
            catch (Exception ex)
            {
                _log.Warn("suppress background click buttons failed: " + ex.Message);
            }
        }

        private void RestoreBackgroundClickButtons(ZoomState st, string reason)
        {
            if (st == null || st.SuppressedButtons == null || st.SuppressedButtons.Count == 0)
            {
                return;
            }
            for (int i = 0; i < st.SuppressedButtons.Count; i++)
            {
                try
                {
                    Button btn = st.SuppressedButtons[i];
                    if (btn != null)
                    {
                        btn.enabled = true;
                    }
                }
                catch (Exception ex)
                {
                    if (Verbose)
                    {
                        _log.Verbose("restore click button failed (" + reason + "): " + ex.Message);
                    }
                }
            }
            st.SuppressedButtons.Clear();
        }

        private void _LogRestoreWarning(ZoomState st, Exception ex)
        {
            // Display was being torn down; its uvRect no longer matters.
            if (Verbose)
            {
                _log.Verbose("Restore uvRect skipped/failed during teardown of '" + st.Hierarchy + "': " + ex.Message);
            }
        }

        private void SetUv(DisplayUGUI comp, Rect raw)
        {
            try
            {
                comp.uvRect = raw;
            }
            catch (Exception ex)
            {
                _log.Warn("SetUv failed: " + ex.Message);
            }
        }

        // ---------- geometry / uv math ----------

        private Geometry ComputeGeometry(Entry e)
        {
            Geometry g = new Geometry();
            RectTransform rt = GetRectTransform(e.Comp);
            Rect local = rt != null ? rt.rect : new Rect(0f, 0f, 1f, 1f);
            float texAspect = GetTextureAspect(e);
            if (texAspect <= Eps)
            {
                texAspect = 16f / 9f;
            }
            g.TexAspect = texAspect;
            float rectAspect = local.height > 0f ? local.width / local.height : 1f;
            bool crop = e.ScaleModeValue == ScaleMode.ScaleAndCrop;
            bool fit = e.ScaleModeValue == ScaleMode.ScaleToFit;

            if (crop)
            {
                float fw = 1f;
                float fh = 1f;
                if (rectAspect > texAspect)
                {
                    fh = texAspect / rectAspect;
                }
                else
                {
                    fw = rectAspect / texAspect;
                }
                g.FW = fw;
                g.FH = fh;
                g.E0 = new Rect(0.5f - 0.5f * fw, 0.5f - 0.5f * fh, fw, fh);
                g.LocalQuad = local;
                g.CopyUvDirect = false;
            }
            else if (fit)
            {
                g.FW = 1f;
                g.FH = 1f;
                g.E0 = new Rect(0f, 0f, 1f, 1f);
                Vector2 pivot = rt != null ? rt.pivot : new Vector2(0.5f, 0.5f);
                if (texAspect > rectAspect)
                {
                    float nh = local.width / texAspect;
                    g.LocalQuad = new Rect(local.x, local.y + (local.height - nh) * pivot.y, local.width, nh);
                }
                else
                {
                    float nw = local.height * texAspect;
                    g.LocalQuad = new Rect(local.x + (local.width - nw) * pivot.x, local.y, nw, local.height);
                }
                g.CopyUvDirect = true;
            }
            else
            {
                // StretchToFill (or unknown): DisplayUGUI stretches the image across the whole rect.
                g.FW = 1f;
                g.FH = 1f;
                g.E0 = new Rect(0f, 0f, 1f, 1f);
                g.LocalQuad = local;
                g.CopyUvDirect = true;
            }
            return g;
        }

        private float GetTextureAspect(Entry e)
        {
            Texture tex = e.Texture;
            if (tex == null)
            {
                return 0f;
            }
            float vx = tex.width;
            float vy = tex.height;
            try
            {
                MediaPlayer player = e.Player;
                if (player != null)
                {
                    ITextureProducer producer = player.TextureProducer;
                    if (producer != null)
                    {
                        float par = producer.GetTexturePixelAspectRatio();
                        if (par > 0f)
                        {
                            if (par > 1f)
                            {
                                vx *= par;
                            }
                            else
                            {
                                vy /= par;
                            }
                        }
                        string alpha = producer.GetTextureAlphaPacking().ToString();
                        string stereo = producer.GetTextureStereoPacking().ToString();
                        if (alpha == "LeftRight" || stereo == "LeftRight")
                        {
                            vx *= 0.5f;
                        }
                        else if (alpha == "TopBottom" || stereo == "TopBottom")
                        {
                            vy *= 0.5f;
                        }
                    }
                }
            }
            catch
            {
            }
            return vy > 0f ? vx / vy : 0f;
        }

        private static Rect ComputeWindow(Rect e0, float zoom, float cx, float cy)
        {
            if (zoom < 1f)
            {
                zoom = 1f;
            }
            float w = e0.width / zoom;
            float h = e0.height / zoom;
            float x = Mathf.Clamp(cx - w * 0.5f, e0.x, e0.x + e0.width - w);
            float y = Mathf.Clamp(cy - h * 0.5f, e0.y, e0.y + e0.height - h);
            return new Rect(x, y, w, h);
        }

        private static Rect ToRawUv(Rect window, Geometry g)
        {
            if (g.CopyUvDirect)
            {
                return window;
            }
            float fw = g.FW > Eps ? g.FW : 1f;
            float fh = g.FH > Eps ? g.FH : 1f;
            float x = 0.5f + (window.x - 0.5f) / fw;
            float y = 0.5f + (window.y - 0.5f) / fh;
            return new Rect(x, y, window.width / fw, window.height / fh);
        }

        // ---------- logging helpers ----------

        private static bool ApproxEqual(Rect a, Rect b)
        {
            return Mathf.Abs(a.x - b.x) < 1e-5f && Mathf.Abs(a.y - b.y) < 1e-5f &&
                   Mathf.Abs(a.width - b.width) < 1e-5f && Mathf.Abs(a.height - b.height) < 1e-5f;
        }

        private static string FmtRect(Rect r)
        {
            return r.x.ToString("0.000") + "," + r.y.ToString("0.000") + "," + r.width.ToString("0.000") + "," + r.height.ToString("0.000");
        }

        private static string BuildHierarchy(Transform t)
        {
            List<string> parts = new List<string>();
            int guard = 0;
            while (t != null && guard++ < 64)
            {
                string n = null;
                try { n = t.name; } catch { }
                if (string.IsNullOrEmpty(n))
                {
                    n = "(unnamed)";
                }
                parts.Add(n);
                try { t = t.parent; } catch { break; }
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static string DescribeTransform(DisplayUGUI comp)
        {
            try
            {
                RectTransform rt = GetRectTransform(comp);
                if (rt == null)
                {
                    return "rectTransform=null";
                }
                Rect r = rt.rect;
                Vector2 p = rt.pivot;
                Vector3 ls = rt.localScale;
                Vector3 lossy = rt.lossyScale;
                return "rect=(" + r.x.ToString("0.0") + "," + r.y.ToString("0.0") + "," + r.width.ToString("0.0") + "," + r.height.ToString("0.0") + ")" +
                       " pivot=(" + p.x.ToString("0.00") + "," + p.y.ToString("0.00") + ")" +
                       " localScale=(" + ls.x.ToString("0.00") + "," + ls.y.ToString("0.00") + ")" +
                       " lossyScale=(" + lossy.x.ToString("0.00") + "," + lossy.y.ToString("0.00") + ")";
            }
            catch (Exception ex)
            {
                return "transformInfoError=" + ex.Message;
            }
        }

        private static string DescribeCanvas(DisplayUGUI comp)
        {
            try
            {
                Canvas c = comp.GetComponentInParent<Canvas>();
                if (c == null)
                {
                    return "none";
                }
                Camera cam = c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
                return "name=" + c.name + " mode=" + c.renderMode + " camera=" + (cam != null ? cam.name : "null");
            }
            catch (Exception ex)
            {
                return "error:" + ex.Message;
            }
        }
    }
}
