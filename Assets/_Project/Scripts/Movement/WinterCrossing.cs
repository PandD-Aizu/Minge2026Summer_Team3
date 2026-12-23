using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>釣り場の西の入り江に冬だけ渡れる氷を張る</summary>
internal sealed class WinterCrossing : IDisposable
{
    // FishingStageの西桟橋と中央桟橋の間で、両岸の釣り場を避けて通路を取る
    private const float CenterZ = -23f;
    private const float HalfDepth = 1.8f;
    private readonly BoxCollider _west;
    private readonly BoxCollider _east;
    private readonly GameObject _ice;
    private readonly float _westX;
    private readonly float _eastX;

    /// <summary>釣り場の両岸の衝突面を確認してから冬の通路を生成する</summary>
    /// <param name="scene">移動中のプレイヤーが属するシーン</param>
    /// <returns>氷の通路、対応しないシーンではnull</returns>
    /// <example>冬の開始時にTryCreate(gameObject.scene)を呼ぶ</example>
    public static WinterCrossing TryCreate(Scene scene)
    {
        if (scene.name != "FishingStage") return null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name != "Stopper") continue;
            var west = root.transform.Find("left (1)")?.GetComponent<BoxCollider>();
            var east = root.transform.Find("center")?.GetComponent<BoxCollider>();
            if (west == null || east == null || !west.enabled || !east.enabled) break;
            if (!west.bounds.Contains(new Vector3(-35f, 1.9f, CenterZ))
                || !east.bounds.Contains(new Vector3(-15.7f, 1.9f, CenterZ))) break;

            return new WinterCrossing(west, east);
        }

        Debug.LogWarning("西の入り江の境界が変わったため冬の通路を生成できない");
        return null;
    }

    /// <summary>桟橋と同じ高さに床を置き、元の壁を出入口の分だけ開ける</summary>
    /// <param name="west">西の桟橋の境界</param>
    /// <param name="east">中央の桟橋の境界</param>
    /// <example>TryCreateで両側の境界を検証してから生成する</example>
    private WinterCrossing(BoxCollider west, BoxCollider east)
    {
        _west = west;
        _east = east;
        _westX = west.bounds.min.x;
        _eastX = east.bounds.max.x;

        _ice = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _ice.name = "Winter Crossing";
        SceneManager.MoveGameObjectToScene(_ice, west.gameObject.scene);
        float width = _eastX - _westX + 0.3f;
        float centerX = (_westX + _eastX) * 0.5f;
        _ice.transform.position = new Vector3(centerX, 0.35f, CenterZ);
        _ice.transform.localScale = new Vector3(width, 0.32f, HalfDepth * 2f);

        // 氷板の色と光沢だけを上書きし、共有マテリアルを変更しない
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_BaseColor", new Color(0.52f, 0.86f, 0.98f));
        properties.SetFloat("_Smoothness", 0.92f);
        _ice.GetComponent<Renderer>().SetPropertyBlock(properties);

        // 海へ滑り落ちないよう氷の両縁と元の岸壁を途切れなくつなぐ
        float front = CenterZ - HalfDepth;
        float back = CenterZ + HalfDepth;
        AddBarrier(centerX, width, front, front + 0.2f);
        AddBarrier(centerX, width, back - 0.2f, back);
        foreach (var wall in new[] { west, east })
        {
            var bounds = wall.bounds;
            AddBarrier(bounds.center.x, bounds.size.x, bounds.min.z, front);
            AddBarrier(bounds.center.x, bounds.size.x, back, bounds.max.z);
            wall.enabled = false;
        }
    }

    /// <summary>氷と同じ寿命を持つ落下防止の壁を作る</summary>
    /// <param name="x">壁の中心のX座標</param>
    /// <param name="width">壁の横幅</param>
    /// <param name="start">手前のZ座標</param>
    /// <param name="end">奥のZ座標</param>
    /// <example>氷板の両縁と開口部の左右に配置する</example>
    private void AddBarrier(float x, float width, float start, float end)
    {
        var barrier = _ice.AddComponent<BoxCollider>();
        barrier.center = _ice.transform.InverseTransformPoint(new Vector3(x, 1.5f, (start + end) * 0.5f));
        barrier.size = _ice.transform.InverseTransformVector(new Vector3(width, 2f, end - start));
    }

    /// <summary>氷上や開口部にいる時だけ近い桟橋の中央を求める</summary>
    /// <param name="player">現在の主人公の座標</param>
    /// <param name="shore">安全に戻れる位置</param>
    /// <returns>氷が解ける前に移動が必要ならtrue</returns>
    /// <example>冬が終わる時にDisposeより先に呼ぶ</example>
    public bool TryGetReturnPosition(Vector3 player, out Vector3 shore)
    {
        float x = player.x < (_westX + _eastX) * 0.5f ? _westX - 1.5f : _eastX + 1.5f;
        shore = new Vector3(x, 0.1f, CenterZ);
        return Mathf.Abs(player.z - CenterZ) <= HalfDepth + 0.5f
            && player.x >= _westX - 0.5f && player.x <= _eastX + 0.5f;
    }

    /// <summary>元の境界を復帰し、氷板と追加の壁を取り除く</summary>
    /// <example>週替わりまたはシーン破棄時に呼ぶ</example>
    public void Dispose()
    {
        if (_west != null) _west.enabled = true;
        if (_east != null) _east.enabled = true;
        if (_ice != null) UnityEngine.Object.Destroy(_ice);
    }
}
