// Draws thousands of downloaded plant/rock models cheaply: GPU instancing per mesh,
// per-cell frustum culling, the model's own LODs (or a distance cut-off), shadows only
// near the rider, and wind sway (whole plant bends from its base in one wind direction).
// Leaf textures with an alpha channel get alpha clipping + two-sided so leaves are not squares.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace DinoRush
{
    public class PrefabForest : MonoBehaviour
    {
        public Camera cam;
        public float wind = 1f;
        const float CellSize = 60f, ShadowRange = 130f, SwayRange = 170f;

        class Batch { public Mesh mesh; public int sub; public RenderParams rp; public Matrix4x4 local; public bool broken; public readonly List<Matrix4x4> list = new List<Matrix4x4>(); }
        class Lod { public float maxDist; public readonly List<int> near = new List<int>(), far = new List<int>(); }
        class Kind { public readonly List<Lod> lods = new List<Lod>(); public float sway, cull, radius; }
        struct Inst { public Matrix4x4 m; public Vector3 p; public float phase; public int kind; }
        class Cell { public Bounds b; public readonly List<Inst> items = new List<Inst>(); }

        readonly List<Batch> batches = new List<Batch>();
        readonly List<Kind> kinds = new List<Kind>();
        readonly Dictionary<Vector2Int, Cell> cells = new Dictionary<Vector2Int, Cell>();
        readonly Dictionary<Material, Material> matCache = new Dictionary<Material, Material>();
        readonly Dictionary<(GameObject, float), int> kindCache = new Dictionary<(GameObject, float), int>();
        readonly Plane[] planes = new Plane[6];
        float maxCull;
        public int Count { get; private set; }

        // Plant one random model of `prefabs` at each spot (spot scale = size variation).
        // trackDist: distance to the track, so wide crowns never hang over the rails.
        public void Plant(List<GameObject> prefabs, List<Matrix4x4> spots, float height, float cull, float sway, bool shadows, bool foliage, System.Func<Vector3, float> trackDist = null)
        {
            var ids = new List<int>();
            foreach (var p in prefabs) { int k = Prepare(p, height, cull, sway, shadows, foliage); if (k >= 0) ids.Add(k); }
            if (ids.Count == 0) return;
            foreach (var m in spots)
            {
                int k = ids[Random.Range(0, ids.Count)];
                Vector3 p = m.GetColumn(3);
                float s = m.lossyScale.x;
                if (trackDist != null && trackDist(p) < kinds[k].radius * s + 1.5f) continue;
                Add(k, m, height * s);
            }
        }

        int Prepare(GameObject prefab, float height, float cull, float sway, bool shadows, bool foliage)
        {
            if (!prefab) return -1;
            if (kindCache.TryGetValue((prefab, height), out int cached)) return cached;
            var root = prefab.transform;
            Matrix4x4 toRoot = Matrix4x4.Translate(-root.position);
            var group = prefab.GetComponentInChildren<LODGroup>();
            var levels = new List<(Renderer[] rs, float h)>();
            if (group) foreach (var l in group.GetLODs()) levels.Add((l.renderers, l.screenRelativeTransitionHeight));
            else levels.Add((prefab.GetComponentsInChildren<MeshRenderer>(true), 0f));

            // size from the most detailed level
            bool any = false; var b = new Bounds();
            foreach (var r in levels[0].rs)
            {
                var mesh = MeshOf(r); if (!mesh) continue;
                var M = toRoot * r.transform.localToWorldMatrix;
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = M.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, ((i & 4) >> 1) - 1)));
                    if (!any) { b = new Bounds(c, Vector3.zero); any = true; } else b.Encapsulate(c);
                }
            }
            if (!any) { Debug.LogWarning($"DinoRush 숲: '{prefab.name}' 에 그릴 메쉬가 없어요."); return -1; }
            float s = height / Mathf.Max(0.01f, b.size.y);
            var norm = Matrix4x4.Translate(new Vector3(-b.center.x * s, -b.min.y * s, -b.center.z * s)) * Matrix4x4.Scale(Vector3.one * s);

            var kind = new Kind { sway = sway, cull = cull, radius = Mathf.Max(b.size.x, b.size.z) * s * 0.5f };
            for (int li = 0; li < levels.Count; li++)
            {
                float d = cull;
                if (group && levels[li].h > 0.0005f) d = Mathf.Min(cull, height / (1.155f * levels[li].h));
                if (li == levels.Count - 1) d = cull; // last level reaches to the cut-off (fog hides it)
                var lod = new Lod { maxDist = d };
                foreach (var r in levels[li].rs)
                {
                    var mesh = MeshOf(r); if (!mesh) continue;
                    var local = norm * toRoot * r.transform.localToWorldMatrix;
                    var mats = r.sharedMaterials;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        if (mats.Length == 0) break;
                        var mat = mats[Mathf.Min(sub, mats.Length - 1)];
                        if (!mat) continue;
                        var pm = PrepMat(mat, foliage);
                        lod.near.Add(NewBatch(mesh, sub, pm, local, shadows));
                        lod.far.Add(NewBatch(mesh, sub, pm, local, false));
                    }
                }
                if (lod.near.Count == 0)
                {   // e.g. a billboard-only level: let the previous level reach further instead
                    if (kind.lods.Count > 0) kind.lods[kind.lods.Count - 1].maxDist = d;
                    continue;
                }
                kind.lods.Add(lod);
            }
            if (kind.lods.Count == 0) return -1;
            kind.cull = kind.lods[kind.lods.Count - 1].maxDist;
            maxCull = Mathf.Max(maxCull, kind.cull);
            kinds.Add(kind);
            kindCache[(prefab, height)] = kinds.Count - 1;
            return kinds.Count - 1;
        }

        static Mesh MeshOf(Renderer r)
        {
            if (!(r is MeshRenderer)) return null;
            var mf = r.GetComponent<MeshFilter>();
            return mf ? mf.sharedMesh : null;
        }

        int NewBatch(Mesh mesh, int sub, Material mat, Matrix4x4 local, bool shadows)
        {
            batches.Add(new Batch
            {
                mesh = mesh, sub = sub, local = local,
                rp = new RenderParams(mat)
                {
                    shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                    receiveShadows = true,
                    layer = gameObject.layer,
                    worldBounds = new Bounds(Vector3.zero, Vector3.one * 5000f)
                }
            });
            return batches.Count - 1;
        }

        Material PrepMat(Material src, bool foliage)
        {
            if (matCache.TryGetValue(src, out var m)) return m;
            m = new Material(src) { enableInstancing = true };
            if (foliage && m.HasProperty("_BaseMap") && m.HasProperty("_Cutoff"))
            {
                var tex = m.GetTexture("_BaseMap");
                bool transparent = m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f;
                if (tex && !transparent && GraphicsFormatUtility.HasAlphaChannel(tex.graphicsFormat))
                {
                    m.SetFloat("_AlphaClip", 1); m.SetFloat("_Cutoff", 0.45f); m.EnableKeyword("_ALPHATEST_ON");
                    if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0);
                    m.renderQueue = (int)RenderQueue.AlphaTest;
                }
            }
            matCache[src] = m;
            return m;
        }

        void Add(int kind, Matrix4x4 m, float h)
        {
            Vector3 p = m.GetColumn(3);
            var key = new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
            if (!cells.TryGetValue(key, out var c)) { c = new Cell { b = new Bounds(p, Vector3.zero) }; cells[key] = c; }
            float r = kinds[kind].radius * m.lossyScale.x;
            c.b.Encapsulate(new Bounds(p + Vector3.up * h * 0.5f, new Vector3(r * 2, h, r * 2)));
            c.items.Add(new Inst { m = m, p = p, phase = Random.value * 6.283f, kind = kind });
            Count++;
        }

        void LateUpdate()
        {
            var c = cam ? cam : Camera.main;
            if (!c || Count == 0) return;
            GeometryUtility.CalculateFrustumPlanes(c, planes);
            Vector3 cp = c.transform.position;
            float t = Time.time;
            float gust = wind * (0.6f + 0.4f * Mathf.Sin(t * 0.37f) * Mathf.Sin(t * 0.13f + 1.3f));
            foreach (var bt in batches) bt.list.Clear();

            foreach (var cell in cells.Values)
            {
                if (!GeometryUtility.TestPlanesAABB(planes, cell.b)) continue;
                if (cell.b.SqrDistance(cp) > maxCull * maxCull) continue;
                foreach (var it in cell.items)
                {
                    var k = kinds[it.kind];
                    float d = Vector3.Distance(cp, it.p);
                    if (d > k.cull) continue;
                    Lod lod = null;
                    foreach (var l in k.lods) if (d <= l.maxDist) { lod = l; break; }
                    if (lod == null) continue;
                    Matrix4x4 m = it.m;
                    if (k.sway > 0 && gust > 0 && d < SwayRange)
                    {
                        // bend away from the wind (blowing towards +X/+Z), with a little flutter
                        float a = (0.6f + Mathf.Sin(t * 1.3f + it.phase)) * k.sway * gust;
                        float f = Mathf.Sin(t * 2.7f + it.phase * 1.9f) * k.sway * 0.35f * gust;
                        m = Matrix4x4.Translate(it.p) * Matrix4x4.Rotate(Quaternion.Euler(a, 0, -a * 0.6f + f)) * Matrix4x4.Translate(-it.p) * m;
                    }
                    var ids = d < ShadowRange ? lod.near : lod.far;
                    foreach (int id in ids) { var bt = batches[id]; bt.list.Add(m * bt.local); }
                }
            }

            foreach (var bt in batches)
            {
                int n = bt.list.Count;
                if (n == 0 || bt.broken) continue;
                try
                {
                    for (int s = 0; s < n; s += 1023)
                        Graphics.RenderMeshInstanced(bt.rp, bt.mesh, bt.sub, bt.list, Mathf.Min(1023, n - s), s);
                }
                catch (System.Exception e)
                {
                    bt.broken = true;
                    Debug.LogWarning($"DinoRush 숲: '{bt.mesh.name}' 을(를) 그릴 수 없어요 ({e.Message}). 이 모델의 재질(셰이더)이 인스턴싱을 지원하지 않아요.");
                }
            }
        }
    }
}
