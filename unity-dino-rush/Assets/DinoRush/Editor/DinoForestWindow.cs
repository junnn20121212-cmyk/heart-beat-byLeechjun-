// Menu "DinoRush > 4. 숲 모델 넣기": drop downloaded tree / palm / bush / grass / rock
// models into the lists; they are planted around the track when you press Play
// (thousands of copies, GPU-instanced, swaying in the wind). Saved in
// Assets/DinoRush/Resources/DinoRushForest.asset, so "Build Scene" keeps them.
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DinoRush.EditorTools
{
    public class DinoForestWindow : EditorWindow
    {
        const string AssetPath = "Assets/DinoRush/Resources/DinoRushForest.asset";
        ForestSet set;
        SerializedObject so;
        Vector2 scroll;
        string status = "";

        [MenuItem("DinoRush/4. 숲 모델 넣기 (나무·풀·바위)")]
        static void Open()
        {
            var w = GetWindow<DinoForestWindow>(false, "숲 모델");
            w.minSize = new Vector2(420, 560);
            w.Show();
        }

        public static ForestSet LoadOrCreate()
        {
            var s = AssetDatabase.LoadAssetAtPath<ForestSet>(AssetPath);
            if (s) return s;
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            s = CreateInstance<ForestSet>();
            AssetDatabase.CreateAsset(s, AssetPath);
            AssetDatabase.SaveAssets();
            return s;
        }

        void OnGUI()
        {
            if (!set) { set = LoadOrCreate(); so = null; }
            if (so == null || so.targetObject != set) so = new SerializedObject(set);
            so.Update();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(
                "다운받은 모델을 아래 칸에 끌어다 놓으세요. (각 목록 제목 위에 끌어다 놓으면 여러 개도 한 번에 들어가요)\n" +
                "▶ Play 하면 트랙 주변에 자동으로 수천 그루가 심어지고 바람에 흔들려요.\n" +
                "크기는 자동으로 맞춰져요. 비어 있는 목록은 기본 도형 나무가 대신 나와요.", MessageType.Info);

            Field("bigTrees", "🌲 큰 나무 (약 17m)", "침엽수, 활엽수, 아라우카리아, 메타세쿼이아");
            Field("palms", "🌴 야자수·소철 (약 9m)", "palm, cycad, tree fern");
            Field("bushes", "🌿 덤불 (약 2m)", "bush, shrub");
            Field("groundPlants", "🌱 풀·고사리 (약 0.8m)", "grass, fern, plant");
            Field("rocks", "🪨 바위 (약 1.6m)", "rock, boulder, stone");

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("느낌 조절", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("density"), new GUIContent("빽빽함", "1 = 기본. 컴퓨터가 버벅이면 낮추세요"));
            EditorGUILayout.PropertyField(so.FindProperty("wind"), new GUIContent("바람 세기", "0 = 안 흔들림"));
            EditorGUILayout.PropertyField(so.FindProperty("sizeScale"), new GUIContent("크기 배율", "전체가 너무 크거나 작으면 0.8 / 1.2 처럼 바꾸세요"));
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(10);
            if (GUILayout.Button(new GUIContent("색이 하얗거나 분홍색이면: 텍스처 자동 고치기", "모델 옆 폴더의 그림 파일을 찾아 붙인 프리팹을 만들어 목록을 바꿔요"), GUILayout.Height(28)))
                FixAll();
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);

            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                "모델 고르는 팁 (Sketchfab, Downloadable + CC 라이선스)\n" +
                "• 삼각형(Triangles) 수: 나무 2만 이하, 풀 2천 이하, 바위 5천 이하가 좋아요 (수천 그루를 심으니까요)\n" +
                "• 한 모델에 나무가 여러 그루 붙어 있는 '팩'보다 한 그루짜리가 좋아요\n" +
                "• 'low poly'라도 사진 텍스처(PBR, photoscan)가 있으면 진짜처럼 보여요\n" +
                "• 같은 사람이 만든 세트로 고르면 색감이 잘 맞아요", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void Field(string prop, string label, string search)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.PropertyField(so.FindProperty(prop), new GUIContent(label, "검색어 예: " + search), true);
            EditorGUILayout.LabelField("   검색어 예: " + search, EditorStyles.miniLabel);
        }

        void FixAll()
        {
            int n = 0;
            Undo.RecordObject(set, "숲 텍스처 고치기");
            foreach (var list in new[] { set.bigTrees, set.palms, set.bushes, set.groundPlants, set.rocks })
                for (int i = 0; i < list.Count; i++)
                {
                    var g = list[i];
                    if (!g) continue;
                    string path = AssetDatabase.GetAssetPath(g);
                    if (!(AssetImporter.GetAtPath(path) is ModelImporter)) continue; // already a prefab / glTF
                    var inst = (GameObject)Instantiate(g);
                    inst.name = g.name;
                    string dir = "Assets/DinoRush/Models/Forest/";
                    Directory.CreateDirectory(dir);
                    int fixedCount = DinoModelLinker.FixMaterials(inst, path, dir + g.name + "_Materials");
                    if (fixedCount > 0)
                    {
                        list[i] = PrefabUtility.SaveAsPrefabAsset(inst, AssetDatabase.GenerateUniqueAssetPath(dir + g.name + ".prefab"));
                        n++;
                    }
                    DestroyImmediate(inst);
                }
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            so = null;
            status = n > 0 ? $"{n}개 모델의 텍스처를 고쳤어요." : "고칠 게 없었어요. (이미 색이 잘 나오거나, 텍스처 파일을 못 찾았어요)";
        }
    }
}
