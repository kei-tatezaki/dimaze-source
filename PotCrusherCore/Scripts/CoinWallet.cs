using System;
using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// PotCrusherCore と本編の所持金を接続するウォレット。
    /// </summary>
    public class CoinWallet : MonoBehaviour
    {
        [SerializeField, Min(0.05f)] private float saveDelay = 0.25f;

        public event Action<int> OnCoinsChanged;

        private bool savePending;
        private float saveAt;

        private void Update()
        {
            if (!savePending || Time.unscaledTime < saveAt)
                return;

            FlushPendingSave();
        }

        private void OnDisable()
        {
            FlushPendingSave();
        }

        public bool AddCoins(int amount) => AddCoins(amount, null);

        /// <param name="worldPoint">拾った場所。「+N」チップをそこから出すために渡す。</param>
        public bool AddCoins(int amount, Vector3? worldPoint)
        {
            if (amount < 1)
                return false;

            GameSessionState session = GameSessionState.Instance;
            if (session == null || !session.TryAddGold(amount, saveImmediately: false, gainWorldPoint: worldPoint))
            {
                Debug.LogWarning("[CoinWallet] 有効なゲームセッションがないため、Gを加算できません。", this);
                return false;
            }

            savePending = true;
            saveAt = Time.unscaledTime + Mathf.Max(0.05f, saveDelay);

            int ownedGold = session.ActiveSave != null
                ? Mathf.RoundToInt(session.ActiveSave.walletGold)
                : 0;
            OnCoinsChanged?.Invoke(ownedGold);
            return true;
        }

        private void FlushPendingSave()
        {
            if (!savePending)
                return;

            GameSessionState session = GameSessionState.Instance;
            if (session == null || !session.FlushActiveSlot())
                return;

            savePending = false;
        }
    }
}
