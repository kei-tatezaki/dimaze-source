using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 鍵持ちの頭上に鍵を浮かべる。<see cref="DungeonKeyholder"/> が自分で足す。
    ///
    /// なぜ頭上アイコンなのか:
    /// 鍵持ちは深度プールから引くので<b>見た目が他の雑魚と完全に同じ</b>になる。
    /// マテリアルを差し替えて光らせる案もあったが、敵側のシェーダ構成
    /// （トゥーン・リムライト・被弾フラッシュ）に手を入れると被弾演出と喧嘩する。
    /// 敵に触らない外付けのアイコンなら、どの敵が鍵持ちになっても壊れない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonKeyholderVisual : MonoBehaviour
    {
        DungeonKeyVisuals _visuals;
        Transform _mount;
        Transform _pivot;
        Transform _model;
        float _localTopY;
        float _phase;

        /// <summary>鍵アイコンが実際に浮いている位置。ドロップの湧き元もここに合わせる。</summary>
        public Vector3 IconWorldPosition =>
            _pivot != null ? _pivot.position : transform.position + Vector3.up * 1.5f;

        void Start()
        {
            _visuals = DungeonKeyVisuals.Load();
            Build();
        }

        void Build()
        {
            if (_pivot != null)
                return;

            // 敵プレハブに置き場所があればそれを最優先で使う。
            // 見た目の問題は見た目を作った人が決めるのが正しく、
            // ここでの自動計算は「置き忘れた敵でも破綻しない」ための保険でしかない。
            _mount = DungeonKeyMountPoint.Resolve(gameObject);

            Transform parent = _mount != null ? _mount : transform;
            _localTopY = _mount != null ? 0f : ResolveLocalTopY();

            var go = new GameObject("KeyholderIcon");
            _pivot = go.transform;
            _pivot.SetParent(parent, false);

            _model = DungeonKeyMarkerUtility.CreateKeyModel(_visuals, _pivot, "KeyIcon");
            _model.localRotation = DungeonKeyMarkerUtility.HangingRotation;

            // 敵プレハブは個体ごとに拡大されている（スライムキノコは 1.9 倍）。
            // 素直に localScale を入れると親のスケールが掛かってアイコンまで巨大化し、
            // 「どの敵でも同じ大きさの鍵が浮かぶ」という読ませ方が崩れる。実寸で固定する。
            float scale = _visuals != null ? _visuals.headIconScale : 1.7f;
            if (_mount != null)
            {
                DungeonKeyMountPoint point = _mount.GetComponent<DungeonKeyMountPoint>();
                if (point != null && point.ScaleOverride > 0f)
                    scale = point.ScaleOverride;
            }
            _model.localScale = Vector3.one * (Mathf.Max(0.05f, scale) / SafeParentScale());

            // 暗い部屋では発光だけでは足りない。小さな灯りを 1 個添えて
            // 「この個体だけ光っている」を遠くからでも成立させる。
            float lightRange = _visuals != null ? _visuals.headIconLightRange : 4.5f;
            if (lightRange > 0f)
            {
                var lightGo = new GameObject("KeyholderGlow");
                lightGo.transform.SetParent(_pivot, false);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = _visuals != null ? _visuals.headIconLightColor : new Color(1f, 0.82f, 0.36f);
                light.range = lightRange;
                light.intensity = _visuals != null ? _visuals.headIconLightIntensity : 2.2f;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.ForceVertex;
            }

            // 鍵持ちの気配。姿が見えない位置からでも「この部屋に居る」と気づけるようにする。
            // アイコンに付けるので、Dismiss で一緒に消える。
            if (_visuals != null)
                _visuals.AttachLoop(go, _visuals.keyholderLoop);

            // 敵の影に紛れないよう、アイコン自身は影を落とさない・受けない。
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null)
                    continue;
                rs[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rs[i].receiveShadows = false;
            }

            _phase = Random.value * Mathf.PI * 2f;
        }

        /// <summary>
        /// 親（敵）のワールドスケール。0 割りと極端な値を避けて返す。
        /// アイコンは「敵の大きさに関わらず同じ大きさ・同じ隙間」で出したいので、
        /// 位置も大きさもこの値で割って親のスケールを打ち消す。
        /// </summary>
        float SafeParentScale()
        {
            Transform t = _mount != null ? _mount : transform;
            float s = t.lossyScale.y;
            if (float.IsNaN(s) || Mathf.Abs(s) < 0.0001f)
                return 1f;
            return Mathf.Abs(s);
        }

        /// <summary>
        /// 敵の頭上で一番高い物より更に上を返す。プレハブごとに身長が違うので固定値にできない。
        ///
        /// レンダラー境界だけでは足りない。敵は頭上にワールド空間の HP バーを持っていて、
        /// それは Canvas（CanvasRenderer）なので <see cref="Renderer"/> には出てこない。
        /// レンダラー基準だけで置くと鍵アイコンが HP バーと同じ高さに来て重なり、
        /// 一番読ませたい物が一番読みにくくなる。UI も含めて頂点を取る。
        /// </summary>
        float ResolveLocalTopY()
        {
            float clearance = _visuals != null ? _visuals.headIconClearance : 0.75f;
            float baseY = transform.position.y;
            float top = float.NegativeInfinity;

            if (DungeonKeyMarkerUtility.TryGetWorldBounds(gameObject, out Bounds b))
                top = b.max.y;

            // ワールド空間 UI（HP バー・ダウンゲージ等）の頂点。
            RectTransform[] rects = GetComponentsInChildren<RectTransform>(true);
            var corners = new Vector3[4];
            for (int i = 0; i < rects.Length; i++)
            {
                if (rects[i] == null)
                    continue;
                rects[i].GetWorldCorners(corners);
                for (int c = 0; c < 4; c++)
                    top = Mathf.Max(top, corners[c].y);
            }

            // ここまではワールド単位。localPosition に入れると親のスケールが掛かるので割る。
            float parent = SafeParentScale();

            if (float.IsNegativeInfinity(top))
                return (2.0f + clearance) / parent; // 何も取れない敵への保険

            return ((top - baseY) + clearance) / parent;
        }

        void LateUpdate()
        {
            if (_pivot == null)
                return;

            float bob = _visuals != null ? _visuals.headIconBob : 0.09f;
            float swaySeconds = _visuals != null ? Mathf.Max(0.2f, _visuals.headIconSwaySeconds) : 2.4f;

            _phase += Time.deltaTime;
            float y = _localTopY + Mathf.Sin(_phase * 2.0f) * (bob / SafeParentScale());
            _pivot.localPosition = new Vector3(0f, y, 0f);

            // 常にカメラへ正対させる。
            // 一周させると真横を向いた瞬間に細い線になって「鍵」だと読めなくなる。
            // 鍵持ちを見分けさせるのが目的のアイコンなので、回すより向けるほうが正しい。
            Camera cam = Camera.main;
            float yaw = cam != null
                ? cam.transform.eulerAngles.y
                : (_phase / swaySeconds) * 360f;

            // 完全な板に見えないよう、正対から左右へゆっくり振る。
            yaw += Mathf.Sin(_phase * (Mathf.PI * 2f / swaySeconds)) * 22f;

            // 敵の向き・傾き・スケールに引きずられると読めなくなるので、
            // 回転はワールド基準で毎フレーム上書きする。
            _pivot.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>撃破時に <see cref="DungeonKeyholder"/> から呼ぶ。鍵は実体のドロップへ引き継ぐ。</summary>
        public void Dismiss()
        {
            if (_pivot != null)
                Destroy(_pivot.gameObject);
            _pivot = null;
            _model = null;
            enabled = false;
        }
    }
}
