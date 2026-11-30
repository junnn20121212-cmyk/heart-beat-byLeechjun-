// Menu "DinoRush > 5. 영화 같은 화면": one look for everything (downloaded dinosaurs,
// trees, terrain): ACES tone mapping, soft bloom, warm white balance, gentle contrast,
// vignette, atmospheric haze, longer and smoother shadows, anti-aliasing.
// Also run automatically at the end of "1. 씬 자동 만들기".
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DinoRush.EditorTools
{
    public static class DinoCinematic
    {
        const string ProfilePath = "Assets/DinoRush/Generated/DinoRushCinematic.asset";

        [MenuItem("DinoRush/5. 영화 같은 화면 (색감 통일)")]
        static void Menu()
        {
            Apply();
            EditorUtility.DisplayDialog("DinoRush", "영화 같은 화면을 적용했어요!\n\n• 색감: ACES 톤매핑, 빛 번짐, 따뜻한 햇빛, 대비\n• 공기: 멀리 갈수록 옅은 안개\n• 그림자: 더 멀리, 더 부드럽게\n\nCtrl+S 로 저장하고 ▶ Play 해보세요.\n(되돌리려면 Hierarchy 의 'DinoRush Cinematic' 을 지우면 돼요)", "확인");
        }

        public static void Apply()
        {
            // ---- post-processing profile ----
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            AssetDatabase.DeleteAsset(ProfilePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);

            var tm = profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var bloom = profile.Add<Bloom>(true); bloom.threshold.Override(1.0f); bloom.intensity.Override(0.45f); bloom.scatter.Override(0.65f);
            var ca = profile.Add<ColorAdjustments>(true); ca.postExposure.Override(0.25f); ca.contrast.Override(14f); ca.saturation.Override(-6f);
            var wb = profile.Add<WhiteBalance>(true); wb.temperature.Override(7f); wb.tint.Override(2f);
            var smh = profile.Add<ShadowsMidtonesHighlights>(true);
            smh.shadows.Override(new Vector4(0.96f, 1.0f, 1.06f, 0f));      // slightly cool shadows
            smh.highlights.Override(new Vector4(1.05f, 1.0f, 0.94f, 0f));   // warm sunlit highlights
            var vig = profile.Add<Vignette>(true); vig.intensity.Override(0.2f); vig.smoothness.Override(0.45f);
            foreach (var c in profile.components) { c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy; AssetDatabase.AddObjectToAsset(c, profile); }
            EditorUtility.SetDirty(profile);

            var go = GameObject.Find("DinoRush Cinematic");
            if (!go) go = new GameObject("DinoRush Cinematic");
            var vol = go.GetComponent<Volume>();
            if (!vol) vol = go.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = 10; vol.weight = 1; vol.sharedProfile = profile;

            // ---- cameras: post-processing + anti-aliasing ----
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                var data = cam.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                data.antialiasingQuality = AntialiasingQuality.High;
                EditorUtility.SetDirty(data);
            }

            // ---- shadows / quality on the active URP asset ----
            var urp = (QualitySettings.renderPipeline ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (urp)
            {
                urp.shadowDistance = 160f;
                urp.shadowCascadeCount = 4;
                urp.supportsHDR = true;
                urp.msaaSampleCount = 4;
                EditorUtility.SetDirty(urp);
            }

            // ---- atmosphere: haze that matches the sky, warm sun ----
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0024f;
            RenderSettings.fogColor = new Color(0.66f, 0.68f, 0.63f);
            var sun = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).FirstOrDefault(l => l.type == LightType.Directional);
            if (sun) { sun.color = new Color(1f, 0.9f, 0.77f); sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.85f; }

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
        }
    }
}
