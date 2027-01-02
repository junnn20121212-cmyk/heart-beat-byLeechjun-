// Applies head rotation to the camera: Cardboard gyro on the phone (built-in XR input,
// no extra packages), mouse right-drag in the editor. Double-tap / R recenters.
// P key saves a screenshot to <project>/Screenshots.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace DinoRush
{
    public class HeadLook : MonoBehaviour
    {
        public float mouseSensitivity = 3f;
        int shots; string shotDir;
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
                if (Input.GetKeyDown(KeyCode.P)) Shot("manual");
                if (!TryHmd(out _) && Input.GetMouseButton(1))
                {
                    yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
                    pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * mouseSensitivity, -80, 80);
                }
            }
            catch (System.InvalidOperationException) { /* only the new Input System is enabled */ }
            Apply();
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
