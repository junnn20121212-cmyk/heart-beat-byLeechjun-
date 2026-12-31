// One animal in the world. Wraps any imported model (auto-scaled to a real-world
// length and dropped onto the ground) or builds a simple placeholder if no model is set.
// Animator parameters used when present: float "Speed", triggers "Roar" / "Attack",
// bools "Eat", "TailSwing", "Swim". Missing parameters are simply ignored.
using System.Collections.Generic;
using UnityEngine;

namespace DinoRush
{
    public class DinoActor : MonoBehaviour
    {
        public string species;
        public float speed;          // m/s, drives the walk/run blend
        public float heading;        // radians, 0 = +Z
        public Vector3 pos;          // world position (feet, or body centre for swimmers)
        public float scale = 1f;
        public bool swim;
        public Vector3? lookTarget;
        public float lookWeight;
        public Transform headBone;   // optional: assign a head/neck bone for look-at
        public float roarSize = 1f, roarPitch = 1f;
        // extra pose controls (whole-body, so they also work on unrigged models)
        public float bodyPitch;      // + = nose down
        public float bodyRoll;
        public float extraYaw;       // head shake / dazed wobble
        public float crouch;         // 0..1 lowers the body (resting)
        public bool frozen;          // carcasses: keep the pose given by the director
        public float autoViewBonus;  // PC auto view: higher = picked first among animals of its kind
        public float length;         // nose-to-tail in metres after scaling (for spacing)
        public float neckLift;       // degrees, raises the neck (per species, from the director)
        public bool restPoseWhenStanding = true;
        public bool lookAtRider = true;  // per species: off = never turn the head by code

        Animator anim;
        Transform jawBone, neckBone;
        // which local axis of the head bone points out of the snout (rigs differ: Blender bones point along Y)
        Vector3 headFwdLocal = Vector3.forward;
        Quaternion headRest, neckRest, jawRest;
        float roarT = -1f, biteT = -1f;   // procedural roar / bite for models without those animations
        int hasRoarState = -1, hasAttackState = -1, hasEatState = -1;
        bool eatOn; float eatBlend;
        // walk-only models have no idle clip: when standing, ease every bone back to the model's
        // own rest pose (upright) instead of freezing a hunched walk frame
        // what the code added to neck/head/jaw last frame. Bones the animation clip does not drive are
        // never reset by the Animator, so without undoing, the turn piled up every frame (twisted necks)
        readonly Quaternion[] fxPre = new Quaternion[3], fxWrote = new Quaternion[3]; bool fxValid;
        Transform FxBone(int i) => i == 0 ? neckBone : i == 1 ? headBone : jawBone;
        Transform[] restBones; Vector3[] restPos; Quaternion[] restRot; float standW;   // real "Eat" animation already bends the body down
        readonly HashSet<string> paramNames = new HashSet<string>();
        static readonly HashSet<string> logged = new HashSet<string>();
        Transform model;
        float bob, modelBaseY;
        Terrain terrain;

        public static DinoActor Spawn(string species, GameObject prefab, float realLength, float realHeight, Color placeholderColor, float scale, Terrain terrain, Transform parent, float yawOffsetDeg = 0f, bool swim = false)
        {
            var root = new GameObject(species);
            if (parent) root.transform.SetParent(parent, false);
            var a = root.AddComponent<DinoActor>();
            a.species = species; a.scale = scale; a.terrain = terrain; a.swim = swim; a.length = realLength * scale;
            GameObject m;
            if (prefab)
            {
                m = Instantiate(prefab, root.transform);
                m.transform.localPosition = Vector3.zero; m.transform.localRotation = Quaternion.Euler(0, yawOffsetDeg, 0); m.transform.localScale = Vector3.one;
                // measure the real skinned shape (renderer bounds of skinned meshes are often loose,
                // which left animals floating); cached per model so it is done once
                var lb = ModelBounds(prefab, m, root.transform, yawOffsetDeg);
                float len = Mathf.Max(lb.size.x, lb.size.z, 0.01f);
                float k = realLength * scale / len;
                m.transform.localScale = Vector3.one * k;
                // walkers stand on the ground; swimmers are centred on their position
                float y = swim ? -lb.center.y * k : -lb.min.y * k;
                m.transform.localPosition = new Vector3(0, y, 0);
            }
            else m = swim ? SwimPlaceholder(realLength * scale, realHeight * scale, placeholderColor, root.transform)
                          : Placeholder(realLength * scale, realHeight * scale, placeholderColor, root.transform);
            a.model = m.transform;
            a.modelBaseY = m.transform.localPosition.y;
            a.anim = m.GetComponentInChildren<Animator>();
            if (a.anim && a.anim.runtimeAnimatorController)
                foreach (var p in a.anim.parameters) a.paramNames.Add(p.name);
            if (!a.headBone) a.headBone = FindBone(m.transform, new[] { "head", "Head", "HEAD", "skull", "Skull" });
            a.jawBone = FindBone(m.transform, new[] { "jaw", "Jaw", "JAW", "mandible", "Mandible", "Mouth", "mouth", "Chin", "chin", "LowerLip", "lower_lip" });
            a.neckBone = FindBone(m.transform, new[] { "neck", "Neck", "NECK" });
            // the model faces the actor's forward here, so this is the snout direction in head-bone space
            if (a.headBone) { a.headFwdLocal = Quaternion.Inverse(a.headBone.rotation) * root.transform.forward; a.headRest = a.headBone.localRotation; }
            if (a.anim && logged.Add(species))
                Debug.Log($"[DinoRush] {species} 뼈 찾기 → 머리: {(a.headBone ? a.headBone.name : "없음")}, 목: {(a.neckBone ? a.neckBone.name : "없음")}, 턱: {(a.jawBone ? a.jawBone.name : "없음 (포효 때 입이 안 벌어짐)")}");
            if (a.neckBone) a.neckRest = a.neckBone.localRotation;
            if (a.jawBone) a.jawRest = a.jawBone.localRotation;
            if (a.anim && a.paramNames.Contains("WalkOnly"))
            {
                var all = a.anim.GetComponentsInChildren<Transform>();
                var list = new List<Transform>();
                foreach (var b in all) if (b != a.anim.transform && !b.GetComponent<Renderer>()) list.Add(b);
                a.restBones = list.ToArray();
                a.restPos = new Vector3[list.Count]; a.restRot = new Quaternion[list.Count];
                for (int i = 0; i < list.Count; i++) { a.restPos[i] = list[i].localPosition; a.restRot[i] = list[i].localRotation; }
            }
            foreach (var r in m.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (swim) a.SetBool("Swim", true);
            return a;
        }

        static readonly Dictionary<(GameObject, float), Bounds> boundsCache = new Dictionary<(GameObject, float), Bounds>();

        // bounds of the model in its parent's space at scale 1, from the actual (baked) vertices
        static Bounds ModelBounds(GameObject prefab, GameObject m, Transform root, float yaw)
        {
            if (boundsCache.TryGetValue((prefab, yaw), out var cached)) return cached;
            bool any = false; var b = new Bounds();
            void Add(Vector3 world)
            {
                var p = root.InverseTransformPoint(world);
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
            try
            {
                foreach (var smr in m.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!smr.sharedMesh) continue;
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    // BakeMesh(useScale) already applied the renderer's scale: use position+rotation only
                    var mtx = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    foreach (var v in baked.vertices) Add(mtx.MultiplyPoint3x4(v));
                    Destroy(baked);
                }
                foreach (var mf in m.GetComponentsInChildren<MeshFilter>())
                {
                    if (!mf.sharedMesh || !mf.GetComponent<MeshRenderer>()) continue;
                    var mtx = mf.transform.localToWorldMatrix;
                    if (mf.sharedMesh.isReadable) foreach (var v in mf.sharedMesh.vertices) Add(mtx.MultiplyPoint3x4(v));
                    else { var mrb = mf.GetComponent<MeshRenderer>().bounds; Add(mrb.min); Add(mrb.max); }
                }
            }
            catch (System.Exception e) { Debug.LogWarning("[DinoRush] model size check failed, using renderer bounds: " + e.Message); any = false; }
            // the old renderer-bounds box: always valid (maybe a bit loose)
            var wb = GetBounds(m);
            var rb = new Bounds(root.InverseTransformPoint(wb.center), Vector3.zero);
            rb.Encapsulate(root.InverseTransformPoint(wb.min)); rb.Encapsulate(root.InverseTransformPoint(wb.max));
            // only trust the measured shape if it sits inside that box and is not absurdly small
            bool ok = any && b.size.y > 0.001f
                      && Mathf.Max(b.size.x, b.size.z) > 0.25f * Mathf.Max(rb.size.x, rb.size.z)
                      && rb.Contains(b.center)
                      && b.min.y >= rb.min.y - 0.05f * rb.size.y;
            Debug.Log($"[DinoRush] {prefab.name} 크기 측정: 상자 {rb.size} / 실제 {(any ? b.size.ToString() : "없음")} → {(ok ? "실제 모양 사용" : "상자 사용")}");
            if (!ok) b = rb;
            boundsCache[(prefab, yaw)] = b;
            return b;
        }

        static Bounds GetBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static Transform FindBone(Transform t, string[] keys)
        {
            foreach (var k in keys) if (t.name.Contains(k)) return t;
            foreach (Transform c in t) { var f = FindBone(c, keys); if (f) return f; }
            return null;
        }

        // simple stand-in dinosaur made of primitives (until a real model is assigned)
        static GameObject Placeholder(float len, float height, Color col, Transform parent)
        {
            var root = new GameObject("placeholder");
            root.transform.SetParent(parent, false);
            var mat = MatUtil.Lit(col, 0f, 0.25f);
            float hip = height * 0.62f, bodyR = height * 0.22f;
            MatUtil.Prim(PrimitiveType.Capsule, root.transform, new Vector3(0, hip, 0), new Vector3(bodyR * 2, len * 0.32f, bodyR * 2.2f), mat, new Vector3(90, 0, 0));
            MatUtil.Prim(PrimitiveType.Capsule, root.transform, new Vector3(0, hip * 0.95f, -len * 0.35f), new Vector3(bodyR, len * 0.22f, bodyR), mat, new Vector3(100, 0, 0));
            MatUtil.Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, height * 0.9f, len * 0.32f), new Vector3(bodyR * 1.6f, bodyR * 1.4f, bodyR * 2.4f), mat);
            for (int s = -1; s <= 1; s += 2)
                MatUtil.Prim(PrimitiveType.Cylinder, root.transform, new Vector3(s * bodyR * 0.7f, hip * 0.5f, 0), new Vector3(bodyR * 0.6f, hip * 0.5f, bodyR * 0.6f), mat);
            return root;
        }

        static GameObject SwimPlaceholder(float len, float height, Color col, Transform parent)
        {
            var root = new GameObject("placeholder");
            root.transform.SetParent(parent, false);
            var mat = MatUtil.Lit(col, 0f, 0.5f);
            float r = height * 0.5f;
            MatUtil.Prim(PrimitiveType.Capsule, root.transform, Vector3.zero, new Vector3(r * 2, len * 0.5f, r * 1.8f), mat, new Vector3(90, 0, 0));
            MatUtil.Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 0, len * 0.42f), new Vector3(r * 1.3f, r * 1.1f, r * 2.4f), mat);
            foreach (int s in new[] { -1, 1 })
            {
                MatUtil.Prim(PrimitiveType.Sphere, root.transform, new Vector3(s * r * 1.6f, -r * 0.3f, len * 0.12f), new Vector3(r * 2.2f, r * 0.15f, r * 0.8f), mat, new Vector3(0, -s * 25, 0));
                MatUtil.Prim(PrimitiveType.Sphere, root.transform, new Vector3(s * r * 1.3f, -r * 0.3f, -len * 0.2f), new Vector3(r * 1.6f, r * 0.12f, r * 0.6f), mat, new Vector3(0, -s * 25, 0));
            }
            MatUtil.Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0, -len * 0.5f), new Vector3(r * 0.15f, r * 2.2f, r * 1.0f), mat);
            return root;
        }

        public void Place(Vector3 p, float h) { pos = p; heading = h; }

        public void Trigger(string name)
        {
            if (anim && paramNames.Contains(name)) anim.SetTrigger(name);
            // models with only a walk cycle still roar and snap: head up + jaw open, done by code
            if (name == "Roar" && !HasState(ref hasRoarState, "Roar")) roarT = 0f;
            if ((name == "Attack" || name == "Spit") && !HasState(ref hasAttackState, "Attack")) biteT = 0f;
        }

        bool HasState(ref int cache, string state)
        {
            if (cache < 0) cache = anim && anim.runtimeAnimatorController && anim.HasState(0, Animator.StringToHash(state)) ? 1 : 0;
            return cache == 1;
        }

        static float Env(float t, float up, float hold, float down)
        {
            float e = t < up ? t / up : t < up + hold ? 1f : 1f - (t - up - hold) / down;
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(e));
        }
        public void SetBool(string name, bool on) { if (anim && paramNames.Contains(name)) anim.SetBool(name, on); }
        public void SetEat(bool on) { eatOn = on; SetBool("Eat", on); }
        public void SetTailSwing(bool on) => SetBool("TailSwing", on);

        public float Ground(Vector3 p) => terrain ? terrain.SampleHeight(p) + terrain.transform.position.y : 0f;

        public void MoveToward(Vector3 target, float maxSpeed, float dt, float turnRate = 2.5f, float accel = 8f)
        {
            float dx = target.x - pos.x, dz = target.z - pos.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float want = Mathf.Min(maxSpeed, dist * 1.5f);
            speed += Mathf.Clamp(want - speed, -accel * dt * 2, accel * dt);
            if (dist > 0.05f) heading = Mathf.LerpAngle(heading * Mathf.Rad2Deg, Mathf.Atan2(dx, dz) * Mathf.Rad2Deg, Mathf.Min(1, turnRate * dt)) * Mathf.Deg2Rad;
            float step = Mathf.Min(speed * dt, dist);
            pos.x += Mathf.Sin(heading) * step;
            pos.z += Mathf.Cos(heading) * step;
            if (!swim) pos.y = Ground(pos);
        }

        void LateUpdate()
        {
            if (frozen) return;
            float roarE = 0f, biteE = 0f;
            if (roarT >= 0f) { roarT += Time.deltaTime; roarE = Env(roarT, 0.35f, 1.8f, 0.6f); if (roarT > 2.75f) roarT = -1f; }
            if (biteT >= 0f) { biteT += Time.deltaTime; biteE = Env(biteT, 0.12f, 0.08f, 0.35f); if (biteT > 0.55f) biteT = -1f; }
            // rear up a little while roaring, lunge down when biting
            // a real eating animation lowers the head itself: tilting the whole body on top of it
            // made the animal lie diagonally (tail in the air), so drop the nose-down tilt then
            // rigged models never tip the whole body nose-down to "eat": with an Eat clip the clip does
            // it, without one the animal just stands upright (tipping looked like bowing)
            bool animEat = eatOn && anim;
            eatBlend = Mathf.MoveTowards(eatBlend, animEat ? 1f : 0f, Time.deltaTime * 2f);
            float pitch = bodyPitch - Mathf.Max(0f, bodyPitch) * eatBlend;
            float pitchDeg = pitch * Mathf.Rad2Deg - roarE * 9f + biteE * 5f;
            transform.SetPositionAndRotation(pos, Quaternion.Euler(pitchDeg, (heading + extraYaw) * Mathf.Rad2Deg, bodyRoll * Mathf.Rad2Deg));
            float animSpeed = speed / Mathf.Max(0.1f, scale);
            if (anim && paramNames.Contains("Speed")) anim.SetFloat("Speed", animSpeed);
            // walk-only models: play the walk cycle as fast as the animal moves (frozen pose when standing)
            if (anim && paramNames.Contains("WalkOnly"))
                anim.speed = anim.GetCurrentAnimatorStateInfo(0).IsName("Move") ? Mathf.Clamp(animSpeed / 3f, 0f, 2.5f) : 1f;
            if (anim && fxValid)
                for (int i = 0; i < 3; i++) { var fb = FxBone(i); if (fb && fb.localRotation == fxWrote[i]) fb.localRotation = fxPre[i]; }
            if (restBones != null && !restPoseWhenStanding)
            {
                // keep the walk cycle alive but slow instead of the rest pose
                if (anim.GetCurrentAnimatorStateInfo(0).IsName("Move")) anim.speed = Mathf.Max(anim.speed, 0.15f);
            }
            else if (restBones != null)
            {
                bool standing = animSpeed < 0.4f && !(eatOn && HasState(ref hasEatState, "Eat")) && anim.GetCurrentAnimatorStateInfo(0).IsName("Move");
                standW = Mathf.MoveTowards(standW, standing ? 1f : 0f, Time.deltaTime * 2.5f);
                if (standW > 0.001f)
                    for (int i = 0; i < restBones.Length; i++)
                    {
                        var b = restBones[i]; if (!b) continue;
                        b.localRotation = Quaternion.Slerp(b.localRotation, restRot[i], standW);
                        b.localPosition = Vector3.Lerp(b.localPosition, restPos[i], standW);
                    }
            }
            if (model)
            {
                float y = modelBaseY - crouch * 0.25f * scale;
                if (!anim)
                {
                    // placeholder: bob while moving (walkers) or undulate (swimmers)
                    bob += Time.deltaTime * (swim ? 2.4f : speed * 1.4f);
                    if (swim) model.localRotation = Quaternion.Euler(0, Mathf.Sin(bob) * 6f, 0);
                    else y += Mathf.Abs(Mathf.Sin(bob)) * 0.08f * scale;
                }
                model.localPosition = new Vector3(0, y, 0);
            }
            // rigs without an animator keep whatever we did last frame: start from the rest pose
            if (!anim)
            {
                if (headBone) headBone.localRotation = headRest;
                if (neckBone) neckBone.localRotation = neckRest;
                if (jawBone) jawBone.localRotation = jawRest;
            }
            for (int i = 0; i < 3; i++) { var fb = FxBone(i); if (fb) fxPre[i] = fb.localRotation; }
            if (Mathf.Abs(neckLift) > 0.01f && neckBone)
            {
                // lift the neck, tip the head back down so it stays roughly level
                Vector3 r = transform.right;
                neckBone.rotation = Quaternion.AngleAxis(-neckLift, r) * neckBone.rotation;
                if (headBone && headBone != neckBone) headBone.rotation = Quaternion.AngleAxis(neckLift * 0.6f, r) * headBone.rotation;
            }
            if (lookAtRider && headBone && lookTarget.HasValue && lookWeight > 0.01f)
            {
                Vector3 to = lookTarget.Value - headBone.position;
                // tall animals looking at a low rider: keep the gaze nearly level, never a deep bow
                float hd = new Vector2(to.x, to.z).magnitude;
                float elev = Mathf.Clamp(Mathf.Atan2(to.y, Mathf.Max(hd, 0.01f)) * Mathf.Rad2Deg, -8f, 20f);
                to = new Vector3(to.x, Mathf.Tan(elev * Mathf.Deg2Rad) * hd, to.z);
                if (Vector3.Angle(transform.forward, to) < 100)
                {
                    // turn at most 35°, shared between neck and head so the head never looks broken off
                    Vector3 snout = headBone.rotation * headFwdLocal;
                    var full = Quaternion.FromToRotation(snout, to.normalized);
                    full.ToAngleAxis(out float ang, out Vector3 axis);
                    if (ang > 180f) ang -= 360f;
                    ang = Mathf.Clamp(ang, -35f, 35f) * Mathf.Clamp01(lookWeight);
                    if (neckBone && neckBone != headBone && headBone.IsChildOf(neckBone))
                    {
                        neckBone.rotation = Quaternion.AngleAxis(ang * 0.4f, axis) * neckBone.rotation;
                        headBone.rotation = Quaternion.AngleAxis(ang * 0.6f, axis) * headBone.rotation;
                    }
                    else headBone.rotation = Quaternion.AngleAxis(ang, axis) * headBone.rotation;
                }
            }
            // bone offsets only on animated rigs (the animator resets the pose every frame)
            if (roarE > 0.001f || biteE > 0.001f)
            {
                Vector3 right = transform.right;
                float shake = Mathf.Sin(Time.time * 38f) * roarE;
                if (neckBone) neckBone.rotation = Quaternion.AngleAxis(-12f * roarE + 6f * biteE, right) * neckBone.rotation;
                if (headBone) headBone.rotation = Quaternion.AngleAxis(-16f * roarE + 1.5f * shake + 8f * biteE, right) * headBone.rotation;
                float open = 38f * roarE + 3f * shake + 28f * (biteT >= 0f && biteT < 0.18f ? biteE : 0f);
                if (jawBone) jawBone.rotation = Quaternion.AngleAxis(open, right) * jawBone.rotation;
            }
            for (int i = 0; i < 3; i++) { var fb = FxBone(i); if (fb) fxWrote[i] = fb.localRotation; }
            fxValid = true;
        }

        public bool HasModel => anim != null;
        public Vector3 HeadPos => headBone ? headBone.position : transform.position + transform.up * 3f * scale * (swim ? 0.2f : 1f) + transform.forward * 3f * scale;
    }
}
