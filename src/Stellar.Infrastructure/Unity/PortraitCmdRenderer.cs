using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Stellar.Infrastructure.Unity;

/// <summary>
/// Draws a set of character renderers into a <see cref="RenderTexture"/> every frame with an explicit
/// <see cref="CommandBuffer"/> — the core of what the game's <c>ZModelSnapshotRenderPass</c> does
/// (<c>setCameraMatrices</c> + <c>DrawRenderer</c>), but self-contained so it never depends on whether the game's
/// scriptable pass is enqueued. The camera is recomputed each frame from orbit/zoom state so the portrait is an
/// interactive view. Skinned meshes update their pose in <c>LateUpdate</c>, so the draw runs there.
/// </summary>
public sealed class PortraitCmdRenderer : MonoBehaviour
{
    public PortraitCmdRenderer(IntPtr ptr) : base(ptr) { }

    private static bool _registered;

    private const float ViewDist = 6f;              // fixed camera distance (ortho → distance doesn't affect scale)

    private RenderTexture? _rt;
    private Vector3 _target;
    private float _orthoHalf = 1f;                  // half-height of the orthographic view (≈ half the body height)
    private Transform? _root;                       // model root — re-scanned for late-streamed clothing meshes
    private readonly List<Renderer> _renderers = new();
    private readonly List<LODGroup> _lodGroups = new();   // cached on Rescan; LOD0 re-forced every frame (no per-frame GetComponentsInChildren)
    private int _rescan;
    private CommandBuffer? _cmd;

    private float _azimuth;      // degrees around the model (0 = front)
    private float _elevation;    // degrees up/down
    private float _zoom = 1f;     // >1 = closer
    private Vector3 _panOffset;   // look-at offset accumulated from shift+drag (camera-relative)
    private int _frame;
    private readonly List<(Renderer R, Material M, int Sub)> _drawItems = new();
    private static readonly Comparison<(Renderer R, Material M, int Sub)> ByQueue =
        (a, b) => a.M.renderQueue.CompareTo(b.M.renderQueue);
    private static readonly ShaderTagId LightModeTag = new("LightMode");
    private static readonly int WorldSpaceCameraPosId = Shader.PropertyToID("_WorldSpaceCameraPos");
    // The game's preview pass (ZModelSnapshotRenderPass) sets this constant on every material before each preview draw.
    // It is per material, not a global. Without it the shader presumably lights the model from the world sun direction,
    // which leaves the face in shadow.
    private static readonly int CameraLightParmId = Shader.PropertyToID("_CameraLightParm");
    private static readonly Vector4 CameraLightParm = new(0f, 0f, -180f, 1f);
    private readonly List<(Material M, Vector4 Before)> _savedLightParm = new();   // reused every frame (no allocation)
    private Action<string>? _log;
    // Optional per-frame creature-light injector, supplied by the host. Invoked right before the draw to write the
    // baked EHighNoon "creature RT light" shader globals into OUR command buffer — the RT-lit shader samples ONLY
    // those globals (scene Lights are ignored), so the portrait is lit independently of the surrounding world (dark
    // caves / night). Null → the draw uses whatever globals happen to be set (scene-lit).
    private System.Action<UnityEngine.Rendering.CommandBuffer, Vector3>? _lightInjector;
    // Optional per-frame SCENE-light restorer, supplied by the host. Invoked right AFTER the draw to re-push the
    // scene creature-light globals into OUR command buffer. SwitchLightType (the injector's mechanism) writes SHARED
    // shader GLOBALS that PERSIST after our cmd executes — so the game's world creature pass would otherwise inherit
    // our portrait profile. Re-recording scene lighting here makes our cmd END on scene values, so the world draws
    // read scene, not ours. Null → no re-push (only safe when the injector is also null, i.e. scene-lit already).
    private System.Action<UnityEngine.Rendering.CommandBuffer, Vector3>? _lightRestorer;
    // Renderers to EXCLUDE from the draw (the weapon meshes). Our draw is a raw CommandBuffer.DrawRenderer, which
    // IGNORES Unity render layers — so the game's SetRenderLayerMaskByRenderType / layer-mask hide can't reach it.
    // The only reliable lever is to drop the weapon renderers from our draw set. Host-populated (WeaponR/L parts).
    private readonly HashSet<Renderer> _excludeRenderers = new();

    /// <summary>Create the renderer on a hidden, dont-destroy GameObject.</summary>
    public static PortraitCmdRenderer Create(Action<string> log)
    {
        if (!_registered)
        {
            try { ClassInjector.RegisterTypeInIl2Cpp<PortraitCmdRenderer>(); } catch { /* already */ }
            Il2CppInjectedGcFix.EnsureScanned<PortraitCmdRenderer>(log);
            _registered = true;
        }
        var go = new GameObject("StellarPortraitCmdRenderer") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(go);
        var r = go.AddComponent<PortraitCmdRenderer>();
        r._log = log;
        r._cmd = new CommandBuffer { name = "StellarPortrait" };
        return r;
    }

    /// <summary>Set what to draw: the RT target and the model root (re-scanned for streamed clothing). Framing is
    /// supplied separately via <see cref="SetFraming"/> (the host derives it from the skeleton's head/foot
    /// anchors, which ignore the weapon's pose). Orbit/zoom/pan reset.</summary>
    public void SetTargets(RenderTexture rt, Transform root)
    {
        _rt = rt;
        _root = root;
        _azimuth = 0f; _elevation = 0f; _zoom = 1f; _panOffset = Vector3.zero; _frame = 0; _rescan = 0;
        Rescan();
        _log?.Invoke($"[Portrait] cmd targets: renderers={_renderers.Count}");
    }

    /// <summary>Set the look-at point + orthographic half-height (the host recomputes these over the settle window
    /// from the model's body anchors — head/foot — so the weapon never affects framing).</summary>
    public void SetFraming(Vector3 target, float orthoHalf)
    {
        _target = target;
        _orthoHalf = orthoHalf;
    }

    /// <summary>Swap the render target (when the pane resizes the RT is recreated at the new size).</summary>
    public void SetRenderTexture(RenderTexture rt) => _rt = rt;

    /// <summary>Replace the set of renderers EXCLUDED from the draw (the weapon renderers — the portrait hides the
    /// weapon by dropping them from our draw, since a raw CommandBuffer draw ignores Unity render layers so a
    /// layer-mask hide can't reach it). Null → just clear (draw everything).</summary>
    public void SetExcludedRenderers(System.Collections.Generic.IReadOnlyCollection<Renderer>? set)
    {
        _excludeRenderers.Clear();
        if (set != null)
            foreach (var r in set) if (r != null) _excludeRenderers.Add(r);
    }

    /// <summary>Supply the host's creature-light injector (or null to clear). Invoked each frame immediately before
    /// the draw so the baked EHighNoon creature-light globals land in our command buffer — the RT shader is lit
    /// purely by those globals, making the portrait independent of the surrounding scene's lighting.</summary>
    public void SetLightInjector(System.Action<UnityEngine.Rendering.CommandBuffer, Vector3>? injector) => _lightInjector = injector;

    /// <summary>Supply the host's scene-light restorer (or null to clear). Invoked each frame immediately AFTER the
    /// draw so our command buffer ENDS on scene creature-light globals — the injector's globals persist past our cmd
    /// and the game's world creature pass reads them, so without this re-push our portrait profile bleeds into the
    /// world. Pair it with the injector: null when the injector is null (nothing was overridden to restore).</summary>
    public void SetLightRestorer(System.Action<UnityEngine.Rendering.CommandBuffer, Vector3>? r) => _lightRestorer = r;

    /// <summary>Show/hide the renderer (disabled → its LateUpdate stops drawing).</summary>
    public void SetActive(bool on) { if (this != null) gameObject.SetActive(on); }

    /// <summary>Stop drawing (keeps the GameObject for reuse).</summary>
    public void ClearTargets() { _rt = null; _root = null; _renderers.Clear(); _lodGroups.Clear(); }

    // Draw the passes of a material whose LightMode tag matches the predicate. Outline/shadow/special passes are
    // excluded (drawing them all painted blue garbage). For the color phase, falls back to pass 0 if untagged.
    private void DrawPasses(Renderer r, Material m, int sub, Func<string, bool> want)
    {
        var sh = m.shader;
        var any = false;
        for (var p = 0; p < sh.passCount; p++)
        {
            if (!want(sh.FindPassTagValue(p, LightModeTag).name)) continue;
            _cmd!.DrawRenderer(r, m, sub, p);
            any = true;
        }
        if (!any && want == IsForwardColor) _cmd!.DrawRenderer(r, m, sub, 0);
    }

    private static readonly Func<string, bool> IsForwardColor = lm => lm is
        "UniversalForward" or "UniversalForwardOnly" or "ForwardLit" or "LightweightForward" or "SRPDefaultUnlit";

    private static readonly Func<string, bool> IsDepth = lm => lm is
        "DepthOnly" or "DepthNormals" or "DepthNormalsOnly";


    private void Rescan()
    {
        if (_root == null) return;
        // Cache every LODGroup and lock it to LOD0. ForceLOD(0) once per Rescan was NOT enough: the game
        // re-evaluates the clone's LOD against the MAIN camera every frame (the clone sits far from it) and
        // swaps the weapon/parts mesh back between rescans — read as the weapon rapidly resizing/jittering.
        // The cache lets EnforceLod() re-force LOD0 EVERY frame cheaply (no per-frame GetComponentsInChildren).
        _lodGroups.Clear();
        foreach (var lg in _root.GetComponentsInChildren<LODGroup>(true))
            if (lg != null) { lg.ForceLOD(0); _lodGroups.Add(lg); }
        _renderers.Clear();
        foreach (var r in _root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            // Stop sampling the world's per-object light/reflection PROBES (which override the global ambient and
            // change with day/night/menu). With probes off the renderer uses the GLOBAL ambient SH that our
            // SetLightingNow override controls → the portrait lighting is fully world-independent.
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderers.Add(r);
        }
    }

    // Re-force LOD0 on every cached LODGroup. Called each frame from LateUpdate: ForceLOD persists until
    // something re-evaluates the group, and the game does exactly that against the main camera every frame,
    // so a one-shot force lets the weapon flip back. Cheap — iterates the cached list, no allocation/scan.
    private void EnforceLod()
    {
        for (var i = 0; i < _lodGroups.Count; i++)
        {
            var lg = _lodGroups[i];
            if (lg != null) lg.ForceLOD(0);
        }
    }

    /// <summary>Orbit the camera around the model — dx spins (azimuth), dy tilts (elevation; dy &gt; 0 = pointer up).
    /// The near surface follows the pointer, so the camera goes the other way: +azimuth moves it left (the surface
    /// slides right), -elevation lowers it (the surface slides up). The opposite signs only looked right while the
    /// draw showed the FAR surface (before the 2.44.0 mirror fix).</summary>
    public void Orbit(float dx, float dy)
    {
        _azimuth += dx * 0.5f;
        _elevation = Mathf.Clamp(_elevation - dy * 0.3f, -25f, 50f);
    }

    /// <summary>Zoom — positive delta moves closer.</summary>
    public void Zoom(float delta) => _zoom = Mathf.Clamp(_zoom + delta * 0.1f, 0.4f, 3f);

    /// <summary>Pan — slide the look-at point in the camera's right/up plane (drag deltas in px).</summary>
    public void Pan(float dx, float dy)
    {
        var rot = Quaternion.Euler(_elevation, _azimuth, 0f);
        var perPixel = _rt != null && _rt.height > 0 ? 2f * (_orthoHalf / _zoom) / _rt.height : 0.004f;
        _panOffset += rot * new Vector3(-dx * perPixel, -dy * perPixel, 0f);
    }

    // Camera from orbit/zoom/pan state: world position, view matrix, and the ORTHOGRAPHIC projection — no perspective
    // foreshortening, so orbit/tilt never distorts the model's proportions (the big-head/small-legs problem). Zoom
    // scales the ortho half-height.
    // ⚠️ proj is the PLAIN OpenGL-convention matrix — NOT GL.GetGPUProjectionMatrix(...). CommandBuffer.
    // SetViewProjectionMatrices already does the platform conversion itself (depth range, reversed-Z, the
    // render-into-texture Y flip). Converting first applied it TWICE: the Y flips cancelled (looked upright — the old
    // "renderIntoTexture:true double-flips" note), but reversed-Z applied twice makes the FARTHEST surface win the
    // depth test → together with the old inverted culling the model read as a mirrored front view.
    // Quick flip-back if this Unity build turns out NOT to convert here (image upside-down / depth wrong):
    // wrap the Ortho in `GL.GetGPUProjectionMatrix(<ortho>, renderIntoTexture: false)` again.
    private void ComputeCamera(RenderTexture rt, out Vector3 camPos, out Matrix4x4 view, out Matrix4x4 proj)
    {
        var rot = Quaternion.Euler(_elevation, _azimuth, 0f);
        var lookAt = _target + _panOffset;
        camPos = lookAt + rot * new Vector3(0f, 0f, -ViewDist);
        view = Matrix4x4.TRS(camPos, Quaternion.LookRotation(lookAt - camPos, Vector3.up),
                             new Vector3(1f, 1f, -1f)).inverse;
        var aspect = (float)rt.width / rt.height;
        var halfH = _orthoHalf / _zoom;
        var halfW = halfH * aspect;
        proj = Matrix4x4.Ortho(-halfW, halfW, -halfH, halfH, 0.01f, ViewDist * 2f + 20f);
    }

    private void LateUpdate()
    {
        if (_rt == null || _cmd == null) return;
        // Re-scan the hierarchy periodically so clothing/armor meshes that stream in after adopt get picked up.
        if (++_rescan % 12 == 0) Rescan();
        EnforceLod();   // re-pin LOD0 every frame (the game re-evaluates the clone's LOD against the main camera)
        if (_renderers.Count == 0) return;
        ComputeCamera(_rt, out var camPos, out var view, out var proj);

        _cmd.Clear();
        _cmd.SetRenderTarget(_rt);
        // Transparent clear — the opaque pane backdrop is a separate solid Image behind the RawImage (see
        // BuildRenderHost), so the RT only carries the model + alpha; the model's own pixels are fully opaque.
        _cmd.ClearRenderTarget(true, true, new Color(0f, 0f, 0f, 0f));
        _cmd.SetViewProjectionMatrices(view, proj);
        // NO SetInvertCulling. The view matrix's (1,1,-1) Z-scale is exactly Unity's own worldToCameraMatrix
        // convention (camera looks down -Z in view space) — it does NOT reverse on-screen winding. The old
        // SetInvertCulling(true) culled the FRONT faces and drew only the away-facing ones (all normals pointing
        // away from the camera → broke view-angle shading such as the stockings' sheer ramp).
        // Camera position for view-dir shading (fresnel/rim, the socks' SocksSpecularRange/Step ramp). Without this
        // the shader reads the LAST game camera's position (the main camera, far from our offscreen clone). No
        // restore needed: the game's ZRenderPipeline re-sets it per camera (ZShaderPropertyId.worldSpaceCameraPos in
        // SetPerCameraShaderVariables), and our cmd runs in LateUpdate, before any camera renders. Vector4 = no alloc.
        _cmd.SetGlobalVector(WorldSpaceCameraPosId, new Vector4(camPos.x, camPos.y, camPos.z, 1f));
        // Write the fixed EHighNoon creature-light globals into our cmd right before the draw — nothing interleaves
        // between this and DrawModel, so the isolated RT render is lit by the baked preset, not the ambient scene.
        _lightInjector?.Invoke(_cmd, camPos);
        DrawModel(_cmd);
        // Re-push the SCENE creature-light globals into our cmd AFTER the draw. SwitchLightType's shader globals
        // persist once this buffer executes, so we must END the recording on scene lighting or the game's world
        // creature pass renders with our portrait profile. Recorded here (post-draw), the portrait itself is
        // unaffected — its draw was captured between the injector's push and this one.
        _lightRestorer?.Invoke(_cmd, camPos);
        // The buffer reads material values when it EXECUTES, not when it is recorded, so the set/restore wraps this call.
        try { ApplyCameraLightParm(); Graphics.ExecuteCommandBuffer(_cmd); }
        finally { RestoreCameraLightParm(); }
        // Regenerate mips after drawing so the RawImage's downscale samples a properly box-averaged level
        // (the RT is created mipmapped + Trilinear; autoGenerateMips is off because it doesn't fire for a
        // CommandBuffer draw, so we drive it explicitly each frame). This is what makes the 3×-supersampled
        // portrait read smooth rather than rough on shrink (user-flagged 2026-06-13).
        if (_rt.useMipMap) _rt.GenerateMips();
        if (++_frame == 120)
        {
            _log?.Invoke($"[Portrait] drew {_drawItems.Count} submeshes into RT (creature-lit)");
            LogDrawSet();   // one-shot per model load (frame resets in SetTargets) — after late clothing streamed in
        }
    }

    // Set the preview light direction on the materials we draw, for the duration of our own execute only. The game POOLS
    // model materials (ZResource.Utility.MaterialPool) and model objects, so a value left behind could reach a world
    // character once our model is recycled. Executing is immediate and no camera renders in between, so putting the old
    // value back straight after keeps the world untouched even if a material is shared right now.
    // A material that doesn't declare the property is skipped: once set there, it could not be unset again.
    private void ApplyCameraLightParm()
    {
        _savedLightParm.Clear();
        foreach (var (_, m, _) in _drawItems)
        {
            if (!m.HasProperty(CameraLightParmId)) continue;
            _savedLightParm.Add((m, m.GetVector(CameraLightParmId)));
            m.SetVector(CameraLightParmId, CameraLightParm);
        }
    }

    // Reverse order: a material drawn for several submeshes is saved more than once, and its FIRST save is the original.
    private void RestoreCameraLightParm()
    {
        for (var i = _savedLightParm.Count - 1; i >= 0; i--)
            _savedLightParm[i].M.SetVector(CameraLightParmId, _savedLightParm[i].Before);
        _savedLightParm.Clear();
    }

    // ONE-SHOT diagnostic (runs once per model load, never per frame): every renderer we draw, each material's
    // shader / queue / passes, and per pass its LightMode tag + whether DrawModel actually draws it (depth / colour).
    // Mirrors DrawModel's predicates exactly so a skipped pass (e.g. a stockings overlay layer on an unrecognised
    // LightMode) is visible. Allocates strings — fine, it's a single burst at load.
    private void LogDrawSet()
    {
        if (_log is null) return;
        try
        {
            foreach (var (r, m, sub) in _drawItems)
            {
                var sh = m.shader;
                var pc = sh != null ? sh.passCount : 0;
                _log($"[Portrait] draw: r='{r.name}' go='{r.gameObject.name}' sub={sub} mat='{m.name}' " +
                     $"shader='{(sh != null ? sh.name : "?")}' queue={m.renderQueue} passes={pc}");
                // Runs after RestoreCameraLightParm, so this is the game's own value, not ours. declared=False → not lit by us.
                var declared = m.HasProperty(CameraLightParmId);
                _log($"[Portrait]   _CameraLightParm declared={declared} " +
                     $"before={(declared ? m.GetVector(CameraLightParmId).ToString() : "-")}");
                if (sh == null) continue;
                var anyColor = false;
                for (var p = 0; p < pc; p++) if (IsForwardColor(sh.FindPassTagValue(p, LightModeTag).name)) anyColor = true;
                for (var p = 0; p < pc; p++)
                {
                    var lm = sh.FindPassTagValue(p, LightModeTag).name;
                    var depth = m.renderQueue < 2500 && IsDepth(lm);
                    var color = IsForwardColor(lm) || (!anyColor && p == 0);
                    _log($"[Portrait]   pass {p} LightMode='{lm}' drawn={(depth ? "depth" : color ? "color" : "NO")}");
                }
            }
        }
        catch (Exception ex) { _log($"[Portrait] draw-set dump threw: {ex.Message}"); }
    }

    // Collect (renderer, material, submesh) draw items, sort by render queue, and draw in two phases.
    private void DrawModel(CommandBuffer cmd)
    {
        _drawItems.Clear();
        foreach (var r in _renderers)
        {
            // Skip inactive renderers — LODGroup deactivates the non-current LOD GameObjects; drawing them too
            // would double-draw / flicker the weapon. (ForceLOD(0) in Rescan keeps LOD0 active.)
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (_excludeRenderers.Count > 0 && _excludeRenderers.Contains(r)) continue;   // weapon → hidden in portrait
            var mats = r.sharedMaterials;
            var n = mats != null ? mats.Length : 0;
            for (var i = 0; i < n; i++)
                if (mats![i] != null) _drawItems.Add((r, mats[i], i));
        }
        _drawItems.Sort(ByQueue);
        // Phase 1 — depth prepass for OPAQUE parts only (body, clothes, face skin; renderQueue < 2500), so the
        // model is solid/self-occluding. Transparent parts (eye cornea, hair alpha; ≥ 2500) skip it so the cornea
        // doesn't depth-occlude the iris (blank eyes).
        foreach (var (r, m, sub) in _drawItems)
            if (m.renderQueue < 2500) DrawPasses(r, m, sub, IsDepth);
        // Phase 2 — forward colour, queue-sorted (opaque first, then transparent blended on top).
        foreach (var (r, m, sub) in _drawItems)
            DrawPasses(r, m, sub, IsForwardColor);
    }
}
