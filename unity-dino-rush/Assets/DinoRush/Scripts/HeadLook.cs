// Applies head rotation to the camera: Cardboard gyro on the phone (built-in XR input,
// no extra packages), mouse right-drag in the editor. Double-tap / R recenters.
// PC auto view (V key): glances at each kind of animal once, otherwise looks ahead,
// and saves one screenshot per species to <project>/Screenshots (P key = manual screenshot).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace DinoRush
{
    public class HeadLook : MonoBehaviour
    {
        public float mouseSensitivity = 3f;
        [Tooltip("PC: look at the dinosaurs automatically (V key toggles)")] public bool autoLook = true;
        [Tooltip("Save one picture of every species the auto view looks at (project folder/Screenshots)")] public bool autoScreenshot = true;
        public float autoRange = 110f;
        RideController ride;
        readonly List<Component> targets = new List<Component>();
        readonly HashSet<string> seen = new HashSet<string>(), allSpecies = new HashSet<string>();
        // scripted moments the director wants the PC auto view to watch (they win over the "each species once" rule)
        public struct AutoCue { public System.Func<bool> active; public System.Func<Component> pick; public float maxAngle; }
        public static readonly List<AutoCue> Cues = new List<AutoCue>();
        bool cueMode;
        Component target; float shotAt, holdT, scanT, manualT, yawVel, pitchVel; int shots; string shotDir;
        Quaternion offset = Quaternion.identity;
        float yaw, pitch, lastTap;
        bool recenter = true;
        readonly List<InputDevice> devices = new List<InputDevice>(), hands = new List<InputDevice>();
        // VR headsets (Meta Quest via Link etc.): trigger / A / X = "click", stick press / B / Y = recenter
        public static bool ControllerClick { get; private set; }
        bool wasClick, wasRecenter;

        void ReadControllers()
        {
            bool click = false, rec = false;
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, hands);
            foreach (var h in hands)
            {
                if (!h.isValid) continue;
                if (h.TryGetFeatureValue(CommonUsages.triggerButton, out bool b) && b) click = true;
                if (h.TryGetFeatureValue(CommonUsages.primaryButton, out b) && b) click = true;
                if (h.TryGetFeatureValue(CommonUsages.secondaryButton, out b) && b) rec = true;
                if (h.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out b) && b) rec = true;
            }
            ControllerClick = click && !wasClick;
            if (rec && !wasRecenter) Recenter();
            wasClick = click; wasRecenter = rec;
        }

        void OnEnable() { Application.onBeforeRender += Apply; }
        void OnDisable() { Application.onBeforeRender -= Apply; }

        public void Recenter() { recenter = true; yaw = pitch = 0; }

        bool TryHmd(out Quaternion q)
        {
            q = Quaternion.identity;
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.HeadMounted, devices);
            foreach (var d in devices)
                if (d.isValid && (d.TryGetFeatureValue(CommonUsages.centerEyeRotation, out q) || d.TryGetFeatureValue(CommonUsages.deviceRotation, out q))) return true;
            return false;
        }

        void Update()
        {
            ReadControllers();
            try
            {
                // legacy Input Manager (set Active Input Handling to "Both" - README step 2)
                if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
                {
                    if (Time.time - lastTap < 0.35f) Recenter();
                    lastTap = Time.time;
                }
                if (Input.GetKeyDown(KeyCode.R)) Recenter();
                if (Input.GetKeyDown(KeyCode.V)) { autoLook = !autoLook; Tell(autoLook ? "자동 시점: 켜짐 (V)" : "자동 시점: 꺼짐 (V)"); }
                if (Input.GetKeyDown(KeyCode.P)) Shot("manual");
                if (!TryHmd(out _) && Input.GetMouseButton(1))
                {
                    manualT = 3f;  // mouse look pauses the auto view for a moment
                    yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
                    pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * mouseSensitivity, -80, 80);
                }
            }
            catch (System.InvalidOperationException) { /* only the new Input System is enabled */ }
            if (autoLook && !TryHmd(out _)) AutoView(Time.deltaTime);
            Apply();
        }

        void Tell(string msg) { if (!ride) ride = FindFirstObjectByType<RideController>(); if (ride) ride.Say(msg, 1.5f); }

        static bool Alive(Component c) => c && c.gameObject.activeInHierarchy;
        static string SpeciesOf(Component c) => c is DinoActor d ? d.species : "ptero";
        static Vector3 AimPoint(Component c)
        {
            if (c is DinoActor d) return Vector3.Lerp(d.transform.position + Vector3.up * Mathf.Max(0.5f, d.length * 0.15f), d.HeadPos, 0.6f);
            return c.transform.position;
        }

        void AutoView(float dt)
        {
            if (!ride) ride = FindFirstObjectByType<RideController>();
            if (manualT > 0) { manualT -= dt; return; }
            var par = transform.parent;
            if (!par || (ride && !ride.Riding)) return;
            // refresh the list of animals twice a second
            if ((scanT -= dt) <= 0)
            {
                scanT = 0.5f; targets.Clear();
                foreach (var d in FindObjectsByType<DinoActor>(FindObjectsSortMode.None)) { targets.Add(d); allSpecies.Add(d.species); }
                foreach (var p in FindObjectsByType<PteroActor>(FindObjectsSortMode.None)) { targets.Add(p); allSpecies.Add("ptero"); }
            }
            var eye = transform.position;
            // 1) scripted moments first (T-Rex roaring at you, raptors chasing from behind, ...)
            Component cue = null;
            foreach (var c in Cues)
            {
                if (c.active == null || !c.active()) continue;
                var p = c.pick != null ? c.pick() : null;
                if (Alive(p) && !Behind(par, eye, p, c.maxAngle)) { cue = p; break; }
            }
            if (cue) { if (cue != target) { target = cue; holdT = 0; shotAt = 99f; } cueMode = true; }
            else if (cueMode) { cueMode = false; target = null; }
            // 2) each kind of animal is shown once: only species not seen yet are candidates,
            // otherwise the head simply looks ahead along the ride
            if (!cueMode && target && (!Alive(target) || Vector3.Distance(eye, AimPoint(target)) > autoRange * 1.1f || holdT > 4.5f ||
                           (seen.Contains(SpeciesOf(target)) && holdT > shotAt + 1.2f) || Behind(par, eye, target, 135f)))
                target = null;
            if (!target && !cueMode)
            {
                Component best = null; float bestScore = float.MaxValue;
                foreach (var c in targets)
                {
                    if (!Alive(c) || seen.Contains(SpeciesOf(c))) continue;
                    if (c is PteroActor pa && pa.hideFromAutoView) continue;
                    var to = AimPoint(c) - eye; float dist = to.magnitude;
                    if (dist > autoRange || dist < 2f || Behind(par, eye, c, 110f)) continue;
                    var lp = par.InverseTransformDirection(to);
                    float ang = Mathf.Abs(Mathf.Atan2(lp.x, lp.z) * Mathf.Rad2Deg);
                    float score = dist + ang * 0.4f - (c is DinoActor dd ? dd.autoViewBonus : 0f);
                    if (score < bestScore) { bestScore = score; best = c; }
                }
                if (best) { target = best; holdT = 0; shotAt = 99f; }
            }
            float tyaw = 0, tpitch = 0;
            if (Alive(target))
            {
                holdT += dt;
                var lp = par.InverseTransformDirection(AimPoint(target) - eye);
                tyaw = Mathf.Atan2(lp.x, lp.z) * Mathf.Rad2Deg;
                tpitch = Mathf.Clamp(-Mathf.Atan2(lp.y, new Vector2(lp.x, lp.z).magnitude) * Mathf.Rad2Deg, -60, 60);
                // picture once the head has settled on it
                string sp = SpeciesOf(target);
                if (!seen.Contains(sp) && holdT > 0.8f && Mathf.Abs(Mathf.DeltaAngle(yaw, tyaw)) < 6f && Mathf.Abs(pitch - tpitch) < 6f)
                {
                    seen.Add(sp); shotAt = holdT;
                    if (autoScreenshot) Shot(sp);
                    var missing = new List<string>(); foreach (var a in allSpecies) if (!seen.Contains(a)) missing.Add(a);
                    Debug.Log($"[DinoRush] 자동 시점: {sp} 봄 → {seen.Count}/{allSpecies.Count}" + (missing.Count > 0 ? "  아직 못 본 공룡: " + string.Join(", ", missing) : "  🎉 전부 봤어요!"));
                }
            }
            yaw = Mathf.SmoothDampAngle(yaw, tyaw, ref yawVel, 0.45f, 220f, dt);
            pitch = Mathf.SmoothDampAngle(pitch, tpitch, ref pitchVel, 0.45f, 120f, dt);
        }

        static bool Behind(Transform par, Vector3 eye, Component c, float maxAngle)
        {
            var lp = par.InverseTransformDirection(AimPoint(c) - eye);
            return Mathf.Abs(Mathf.Atan2(lp.x, lp.z) * Mathf.Rad2Deg) > maxAngle;
        }

        void Shot(string name)
        {
            try
            {
                if (shotDir == null)
                {
                    shotDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "Screenshots", System.DateTime.Now.ToString("yyyy-MM-dd_HH-mm"));
                    System.IO.Directory.CreateDirectory(shotDir);
                }
                shots++;
                var file = System.IO.Path.Combine(shotDir, $"{shots:00}_{name}.png");
                ScreenCapture.CaptureScreenshot(file);
                Debug.Log("[DinoRush] 사진 저장: " + file);
            }
            catch (System.Exception e) { Debug.LogWarning("[DinoRush] 사진 저장 실패: " + e.Message); }
        }

        void Apply()
        {
            if (TryHmd(out var q))
            {
                if (recenter)
                {
                    // keep only the yaw part of the current pose as the new "forward"
                    var f = q * Vector3.forward; f.y = 0;
                    offset = Quaternion.Inverse(f.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(f) : Quaternion.identity);
                    recenter = false;
                }
                transform.localRotation = offset * q;
                transform.localPosition = Vector3.zero;
            }
            else transform.localRotation = Quaternion.Euler(pitch, yaw, 0);
        }
    }
}
