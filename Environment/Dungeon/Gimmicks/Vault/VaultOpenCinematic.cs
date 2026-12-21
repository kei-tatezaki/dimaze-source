using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DungeonGen
{
    /// <summary>
    /// 宝物庫の最後の松明を点けた瞬間の演出（2026-11-04）。
    /// 世界の時間を止めて、点いた松明から光が扉へ飛ぶのをカメラで追い、数字が 0 になって扉が割れるまでを見せる。
    /// 見せ終わったらプレイヤーのカメラへ戻り、時間が動き出す。
    ///
    /// <para>
    /// 本人 20:51「全部ともした時に、世界の時間止めて、演出で割れるとこを見せよう」。
    /// カメラの飛び方（真上へ抜けて部屋の上を渡る・黒帯・プレイヤーのカメラは描かないだけで止めない）は
    /// 鍵を見せるカメラ（<see cref="KeyRevealShot"/>）と同じ作り。飛ばせない（鍵の演出と揃える）。
    /// </para>
    ///
    /// 時間割（実時間）
    /// <list type="bullet">
    /// <item>0〜0.4 秒: 止まった世界で、点いた松明を見せる（カメラはプレイヤーのまま）。黒帯が出る</item>
    /// <item>0.4〜2.1 秒: 光が扉へ飛ぶ。カメラはそれを追って扉の前へ</item>
    /// <item>着いたら数字が 0 → 0.35 秒の間 → 割れ目が光って（1 秒）弾ける</item>
    /// <item>弾けてから 1.5 秒、崩れるのを見せる → 1.3 秒でプレイヤーのカメラへ戻る</item>
    /// </list>
    /// 全部で約 6.5 秒。戻った直後の 0.5 秒は無敵。
    /// </summary>
    public sealed class VaultOpenCinematic : MonoBehaviour
    {
        public static bool Enabled = true;
        public static bool IsPlaying => s_instance != null && s_instance._running;

        const float HoldOnTorch = 0.4f;
        const float FlySeconds = 1.7f;
        const float PauseAtZero = 0.35f;
        const float WatchAfterBurst = 1.5f;
        const float FlyBackSeconds = 1.3f;
        const float ShotDistance = 6.5f;
        const float BarHeight = 110f;
        const float IFramesAfter = 0.5f;

        static VaultOpenCinematic s_instance;
        bool _running;
        GameObject _cam, _ui;
        Camera _hiddenMain;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;

        public static bool TryPlay(VaultDoor door, VaultTorch torch)
        {
            if (!Enabled || door == null || torch == null || !Application.isPlaying)
                return false;
            if (Camera.main == null)
                return false;
            if (s_instance == null)
            {
                var go = new GameObject("VaultOpenCinematic");
                DontDestroyOnLoad(go);
                s_instance = go.AddComponent<VaultOpenCinematic>();
            }
            if (s_instance._running)
                return false;
            s_instance.StartCoroutine(s_instance.Co(door, torch));
            return true;
        }

        IEnumerator Co(VaultDoor door, VaultTorch torch)
        {
            _running = true;
            PlayerInputModeState.SetCinematicBlock(true);
            Time.timeScale = 0f;
            // HUD を隠す（2026-11-05 Play で、止まった世界の演出の間も体力・地図・技の枠が出たままだった）
            if (!GameplayUiHideToggle.IsHidden) { GameplayUiHideToggle.SetHidden(true); _hudHidden = true; }

            Camera main = Camera.main;
            var camGo = new GameObject("VaultOpenCamera");
            _cam = camGo;
            var cam = camGo.AddComponent<Camera>();
            cam.depth = main.depth + 50f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = Mathf.Max(300f, main.farClipPlane);
            cam.cullingMask = main.cullingMask;
            cam.clearFlags = main.clearFlags;
            cam.backgroundColor = main.backgroundColor;
            cam.fieldOfView = main.fieldOfView;
            camGo.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
            var srcData = main.GetComponent<UniversalAdditionalCameraData>();
            var dstData = cam.GetUniversalAdditionalCameraData();
            if (srcData != null && dstData != null)
            {
                dstData.renderPostProcessing = srcData.renderPostProcessing;
                dstData.antialiasing = srcData.antialiasing;
                dstData.volumeLayerMask = srcData.volumeLayerMask;
                dstData.stopNaN = srcData.stopNaN;
                dstData.dithering = srcData.dithering;
            }
            // 画面に描くカメラを 1 台にする（KeyRevealShot と同じ理由）
            main.enabled = false;
            _hiddenMain = main;
            camGo.tag = "MainCamera";

            _ui = BuildBars(cam, out RectTransform top, out RectTransform bottom);

            Vector3 startPos = main.transform.position;
            Quaternion startRot = main.transform.rotation;
            float startFov = main.fieldOfView;
            ResolveShot(door, out Vector3 shotPos, out Vector3 look, out float shotFov);
            Vector3 dolly = Vector3.Lerp(shotPos, look, 0.12f);
            float arc = Mathf.Clamp(Vector3.Distance(startPos, shotPos) * 0.35f, 6f, 12f);

            // 1. 止まった世界で、点いた松明
            float t = 0f;
            while (t < HoldOnTorch)
            {
                if (!Alive(door)) { Abort(); yield break; }
                Freeze();
                t += Dt();
                SetBars(top, bottom, Mathf.Clamp01(t / 0.35f));
                yield return null;
            }

            // 2. 光が扉へ。暗転して扉の前へ切り替え、光が飛んでくるのを待つ
            //    （前は部屋の上を飛んで追っていたが、天井の無い真っ暗な所が 1 秒ほど映って安っぽかった）
            Image fadeImg = _ui != null ? _ui.transform.Find("Fade")?.GetComponent<Image>() : null;
            Transform spark = door.LaunchSpark(torch.HeadCenter, VaultTorch.SpellColor(torch.Wants), FlySeconds, true);
            PlaySfx("SFX_KeyReveal_FlyOut", 0.6f);
            t = 0f;
            const float FadeOut = 0.14f, FadeIn = 0.22f;
            bool cut = false;
            while (t < FlySeconds || door.Remaining > 0)
            {
                if (!Alive(door)) { Abort(); yield break; }
                Freeze();
                t += Dt();
                if (!cut)
                {
                    // 光が飛び出すのを一瞬見せてから暗転
                    if (spark != null)
                        camGo.transform.rotation = Quaternion.Slerp(camGo.transform.rotation, Quaternion.LookRotation(spark.position - camGo.transform.position, Vector3.up), Dt() * 6f);
                    float a = Mathf.Clamp01((t - 0.25f) / FadeOut);
                    SetFade(fadeImg, a);
                    if (a >= 1f)
                    {
                        cut = true;
                        camGo.transform.SetPositionAndRotation(shotPos, Quaternion.LookRotation(look - shotPos, Vector3.up));
                        cam.fieldOfView = shotFov;
                        t = Mathf.Max(t, 0.25f + FadeOut);
                    }
                }
                else
                {
                    float a = 1f - Mathf.Clamp01((t - 0.25f - FadeOut) / FadeIn);
                    SetFade(fadeImg, a);
                    // ゆっくり寄りはじめる
                    float k = Mathf.Clamp01((t - 0.25f - FadeOut) / 2.5f);
                    Vector3 pos = Vector3.Lerp(shotPos, Vector3.Lerp(shotPos, dolly, 0.35f), k);
                    camGo.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
                }
                SetBars(top, bottom, 1f);
                if (t > FlySeconds + 3f)
                    break;   // 念のため（光が着かなかった）
                yield return null;
            }
            if (!cut)
            {
                camGo.transform.SetPositionAndRotation(shotPos, Quaternion.LookRotation(look - shotPos, Vector3.up));
                cam.fieldOfView = shotFov;
            }
            SetFade(fadeImg, 0f);
            PlaySfx("SFX_KeyReveal_Arrive", 0.7f);

            // 3. 数字が 0 → 割れ目が光る → 弾ける
            door.StartBreak(PauseAtZero);
            float shake = 0f;
            float sinceBurst = -1f;
            t = 0f;
            Vector3 basePos = camGo.transform.position;
            while (sinceBurst < WatchAfterBurst)
            {
                if (door == null) break;
                Freeze();
                float dt = Dt();
                t += dt;
                if (door.HasBurst)
                {
                    if (sinceBurst < 0f) { sinceBurst = 0f; shake = 1f; }
                    else sinceBurst += dt;
                }
                shake = Mathf.MoveTowards(shake, 0f, dt * 2.8f);
                // 割れ目が光る間はゆっくり寄る。弾けたら少し揺れる
                float k = Mathf.Clamp01(t / (PauseAtZero + VaultDoor.CrackSeconds + WatchAfterBurst));
                Vector3 pos = Vector3.Lerp(basePos, dolly, 1f - (1f - k) * (1f - k));
                float s = shake * shake * 0.12f;
                pos += camGo.transform.right * (Mathf.PerlinNoise(Time.unscaledTime * 31f, 0.3f) - 0.5f) * 2f * s
                     + Vector3.up * (Mathf.PerlinNoise(0.7f, Time.unscaledTime * 29f) - 0.5f) * 2f * s;
                camGo.transform.position = pos;
                camGo.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
                cam.fieldOfView = shotFov;
                SetBars(top, bottom, 1f);
                if (t > PauseAtZero + VaultDoor.CrackSeconds + WatchAfterBurst + 3f)
                    break;
                yield return null;
            }

            // 4. 暗転してプレイヤーのカメラへ戻る（飛んで戻ると真っ暗な所が映るため）
            PlaySfx("SFX_KeyReveal_FlyBack", 0.5f);
            Image fadeBack = _ui != null ? _ui.transform.Find("Fade")?.GetComponent<Image>() : null;
            t = 0f;
            const float BackOut = 0.2f;
            while (t < BackOut)
            {
                Freeze();
                t += Dt();
                SetFade(fadeBack, t / BackOut);
                yield return null;
            }
            // 時間・操作・カメラを戻し、幕だけ別に残して明ける
            GameObject veil = BuildVeil();
            Abort();
            PlayerAbsorbState.CancelSlowdownHoldAndRestore();
            PlayerAbsorbState.ArmIFramesFor(IFramesAfter);
            if (veil != null)
            {
                Image vi = veil.GetComponentInChildren<Image>();
                for (float u = 0f; u < 0.3f; u += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f))
                {
                    SetFade(vi, 1f - u / 0.3f);
                    yield return null;
                }
                Destroy(veil);
            }
            yield break;
            Abort();
            PlayerAbsorbState.CancelSlowdownHoldAndRestore();
            PlayerAbsorbState.ArmIFramesFor(IFramesAfter);
        }

        /// <summary>止めておく（ヒットストップなど、他の仕組みが戻しても毎フレーム止め直す）。</summary>
        static void Freeze() => Time.timeScale = 0f;

        bool _hudHidden;

        static bool Alive(VaultDoor door) => door != null && door.isActiveAndEnabled;

        /// <summary>カメラ・黒帯を片づけ、時間と操作を戻す。何度呼んでもよい。</summary>
        void Abort()
        {
            if (_hiddenMain != null)
                _hiddenMain.enabled = true;
            _hiddenMain = null;
            if (_cam != null) Destroy(_cam);
            if (_ui != null) Destroy(_ui);
            _cam = null;
            _ui = null;
            if (_hudHidden) { GameplayUiHideToggle.SetHidden(false); _hudHidden = false; }
            if (_running)
            {
                Time.timeScale = 1f;
                PlayerInputModeState.SetCinematicBlock(false);
            }
            _running = false;
        }

        void OnDisable() => Abort();

        /// <summary>
        /// 扉を映す位置: 扉の外（廊下側）へ <see cref="ShotDistance"/> m、目の高さ。
        /// 廊下が短ければ、壁に当たる手前まで下がって画角を広げる。
        /// </summary>
        public static void ResolveShot(VaultDoor door, out Vector3 pos, out Vector3 look, out float fov)
        {
            Transform d = door.transform;
            Vector3 outward = d.forward;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : Vector3.forward;
            float half = door.Size.y * 0.5f;
            look = d.position + Vector3.up * (-half * 0.2f);   // 少し下を見る（崩れた破片が床に積もるのまで入れる）
            Vector3 eye = d.position + Vector3.up * (-half + 1.7f);
            float dist = ShotDistance;
            var hits = Physics.SphereCastAll(eye + outward * 0.8f, 0.35f, outward, ShotDistance, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(d))
                    continue;
                if (h.collider.GetComponentInParent<CharacterController>() != null)
                    continue;   // プレイヤーは壁ではない
                if (h.distance <= 0.0001f && h.point == Vector3.zero)
                    continue;
                dist = Mathf.Min(dist, h.distance + 0.8f - 0.4f);
            }
            dist = Mathf.Max(2.5f, dist);
            pos = eye + outward * dist;
            // 扉の高さ（とその上の余白）が入る画角
            fov = Mathf.Clamp(2f * Mathf.Atan((half + 1.3f) / dist) * Mathf.Rad2Deg, 50f, 80f);   // 黒帯で上下が削れる分も足す
        }

        static float Dt() => Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);

        static float SmootherStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * x * (x * (x * 6f - 15f) + 10f);
        }

        /// <summary>a から真上へ上がり、高いところを渡って b へ降りる（3 次ベジェ）。</summary>
        static Vector3 OverheadPath(Vector3 a, Vector3 b, float height, float u)
        {
            float top = Mathf.Max(a.y, b.y) + height;
            Vector3 p1 = new Vector3(a.x, top, a.z);
            Vector3 p2 = new Vector3(b.x, top, b.z);
            float v = 1f - u;
            return v * v * v * a + 3f * v * v * u * p1 + 3f * v * u * u * p2 + u * u * u * b;
        }

        static void PlaySfx(string name, float volume)
        {
            AudioClip clip = Resources.Load<AudioClip>("KeyReveal/" + name);
            if (clip != null)
                GameSfx.Play2D(clip, volume);
        }

        static void SetFade(Image img, float a)
        {
            if (img == null) return;
            img.color = new Color(0f, 0f, 0f, Mathf.Clamp01(a));
        }

        /// <summary>演出のカメラを片づけたあとに明けるための、画面いっぱいの黒い幕（オーバーレイ）。</summary>
        static GameObject BuildVeil()
        {
            var go = new GameObject("VaultOpen_CinematicBars_Veil");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 470;
            var img = new GameObject("Fade", typeof(RectTransform)).AddComponent<Image>();
            var rt = (RectTransform)img.transform;
            rt.SetParent(go.transform, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.sizeDelta = Vector2.zero;
            img.color = Color.black;
            img.raycastTarget = false;
            return go;
        }

        static void SetBars(RectTransform top, RectTransform bottom, float k)
        {
            float h = BarHeight * Mathf.Clamp01(k);
            top.sizeDelta = new Vector2(0f, h);
            bottom.sizeDelta = new Vector2(0f, h);
        }

        static GameObject BuildBars(Camera cam, out RectTransform top, out RectTransform bottom)
        {
            var go = new GameObject("VaultOpen_CinematicBars");   // 名前に CinematicBars: HUD を隠しても消されない
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 0.5f;
            canvas.sortingOrder = 460;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            top = Bar(go.transform, true);
            bottom = Bar(go.transform, false);
            // 暗転用の幕（2026-11-05: 部屋の上を飛ぶと天井の無い真っ暗な所が映る → 飛ばずに暗転で切り替える）
            var fade = new GameObject("Fade", typeof(RectTransform));
            var frt = (RectTransform)fade.transform;
            frt.SetParent(go.transform, false);
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one; frt.sizeDelta = Vector2.zero;
            var fimg = fade.AddComponent<Image>();
            fimg.color = new Color(0f, 0f, 0f, 0f);
            fimg.raycastTarget = false;
            return go;
        }

        static RectTransform Bar(Transform parent, bool isTop)
        {
            var go = new GameObject(isTop ? "BarTop" : "BarBottom", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, isTop ? 1f : 0f);
            rt.anchorMax = new Vector2(1f, isTop ? 1f : 0f);
            rt.pivot = new Vector2(0.5f, isTop ? 1f : 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
            return rt;
        }
    }
}
