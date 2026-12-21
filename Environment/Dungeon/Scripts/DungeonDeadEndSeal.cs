using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 行き止まり(未使用ソケット)を塞ぐ封鎖壁。
    ///
    /// 生成側は Fit() を呼ぶだけで、見た目には一切触らない。
    /// 見た目を変えたいときは decorationRoot の中身を差し替える(または overrideMaterial を
    /// プロファイルで指定する)だけで、全ダンジョン・全レイヤーに反映される。
    /// 将来「壊せる壁 / 壊せない壁」を記号で分けるときは、ここに封鎖記号を入れる。
    ///
    /// ローカル空間の想定: 原点 = 開口の床中央 / +Y = 上 / +Z = 塞ぐ向き(プレイヤーから見て奥)。
    /// </summary>
    [DisallowMultipleComponent]
    public class DungeonDeadEndSeal : MonoBehaviour
    {
        [Header("構造")]
        [Tooltip("実際に開口を塞ぐ板。MeshFilter / MeshRenderer / BoxCollider を持つこと")]
        public Transform slab;

        [Tooltip("装飾の差し替えスロット。Fit() ではスケールされないので、ここに置いた物は等倍のまま保たれる")]
        public Transform decorationRoot;

        [Header("開口の覆い方")]
        [Tooltip("指定サイズより板を大きく作る量(m)。はみ出た分は通路の壁・床・天井の裏に隠れる。" +
                 "開口の実寸が sealWallSize とずれていても隙間(空が見える等)が出ないようにするための保険")]
        [Min(0f)] public float oversize = 3f;

        [Tooltip("板を開口面より奥に引っ込める量(m)。少し凹ませると開口の側面が見えて、" +
                 "『通路に蓋がされている』ではなく『通路がそこで終わっている』と読める")]
        [Min(0f)] public float recess = 0.15f;

        [Header("見た目")]
        [Tooltip("テクスチャ1タイルのワールドサイズ(m)。周囲の壁と同じ値にすると継ぎ目が目立たない。" +
                 "0 以下ならUVを引き伸ばす(従来のCubeと同じ)")]
        [Min(0f)] public float textureTileSize = 2f;

        [Tooltip("装飾スロットを板の表面からどれだけ手前に置くか(m)")]
        [Min(0f)] public float decorationOffset = 0.02f;

        Mesh _mesh;

        /// <summary>開口サイズに合わせて板を整形する。</summary>
        public void Fit(float width, float height, float thickness)
        {
            width = Mathf.Max(0.01f, width);
            height = Mathf.Max(0.01f, height);
            thickness = Mathf.Max(0.01f, thickness);

            // 開口の実寸ズレを吸収するため、板は指定サイズより一回り大きく作る。
            // はみ出た分は通路側の壁・床・天井に隠れるので、プレイヤーからは開口ぴったりに見える。
            float w = width + oversize;
            float h = height + oversize;

            if (slab != null)
            {
                slab.localRotation = Quaternion.identity;
                slab.localScale = Vector3.one;           // メッシュ側で実寸を作るのでスケールは等倍
                slab.localPosition = new Vector3(0f, height * 0.5f, thickness * 0.5f + recess);

                BuildBox(w, h, thickness);

                var mf = slab.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = _mesh;

                var bc = slab.GetComponent<BoxCollider>();
                if (bc != null)
                {
                    bc.center = Vector3.zero;
                    bc.size = new Vector3(w, h, thickness);
                }
            }

            if (decorationRoot != null)
            {
                // 装飾は等倍のまま。板の手前(プレイヤー側)の面に貼り付く位置に置く。
                decorationRoot.localRotation = Quaternion.identity;
                decorationRoot.localScale = Vector3.one;
                decorationRoot.localPosition = new Vector3(0f, height * 0.5f, recess - decorationOffset);
            }
        }

        /// <summary>板のマテリアルを差し替える(レイヤーごとに周囲の壁と揃えるため)。</summary>
        public void SetMaterial(Material mat)
        {
            if (mat == null || slab == null) return;
            var mr = slab.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
        }

        /// <summary>テクスチャ1タイルのワールドサイズを差し替える。Fit() より先に呼ぶこと。</summary>
        public void SetTileSize(float tileSize)
        {
            if (tileSize > 0f) textureTileSize = tileSize;
        }

        /// <summary>周囲の壁からマテリアルとテクスチャ密度をまとめて引き継ぐ。Fit() より先に呼ぶこと。</summary>
        public void SetLook(Material mat, float tileSize)
        {
            SetMaterial(mat);
            SetTileSize(tileSize);
        }

        /// <summary>
        /// 実寸のボックスメッシュを生成する。UV はワールドサイズ / textureTileSize なので、
        /// 板を大きくしてもレンガ等のテクスチャ密度が周囲の壁とずれない。
        /// </summary>
        void BuildBox(float w, float h, float d)
        {
            if (_mesh == null)
            {
                _mesh = new Mesh();
                _mesh.name = "DeadEndSealBox";
                _mesh.hideFlags = HideFlags.DontSave;
            }

            float x = w * 0.5f, y = h * 0.5f, z = d * 0.5f;
            float tile = textureTileSize;
            // tile <= 0 なら面いっぱいに1タイル(従来のCube相当)
            float uW = tile > 0f ? w / tile : 1f;
            float uH = tile > 0f ? h / tile : 1f;
            float uD = tile > 0f ? d / tile : 1f;

            var v = new Vector3[24];
            var n = new Vector3[24];
            var uv = new Vector2[24];
            var tri = new int[36];

            // 面の定義: 原点, 右方向, 上方向, 法線, U範囲, V範囲
            AddFace(v, n, uv, tri, 0, new Vector3(-x, -y, -z), Vector3.right * w, Vector3.up * h, Vector3.back, uW, uH);   // -Z (プレイヤー側)
            AddFace(v, n, uv, tri, 1, new Vector3(x, -y, z), Vector3.left * w, Vector3.up * h, Vector3.forward, uW, uH);   // +Z
            AddFace(v, n, uv, tri, 2, new Vector3(-x, -y, z), Vector3.forward * -d, Vector3.up * h, Vector3.left, uD, uH); // -X
            AddFace(v, n, uv, tri, 3, new Vector3(x, -y, -z), Vector3.forward * d, Vector3.up * h, Vector3.right, uD, uH); // +X
            AddFace(v, n, uv, tri, 4, new Vector3(-x, y, -z), Vector3.right * w, Vector3.forward * d, Vector3.up, uW, uD); // +Y
            AddFace(v, n, uv, tri, 5, new Vector3(-x, -y, z), Vector3.right * w, Vector3.back * d, Vector3.down, uW, uD);  // -Y

            _mesh.Clear();
            _mesh.vertices = v;
            _mesh.normals = n;
            _mesh.uv = uv;
            _mesh.triangles = tri;
            _mesh.RecalculateTangents();
            _mesh.RecalculateBounds();
        }

        static void AddFace(Vector3[] v, Vector3[] n, Vector2[] uv, int[] tri,
                            int face, Vector3 origin, Vector3 right, Vector3 up, Vector3 normal,
                            float uMax, float vMax)
        {
            int i = face * 4;
            v[i + 0] = origin;
            v[i + 1] = origin + right;
            v[i + 2] = origin + right + up;
            v[i + 3] = origin + up;
            for (int k = 0; k < 4; k++) n[i + k] = normal;
            uv[i + 0] = new Vector2(0f, 0f);
            uv[i + 1] = new Vector2(uMax, 0f);
            uv[i + 2] = new Vector2(uMax, vMax);
            uv[i + 3] = new Vector2(0f, vMax);

            int t = face * 6;
            tri[t + 0] = i + 0; tri[t + 1] = i + 2; tri[t + 2] = i + 1;
            tri[t + 3] = i + 0; tri[t + 4] = i + 3; tri[t + 5] = i + 2;
        }
    }
}
