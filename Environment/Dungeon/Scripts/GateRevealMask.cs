using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 1層ゲート到着演出で、主人公の体を「ゲートの面より下だけ」描かせるマスク。
///
/// <para>
/// 寝かせたゲート（<see cref="WakeUpGateArrival.Orientation.Flat"/>）が倒れた主人公から持ち上がるとき、
/// 面が通り過ぎたところから順に体が見えていく ―― 「ゲートの中から出てくる」絵にするためのもの。
/// 幕（<see cref="CinematicCharacterVeil"/>）は丸ごと出す／消すしかできないので、ここだけシェーダで切る。
/// </para>
///
/// <para>
/// 仕組み: <c>DIMAZE/Character</c> シェーダの <c>_GateRevealPlane</c>（面の式）を
/// MaterialPropertyBlock で主人公の Renderer にだけ渡す。面の上側のピクセルは影・深度も含めて捨てる。
/// 既定値 0 のままのキャラ（敵・仲間）には何も起きない。
/// </para>
///
/// <para>
/// アウトライン（Linework の FreeOutline）は上書きマテリアルで描くのでこのクリップが効かず、
/// 体の輪郭だけが先に見えてしまう。マスクのあいだはアウトライン用の Rendering Layer を外しておく。
/// </para>
/// </summary>
public sealed class GateRevealMask
{
    public const string SupportedShaderName = "DIMAZE/Character";

    static readonly int PlaneId = Shader.PropertyToID("_GateRevealPlane");

    /// <summary><c>CharacterMeshOutline</c> が付けるアウトライン用の Rendering Layer。</summary>
    const uint OutlineRenderingLayerBit = 2u;

    struct Entry
    {
        public Renderer renderer;
        public bool hadPropertyBlock;
        public uint outlineBit;
        public int materialCount;
    }

    readonly List<Entry> _entries = new List<Entry>(16);
    readonly HashSet<Renderer> _set = new HashSet<Renderer>();
    readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

    Vector4 _plane;
    bool _active;

    public GateRevealMask(Transform root)
    {
        if (root == null)
            return;

        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer))
                continue;
            if (r.GetComponentInParent<Canvas>() != null)
                continue;
            if (!UsesSupportedShader(r))
                continue;

            _entries.Add(new Entry
            {
                renderer = r,
                hadPropertyBlock = r.HasPropertyBlock(),
                outlineBit = r.renderingLayerMask & OutlineRenderingLayerBit,
                materialCount = r.sharedMaterials.Length,
            });
            _set.Add(r);
        }
    }

    /// <summary>切れる Renderer が 1 つでもあれば true。無ければ幕で一度に出す従来の見せ方になる。</summary>
    public bool HasTargets => _entries.Count > 0;

    public int Count => _entries.Count;

    /// <summary>このマスクが受け持つ Renderer か（幕の対象から外すのに使う）。</summary>
    public bool Contains(Renderer r) => r != null && _set.Contains(r);

    /// <summary>ワールドの高さ <paramref name="worldY"/> より下だけを描かせる。</summary>
    public void ShowBelowHeight(float worldY)
    {
        // 面の式 dot(n, p) + w。n = 上、w = -高さ。シェーダは dot(n, p) + w &lt; 0（面の下）だけを描く。
        _plane = new Vector4(0f, 1f, 0f, -worldY);
        _active = true;
        Reapply();
    }

    /// <summary>
    /// 立てたゲートの面より「出てきた側」（<paramref name="outward"/> の向き）だけを描かせる。
    /// 面を通り抜けた所から順に体が見えていくので、ゲートから歩み出てくる絵になる（2026-10-16、祭壇の待ち伏せ）。
    /// </summary>
    public void ShowInFrontOfPlane(Vector3 planePoint, Vector3 outward)
    {
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-6f)
            outward = Vector3.forward;
        outward.Normalize();

        // シェーダは dot(n, p) + w < 0 を描く。n = -outward にすると「面の手前（outward 側）」が残る。
        _plane = new Vector4(-outward.x, 0f, -outward.z, Vector3.Dot(outward, planePoint));
        _active = true;
        Reapply();
    }

    /// <summary>
    /// 任意の向きの面（傾いたゲートなど）の <paramref name="keepSide"/> 側だけを描かせる。
    /// <see cref="ShowInFrontOfPlane"/> と違い、法線の高さ成分を捨てない（2026-10-17、マジャーク登場の傾いたゲート）。
    /// </summary>
    public void ShowOnSideOfPlane(Vector3 planePoint, Vector3 keepSide)
    {
        if (keepSide.sqrMagnitude < 1e-6f)
            keepSide = Vector3.down;
        keepSide.Normalize();
        _plane = new Vector4(-keepSide.x, -keepSide.y, -keepSide.z, Vector3.Dot(keepSide, planePoint));
        _active = true;
        Reapply();
    }

    /// <summary>
    /// 最後に渡した面をもう一度書き込む。ほかの誰かが Property Block や Rendering Layer を
    /// 書き換えても描画の前に打ち直せるよう、LateUpdate から毎フレーム呼ぶ。
    /// </summary>
    public void Reapply()
    {
        if (!_active)
            return;

        for (int i = 0; i < _entries.Count; i++)
        {
            Renderer r = _entries[i].renderer;
            if (r == null)
                continue;

            r.GetPropertyBlock(_block);
            _block.SetVector(PlaneId, _plane);
            r.SetPropertyBlock(_block);

            // マテリアルごとの Property Block（EnemyCharacterLook・EnemyHitFlash が付ける）は
            // Renderer 全体のものより優先され、値が混ざらない。ここにも書かないと面が効かない（2026-10-17）。
            for (int m = 0; m < _entries[i].materialCount; m++)
            {
                if (!r.HasPropertyBlock())
                    break;
                r.GetPropertyBlock(_block, m);
                if (_block.isEmpty)
                    continue;
                _block.SetVector(PlaneId, _plane);
                r.SetPropertyBlock(_block, m);
            }

            r.renderingLayerMask &= ~OutlineRenderingLayerBit;
        }
    }

    /// <summary>マスクを外して元へ戻す。二度呼んでも害は無い。</summary>
    public void Clear()
    {
        if (!_active)
            return;

        _active = false;

        for (int i = 0; i < _entries.Count; i++)
        {
            Entry e = _entries[i];
            Renderer r = e.renderer;
            if (r == null)
                continue;

            for (int m = 0; m < e.materialCount; m++)
            {
                r.GetPropertyBlock(_block, m);
                if (_block.isEmpty)
                    continue;
                _block.SetVector(PlaneId, Vector4.zero);
                r.SetPropertyBlock(_block, m);
            }

            if (e.hadPropertyBlock)
            {
                r.GetPropertyBlock(_block);
                _block.SetVector(PlaneId, Vector4.zero);
                r.SetPropertyBlock(_block);
            }
            else
            {
                // もともと Property Block を持っていなかったなら丸ごと外す（SRP Batcher に戻す）。
                r.SetPropertyBlock(null);
            }

            r.renderingLayerMask |= e.outlineBit;
        }
    }

    static bool UsesSupportedShader(Renderer r)
    {
        Material[] materials = r.sharedMaterials;
        if (materials == null || materials.Length == 0)
            return false;

        for (int i = 0; i < materials.Length; i++)
        {
            Material m = materials[i];
            if (m == null || m.shader == null || m.shader.name != SupportedShaderName)
                return false;
        }

        return true;
    }
}
