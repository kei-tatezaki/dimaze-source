using System;

namespace DungeonGen
{
    /// <summary>
    /// 現在の層の「鍵」所持状態。
    ///
    /// 設計上の約束:
    /// - ラン中のランタイム状態のみ。<b>セーブには一切書かない</b>。
    ///   （セーブ形式を変えると審査・移行の両方にリスクが出るため、意図的に持たせていない）
    /// - 層をまたぐたびに落ちる。鍵は「その層の階段を開ける」ためだけのもの。
    /// - 死亡・タイトルへ戻る等では <see cref="ClearAll"/> を呼ぶ。
    /// </summary>
    public static class FloorKeyState
    {
        static int _keyedDepth = int.MinValue;
        static bool _hasKey;
        static bool _layerLocked;

        /// <summary>現在の層の鍵を持っているか。</summary>
        public static bool HasKey => _hasKey;

        /// <summary>今どの層の鍵の話をしているか。層をまたいだ付与を弾くために公開する。</summary>
        public static int CurrentDepth => _keyedDepth;

        /// <summary>
        /// この層が実際に施錠されているか。鍵持ちを確保できた層だけ true。
        ///
        /// <b>これが false の層で鍵を要求してはいけない。</b>
        /// 鍵持ちを置けなかった層は「施錠しない」で通す設計なのに、
        /// 上りゲート側が <see cref="HasKey"/> だけを見ていたため、
        /// 誰も落とさない鍵を待ち続けてその層で詰んでいた。
        /// </summary>
        public static bool IsLayerLocked => _layerLocked;

        /// <summary>鍵の状態が変わったとき。扉・UI はこれを購読する。</summary>
        public static event Action Changed;

        /// <summary>層に入るたびに呼ぶ。鍵は持ち越さない。</summary>
        public static void ResetForLayer(int depth)
        {
            _keyedDepth = depth;
            _layerLocked = false;
            SetHasKey(false);
        }

        /// <summary>
        /// 施錠が成立したことを記録する。<see cref="DungeonFloorKeyPlacer"/> が
        /// 鍵持ちを確保できたときだけ true を渡す。
        /// </summary>
        public static void SetLayerLocked(bool locked)
        {
            if (_layerLocked == locked)
                return;

            _layerLocked = locked;
            Changed?.Invoke();
        }

        /// <summary>ラン終了・タイトルへ戻るときに呼ぶ。</summary>
        public static void ClearAll()
        {
            _keyedDepth = int.MinValue;
            _layerLocked = false;
            SetHasKey(false);
        }

        /// <summary>鍵持ちを倒したときに呼ばれる。</summary>
        public static void GrantKey()
        {
            SetHasKey(true);
        }

        /// <summary>
        /// 指定した層に対してだけ鍵を与える。層が既に切り替わっていれば何もしない。
        ///
        /// 落ちた鍵（<see cref="DungeonKeyPickup"/>）は破棄時に取り逃し保険として付与するが、
        /// 層移動でシーンごと消えるときも破棄は走る。深度で弾かないと
        /// 「次の層に降りた瞬間、前の層の鍵で扉が開いている」という事故になる。
        /// </summary>
        public static void GrantKeyForDepth(int depth)
        {
            if (depth != _keyedDepth)
                return;
            SetHasKey(true);
        }

        static void SetHasKey(bool value)
        {
            if (_hasKey == value)
                return;

            _hasKey = value;
            Changed?.Invoke();
        }
    }
}
