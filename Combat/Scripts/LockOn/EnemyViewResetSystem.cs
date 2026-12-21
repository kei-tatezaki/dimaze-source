using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tageto
{
    /// <summary>
    /// 敵方向への視点リセット。
    ///
    /// ボタンを押した瞬間に「今いちばん狙いやすい敵」を 1 体だけ選び、
    /// カメラをその方向へ短時間で向け直す。やるのはそれだけ。
    ///
    /// 旧 LockOnSystem との違いは<b>状態を持たないこと</b>。
    /// 保持するターゲットが無いので、解除入力も左右切替入力も要らず、
    /// 「押す」1 入力だけで完結する。移動・攻撃・UI は一切この機能を見ない。
    /// </summary>
    public class EnemyViewResetSystem : MonoBehaviour
    {
        [Header("索敵")]
        [SerializeField] Camera targetingCamera;
        [Tooltip("これより遠い敵は視点リセットの対象にしない。")]
        [SerializeField, Min(1f)] float maxTargetDistance = 16f;
        [Tooltip("候補を拾う球判定の半径。maxTargetDistance より少し大きくしておく。")]
        [SerializeField, Min(1f)] float searchRadius = 18f;
        [Tooltip("ON: 画面内に映っている敵しか対象にしない。")]
        [SerializeField] bool requireOnScreen;
        [SerializeField, Range(0f, 0.2f)] float viewportMargin = 0.12f;
        [Tooltip("敵のどの高さを向くか。")]
        [SerializeField, Min(0.5f)] float targetAimHeight = 1.35f;
        [SerializeField] LayerMask enemyLayers;
        [SerializeField, Min(4)] int overlapBufferSize = 32;

        [Header("遮蔽（壁越しは対象外）")]
        [SerializeField] bool requireLineOfSight = true;
        [SerializeField] LayerMask obstacleMask;
        [SerializeField, Min(0.5f)] float eyeHeight = 1.5f;

        [Header("入力")]
        [Tooltip("InputAction が解決できないときにマウス中ボタン／R3 を直接読む。")]
        [SerializeField] bool allowMiddleMouseFallback = true;
        [Tooltip("連打でカメラが暴れないようにする最小間隔（秒）。")]
        [SerializeField, Min(0f)] float inputCooldown = 0.15f;

        [Header("デバッグ")]
        [SerializeField] bool debugLog;
        [Tooltip("エディタ／開発ビルドでは失敗時に必ず警告が出る。製品ビルドでも出したいときだけ ON。")]
        [SerializeField] bool warnWhenNoTargetFound;

        /// <summary>入力を受け付けるか。カットシーンなどから落とす。</summary>
        public bool InputEnabled { get; private set; } = true;

        /// <summary>一度でも視点リセットが成立したか（操作ガイドの判定用）。</summary>
        public bool HasUsedViewReset { get; private set; }

        InputAction _viewResetAction;
        ThirdPersonFollowCamera _followCamera;
        Collider[] _overlapBuffer;
        readonly List<Transform> _candidateRoots = new List<Transform>(16);
        readonly HashSet<int> _candidateRootIds = new HashSet<int>();
        float _nextInputAllowedAt;

        void Awake()
        {
            DisableDuplicateSystemsOnSameObject();

            if (overlapBufferSize < 4)
                overlapBufferSize = 4;
            _overlapBuffer = new Collider[overlapBufferSize];
            ResolveDefaultEnemyLayersIfNeeded();
            RefreshCameraBinding();
        }

        void OnEnable()
        {
            InputEnabled = true;
            ResolveInputAction();
        }

        void Start()
        {
            RefreshCameraBinding();
        }

        void Update()
        {
            if (!CanAcceptInput())
                return;

            ResolveInputAction();

            if (!ReadViewResetPressedThisFrame())
                return;

            if (Time.unscaledTime < _nextInputAllowedAt)
                return;

            _nextInputAllowedAt = Time.unscaledTime + inputCooldown;
            LogViewResetInput();
            TryResetViewToBestEnemy();
        }

        // ── 公開 API ────────────────────────────────────────────────

        /// <summary>今いちばん狙いやすい敵へカメラを向け直す。対象が居なければ何もしない。</summary>
        public bool TryResetViewToBestEnemy()
        {
            RefreshCameraBinding();

            Transform enemy = FindCenterMostEnemy() ?? FindNearestEnemy();
            if (enemy == null)
            {
                WarnViewResetFailed(
                    $"対象なし（候補={_candidateRoots.Count}, 距離≤{maxTargetDistance}m, "
                    + $"camera={(targetingCamera ? targetingCamera.name : "null")}）");
                return false;
            }

            if (_followCamera == null)
            {
                WarnViewResetFailed("ThirdPersonFollowCamera が見つからない");
                return false;
            }

            _followCamera.BeginEnemyViewReset(enemy);
            HasUsedViewReset = true;
            LogViewResetSucceeded(enemy);
            return true;
        }

        /// <summary>
        /// 押したのに何も起きなかったときだけ鳴らす。押下時しか通らないので流れっぱなしにはならない。
        ///
        /// この機能は成功しても UI が一切出ない設計なので、無言で失敗すると
        /// 「ロックオンが消えた」に見えてしまう。原因は必ず残す。
        /// </summary>
        /// <summary>押されたこと自体をエディタに残す。効かないとき、入力とカメラのどちらが原因か 1 押しで分かる。</summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        void LogViewResetInput()
        {
            Debug.Log("[ViewReset] 入力: 押下（中クリック／R3）", this);
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        void LogViewResetSucceeded(Transform enemy)
        {
            Debug.Log($"[ViewReset] → {enemy.name} へ向き直り開始", this);
        }

        void WarnViewResetFailed(string reason)
        {
            if (debugLog || warnWhenNoTargetFound)
            {
                Debug.LogWarning($"[ViewReset] {reason}", this);
                return;
            }

            WarnViewResetFailedInDevelopment(reason);
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        void WarnViewResetFailedInDevelopment(string reason)
        {
            Debug.LogWarning($"[ViewReset] {reason}", this);
        }

        public void SetInputEnabled(bool enabled)
        {
            InputEnabled = enabled;
            if (debugLog)
                Debug.Log($"[ViewReset] InputEnabled={enabled}", this);
        }

        public void BindTargetingCamera(Camera cam)
        {
            if (cam == null)
                return;

            targetingCamera = cam;
            ThirdPersonFollowCamera follow = cam.GetComponent<ThirdPersonFollowCamera>();
            if (follow != null)
                _followCamera = follow;
        }

        // ── 入力 ────────────────────────────────────────────────────

        void ResolveInputAction()
        {
            _viewResetAction = ProjectInputActions.LockOn;
            if (_viewResetAction == null && InputSystem.actions != null)
                _viewResetAction = InputSystem.actions.FindAction("Player/LockOn", throwIfNotFound: false);
        }

        bool CanAcceptInput()
        {
            if (!PlayerInputModeState.IsGameplay)
                return false;
            if (SystemMenuOverlay.IsMenuOpen)
                return false;
            return InputEnabled;
        }

        bool ReadViewResetPressedThisFrame()
        {
            if (_viewResetAction != null && _viewResetAction.enabled && _viewResetAction.WasPressedThisFrame())
                return true;

            if (!allowMiddleMouseFallback)
                return false;

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.middleButton.wasPressedThisFrame)
                return true;

            Gamepad pad = Gamepad.current;
            return pad != null && pad.rightStickButton.wasPressedThisFrame;
        }

        // ── カメラ束縛 ──────────────────────────────────────────────

        void RefreshCameraBinding()
        {
            Transform playerRoot = transform.root;
            ThirdPersonFollowCamera[] follows = FindObjectsByType<ThirdPersonFollowCamera>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            for (int i = 0; i < follows.Length; i++)
            {
                ThirdPersonFollowCamera follow = follows[i];
                if (follow == null || !follow.isActiveAndEnabled)
                    continue;

                Transform followTarget = follow.Target;
                if (followTarget == null || followTarget.root != playerRoot)
                    continue;

                Camera cam = follow.GetComponent<Camera>();
                if (cam == null || !cam.enabled)
                    continue;

                _followCamera = follow;
                targetingCamera = cam;
                return;
            }

            if (_followCamera != null && _followCamera.isActiveAndEnabled
                && targetingCamera != null && targetingCamera.isActiveAndEnabled)
                return;

            _followCamera = null;
            targetingCamera = null;

            for (int i = 0; i < follows.Length; i++)
            {
                ThirdPersonFollowCamera follow = follows[i];
                if (follow == null || !follow.isActiveAndEnabled)
                    continue;

                Camera cam = follow.GetComponent<Camera>();
                if (cam != null && cam.enabled)
                {
                    _followCamera = follow;
                    targetingCamera = cam;
                    return;
                }
            }

            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled)
            {
                targetingCamera = main;
                _followCamera = main.GetComponent<ThirdPersonFollowCamera>();
            }
        }

        // ── 索敵 ────────────────────────────────────────────────────

        void ResolveDefaultEnemyLayersIfNeeded()
        {
            if (enemyLayers.value != 0)
                return;

            enemyLayers = Physics.DefaultRaycastLayers;
            if (CombatBodyTypeLayers.IsDefined)
                enemyLayers |= CombatBodyTypeLayers.MaskOnly;
        }

        Vector3 ResolveAimPoint(Transform root) =>
            CombatLockOnUtility.ResolveAimPoint(root, targetAimHeight);

        bool IsValidTarget(Transform root)
        {
            if (root == null || !root.gameObject.activeInHierarchy)
                return false;
            if (!CombatLockOnUtility.IsLockableEnemyRoot(root, transform.root))
                return false;

            Vector3 aim = ResolveAimPoint(root);
            if (Vector3.Distance(transform.position, aim) > maxTargetDistance)
                return false;

            if (requireOnScreen && !IsOnScreen(aim))
                return false;

            return HasLineOfSight(aim, root);
        }

        bool IsOnScreen(Vector3 worldPos)
        {
            if (targetingCamera == null)
                return false;

            Vector3 vp = targetingCamera.WorldToViewportPoint(worldPos);
            float min = viewportMargin;
            float max = 1f - viewportMargin;
            return vp.z > 0f && vp.x >= min && vp.x <= max && vp.y >= min && vp.y <= max;
        }

        bool HasLineOfSight(Vector3 targetPos, Transform enemyRoot)
        {
            if (!requireLineOfSight)
                return true;

            LayerMask mask = obstacleMask.value != 0
                ? obstacleMask
                : Physics.DefaultRaycastLayers;

            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            return CombatLineOfSightUtility.HasClearLineOfSight(
                eye,
                targetPos,
                transform.root,
                enemyRoot,
                mask);
        }

        void CollectCandidateRoots()
        {
            _candidateRoots.Clear();
            _candidateRootIds.Clear();
            ResolveDefaultEnemyLayersIfNeeded();

            CollectFromOverlap();
            // ダンジョン地形で Overlap バッファが埋まり敵を取り逃すことがあるため、
            // 生存 Vitality も距離走査で拾っておく。
            CollectFromLivingEnemies();
        }

        void CollectFromOverlap()
        {
            Vector3 origin = transform.position + Vector3.up * Mathf.Clamp(targetAimHeight, 0.2f, 2.5f);
            int layerMask = enemyLayers.value != 0
                ? enemyLayers.value
                : Physics.DefaultRaycastLayers;
            if (CombatBodyTypeLayers.IsDefined)
                layerMask |= CombatBodyTypeLayers.MaskOnly;

            int hitCount = Physics.OverlapSphereNonAlloc(
                origin,
                searchRadius,
                _overlapBuffer,
                layerMask,
                QueryTriggerInteraction.Collide);

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null)
                    continue;

                if (!CombatLockOnUtility.TryResolveEnemyRootFromCollider(col, transform.root, out Transform enemyRoot))
                    continue;

                TryAddCandidateRoot(enemyRoot);
            }
        }

        void CollectFromLivingEnemies()
        {
            EnemyCombatVitality[] vitals = FindObjectsByType<EnemyCombatVitality>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            float radiusSqr = maxTargetDistance * maxTargetDistance;
            Vector3 origin = transform.position;
            Transform playerRoot = transform.root;

            for (int i = 0; i < vitals.Length; i++)
            {
                EnemyCombatVitality vitality = vitals[i];
                if (vitality == null || !vitality.isActiveAndEnabled || !vitality.gameObject.activeInHierarchy)
                    continue;

                Transform enemyRoot = CombatLockOnUtility.ResolveLockOnEnemyRootFromVitality(vitality, playerRoot);
                if (enemyRoot == null)
                    continue;

                if ((ResolveAimPoint(enemyRoot) - origin).sqrMagnitude > radiusSqr)
                    continue;

                TryAddCandidateRoot(enemyRoot);
            }
        }

        void TryAddCandidateRoot(Transform enemyRoot)
        {
            if (enemyRoot == null)
                return;
            if (!CombatLockOnUtility.IsLockableEnemyRoot(enemyRoot, transform.root))
                return;
            if (!_candidateRootIds.Add(enemyRoot.GetInstanceID()))
                return;

            _candidateRoots.Add(enemyRoot);
        }

        /// <summary>画面中央にいちばん近い敵。視点リセットの第一候補。</summary>
        Transform FindCenterMostEnemy()
        {
            if (targetingCamera == null)
                return null;

            CollectCandidateRoots();
            Transform best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < _candidateRoots.Count; i++)
            {
                Transform root = _candidateRoots[i];
                if (!IsValidTarget(root))
                    continue;

                Vector3 vp = targetingCamera.WorldToViewportPoint(ResolveAimPoint(root));
                if (vp.z <= 0f)
                    continue;

                float score = new Vector2(vp.x - 0.5f, vp.y - 0.5f).sqrMagnitude;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = root;
                }
            }

            return best;
        }

        /// <summary>画面外しか居ない（背後の敵など）ときの保険。</summary>
        Transform FindNearestEnemy()
        {
            CollectCandidateRoots();
            Transform best = null;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < _candidateRoots.Count; i++)
            {
                Transform root = _candidateRoots[i];
                if (!IsValidTarget(root))
                    continue;

                float distance = Vector3.Distance(transform.position, ResolveAimPoint(root));
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = root;
            }

            return best;
        }

        void DisableDuplicateSystemsOnSameObject()
        {
            EnemyViewResetSystem[] systems = GetComponents<EnemyViewResetSystem>();
            if (systems.Length <= 1)
                return;

            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i] != null && systems[i] != this)
                    systems[i].enabled = false;
            }

            if (debugLog)
                Debug.LogWarning($"[ViewReset] 重複コンポーネント {systems.Length - 1} 件を無効化しました", this);
        }
    }
}
