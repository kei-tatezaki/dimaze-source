using System;
using Cinemachine;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ワンカット演出のカメラ（2026-10-17）。切り替えずに 1 台を動かし続ける。
    ///
    /// <para>
    /// 「目標の姿勢」を区間ごとに緩急つきで動かし、実際のカメラはそれを
    /// SmoothDamp で追いかける。こうすると区間の継ぎ目で速度が途切れず、
    /// 止めても「ふっと止まる」重さが出る。速く寄るところだけ追従を速くする。
    /// </para>
    ///
    /// <para>揺れは子の Vcam（<see cref="BossIntroCameraMove.ShakeTarget"/>）に乗るので、ここは親の位置だけを書く。</para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(150)]
    public sealed class BossIntroOneTakeRig : MonoBehaviour
    {
        CinemachineVirtualCamera vcam;

        Vector3 fromPos, toPos, fromLook, toLook;
        float fromFov, toFov;
        float moveStart, moveSeconds;
        AnimationCurve ease;
        Func<Vector3> lookFunc;
        Func<Vector3> posFunc;

        Vector3 pos, look, posVel, lookVel;
        float fov, fovVel;
        float smooth = 0.3f;
        float lookSmoothScale = 0.7f;

        float punch, punchVel;

        Vector3 roomCenter;
        float roomRadius = 999f;
        float ceilingY = 999f;
        float floorY = -999f;
        float margin = 0.6f;

        bool collide;
        Transform collideIgnore;
        int collideMask = ~0;

        /// <summary>見ている点からカメラまでの間に壁があれば、壁の手前まで寄せる（狭い部屋用）。</summary>
        public void SetCollision(bool on, Transform ignoreRoot, int mask = ~0)
        {
            collide = on;
            collideIgnore = ignoreRoot;
            collideMask = mask;
        }

        public Vector3 Position => pos;
        public Vector3 LookPoint => look;
        public float Fov => fov;
        /// <summary>今の区間の目標位置（補間後）。</summary>
        public Vector3 TargetPosition { get; private set; }
        public Vector3 TargetLook { get; private set; }

        public void Init(CinemachineVirtualCamera cam, Vector3 startPos, Vector3 startLook, float startFov)
        {
            vcam = cam;
            pos = fromPos = toPos = startPos;
            look = fromLook = toLook = startLook;
            fov = fromFov = toFov = startFov;
            moveSeconds = 0f;
            TargetPosition = startPos;
            TargetLook = startLook;
            Apply();
        }

        public void SetBounds(Vector3 center, float radius, float floor, float ceiling, float wallMargin)
        {
            roomCenter = center;
            roomRadius = radius;
            floorY = floor;
            ceilingY = ceiling;
            margin = wallMargin;
        }

        /// <summary>今の目標から <paramref name="seconds"/> かけて次の目標へ。</summary>
        public void MoveTo(Vector3 position, Vector3 lookPoint, float fieldOfView, float seconds, float followSmooth, AnimationCurve curve = null)
        {
            fromPos = TargetPosition;
            fromLook = TargetLook;
            fromFov = CurrentTargetFov();
            toPos = position;
            toLook = lookPoint;
            toFov = fieldOfView;
            moveStart = Time.time;
            moveSeconds = Mathf.Max(0f, seconds);
            ease = curve;
            smooth = Mathf.Max(0.01f, followSmooth);
            lookFunc = null;
            posFunc = null;
        }

        /// <summary>見る先を毎フレーム外から決める（落ちてくるボスを追うなど）。</summary>
        public void FollowLook(Func<Vector3> f) => lookFunc = f;
        public void FollowPosition(Func<Vector3> f) => posFunc = f;
        public void SetSmooth(float s) => smooth = Mathf.Max(0.01f, s);

        /// <summary>画角を一瞬狭めて押し込む（着地・咆哮の衝撃）。</summary>
        public void Punch(float degrees) => punch = -Mathf.Abs(degrees);

        float CurrentTargetFov()
        {
            float k = Progress();
            return Mathf.Lerp(fromFov, toFov, k);
        }

        float Progress()
        {
            if (moveSeconds <= 0.0001f)
                return 1f;
            float t = Mathf.Clamp01((Time.time - moveStart) / moveSeconds);
            if (ease != null)
                return ease.Evaluate(t);
            // ゆっくり出て、ゆっくり止まる
            return t * t * (3f - 2f * t);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            float k = Progress();

            Vector3 tp = posFunc != null ? posFunc() : Vector3.LerpUnclamped(fromPos, toPos, k);
            Vector3 tl = lookFunc != null ? lookFunc() : Vector3.LerpUnclamped(fromLook, toLook, k);
            float tf = Mathf.LerpUnclamped(fromFov, toFov, k);
            TargetPosition = tp;
            TargetLook = tl;

            tp = Constrain(tp);

            if (dt > 0f)
            {
                pos = Vector3.SmoothDamp(pos, tp, ref posVel, smooth, Mathf.Infinity, dt);
                look = Vector3.SmoothDamp(look, tl, ref lookVel, smooth * lookSmoothScale, Mathf.Infinity, dt);
                fov = Mathf.SmoothDamp(fov, tf, ref fovVel, smooth, Mathf.Infinity, dt);
                punch = Mathf.SmoothDamp(punch, 0f, ref punchVel, 0.18f, Mathf.Infinity, dt);
            }

            Apply();
        }

        Vector3 Constrain(Vector3 p)
        {
            // 円い部屋の内側・床と天井の間に収める
            Vector3 d = p - roomCenter;
            d.y = 0f;
            float lim = roomRadius - margin;
            if (d.magnitude > lim && lim > 0.5f)
            {
                d = d.normalized * lim;
                p.x = roomCenter.x + d.x;
                p.z = roomCenter.z + d.z;
            }
            p.y = Mathf.Clamp(p.y, floorY + 0.25f, ceilingY - margin);

            if (collide)
            {
                Vector3 from = TargetLook;
                Vector3 dir = p - from;
                float dist = dir.magnitude;
                if (dist > 0.05f)
                {
                    dir /= dist;
                    float best = dist;
                    foreach (RaycastHit h in Physics.SphereCastAll(from, 0.18f, dir, dist, collideMask, QueryTriggerInteraction.Ignore))
                    {
                        if (h.collider == null || h.distance <= 0f)
                            continue;
                        if (collideIgnore != null && h.collider.transform.IsChildOf(collideIgnore))
                            continue;
                        if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic)
                            continue;
                        best = Mathf.Min(best, h.distance - 0.12f);
                    }
                    if (best < dist)
                        p = from + dir * Mathf.Max(0.3f, best);
                }
            }
            return p;
        }

        void Apply()
        {
            transform.position = pos;
            Vector3 f = look - pos;
            if (f.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
            if (vcam != null)
                vcam.m_Lens.FieldOfView = Mathf.Clamp(fov + punch, 8f, 100f);
        }
    }
}
