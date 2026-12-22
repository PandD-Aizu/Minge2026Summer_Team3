using System;
using System.Linq;
using System.Threading;
using _Project.Scripts.Data.Enum;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using MiniGame;
using UnityEditor;
using UnityEngine;

/// <summary>抽選、入力境界、魚の動きとゲージを描画なしで再現検証する</summary>
public static class FishingMiniGameChecks
{
    /// <summary>実際のPrefabと設定からチームの原画が読み込めることを確認する</summary>
    /// <param name="chart">矢印の盤面設定</param><param name="ripple">波紋の表示設定</param>
    /// <example>ミニゲームの抽選検査と同時に実行する</example>
    private static void VerifyArtwork(RouteMiniGameSettings chart, RippleMiniGameSettings ripple)
    {
        const string folder = "Assets/_Project/Prefab/Canvas/";
        var rotation = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "RotationMiniGameCanvas.prefab");
        var gauge = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "GaugeMiniGameCanvas.prefab");
        var result = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "MiniGameResultCanvas.prefab");
        var sprites = rotation.GetComponentsInChildren<UnityEngine.UI.Image>(true)
            .Concat(gauge.GetComponentsInChildren<UnityEngine.UI.Image>(true))
            .Select(image => image.sprite).Where(sprite => sprite).ToArray();
        foreach (string name in new[] { "mini_game_back", "mini_game_bar_001", "mini_game_bar_002", "yazirusi", "tile002", "waku" })
            Check(sprites.Any(s => s.name == name && s.texture.filterMode == FilterMode.Point), "ドット絵の参照 " + name);
        Check(chart.IsPlayable() && chart.Arrow.name == "yazirusi" && chart.Boot.name == "nagakutu"
            && chart.Sun.name == "taiyou" && chart.Moon.name == "tuki" && chart.Focus.border.x > 0
            && chart.MorningChart.name == "tile001" && chart.Chart.name == "tile002", "時間帯別の盤面と金枠");
        Check(ripple.Water.name == "mini_game_back" && ripple.FishShadow.name == "sakana"
            && ripple.BobberSprite == chart.Hook, "波紋の水面・魚影・ウキ");

        // 連続した表示で背景が増えたり釣果画面に残ったりしないことを確認する
        var instance = UnityEngine.Object.Instantiate(result);
        try
        {
            var view = instance.GetComponent<_Project.Scripts.View.MiniGameResultView>();
            view.GreatResult();
            view.GoodResult();
            view.MissResult();
            var plate = instance.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(i => i.name == "ResultPlate");
            Check(plate.sprite == chart.Chart && plate.gameObject.activeSelf, "成績背景の再利用");
            view.HideResult();
            Check(!plate.gameObject.activeSelf, "成績背景の非表示");
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }

    /// <summary>固定乱数と時間刻みで釣りの主要な境界条件を検証する</summary>
    /// <returns>すべて成功した場合の検証結果</returns>
    /// <example>Tools/Fishing/Validate Mini Gamesから実行する</example>
    [MenuItem("Tools/Fishing/Validate Mini Games")]
    public static string Run()
    {
        var fish = ScriptableObject.CreateInstance<FishDefinition>();
        var rotation = ScriptableObject.CreateInstance<RotationMiniGameSettings>();
        var gauge = ScriptableObject.CreateInstance<GaugeMiniGameSettings>();
        try
        {
            var registry = new MiniGameRegistry(new IMiniGameController[] { new Stub(MiniGameType.Rotation), new Stub(MiniGameType.Gauge), new RouteMiniGameController(null, null, null), new RippleMiniGameController(null, null) });
            var selector = new MiniGameSelector(registry);
            VerifyMissCounting(registry, selector, fish, rotation, gauge);
            var data = new SerializedObject(fish);
            var legacy = data.FindProperty("_miniGameSettings");
            legacy.arraySize = 5;
            for (int i = 0; i < 5; i++) legacy.GetArrayElementAtIndex(i).objectReferenceValue = i < 4 ? rotation : gauge;
            data.ApplyModifiedPropertiesWithoutUndo();
            Check(selector.Select(fish, () => 0.499f) == rotation, "目押し4個とゲージ1個でも前半は目押し");
            Check(selector.Select(fish, () => 0.5f) == gauge, "設定数に依存せず50%の境界でゲージになる");
            Check(selector.Select(fish, () => 1f) == gauge, "乱数の上限で配列外参照しない");

            var options = data.FindProperty("_miniGameOptions");
            options.arraySize = 2;
            SetOption(options.GetArrayElementAtIndex(0), rotation, 3);
            SetOption(options.GetArrayElementAtIndex(1), gauge, 1);
            data.ApplyModifiedPropertiesWithoutUndo();
            Check(selector.Select(fish, () => 0.749f) == rotation && selector.Select(fish, () => 0.75f) == gauge, "重み3対1の境界");
            options.GetArrayElementAtIndex(0).FindPropertyRelative("Weight").floatValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            Check(selector.Select(fish, () => 0f) == gauge, "重み0のゲームが選ばれない");
            options.GetArrayElementAtIndex(1).FindPropertyRelative("Settings").arraySize = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            ExpectFailure(() => selector.Select(fish, () => 0), "空の設定を開始しない");
            ExpectFailure(() => new MiniGameRegistry(new[] { new Stub(MiniGameType.Gauge), new Stub(MiniGameType.Gauge) }), "重複登録を検出する");

            var gate = new MiniGameInputGate();
            Check(!gate.Sample(true) && !gate.Held && !gate.Sample(true), "前段階の長押しを捨てる");
            Check(!gate.Sample(false) && gate.Sample(true) && gate.Held, "解放後の新しい押下を受け付ける");
            Check(!gate.Sample(true), "押しっぱなしで再入力しない");

            // 同じ時間を30fpsと144fpsで進めても物理と乱数の状態は一致する
            gauge.GainPerSecond = gauge.LossPerSecond = 0.01f;
            var slow = new GaugeMiniGameModel(gauge, new System.Random(7));
            var fast = new GaugeMiniGameModel(gauge, new System.Random(7));
            for (int i = 0; i < 60; i++) slow.Tick(1f / 30f, true);
            for (int i = 0; i < 288; i++) fast.Tick(1f / 144f, true);
            Check(Mathf.Abs(slow.FishPosition - fast.FishPosition) < 0.0001f && Mathf.Abs(slow.Progress - fast.Progress) < 0.0001f, "fpsによる進行差がない");
            Check(Mathf.Abs(slow.TimeProgress - fast.TimeProgress) < 0.0001f, "fpsによる赤ゲージの進行差がない");
            Check(slow.BarPosition <= 1f - slow.BarSize * 0.5f + 0.000001f, "バーが上端からはみ出さない");
            float before = slow.Progress;
            float timeBefore = slow.TimeProgress;
            slow.Tick(0, false);
            Check(slow.Progress == before && slow.TimeProgress == timeBefore, "ポーズ中は両ゲージとも進まない");

            gauge.HeightRange = new Vector2(0.15f, 0.15f);
            gauge.BarSize = 0.3f; gauge.GainPerSecond = 1; gauge.GraceSeconds = 0;
            var success = new GaugeMiniGameModel(gauge, new System.Random(1));
            success.Tick(1, false);
            Check(success.IsFinished && success.Result == MiniGameResult.Great && success.Progress == 1, "赤70%未満で捕獲するとGreat");
            gauge.HeightRange = new Vector2(0.9f, 0.9f);
            gauge.LossPerSecond = 1; gauge.GainPerSecond = 0.01f;
            var miss = new GaugeMiniGameModel(gauge, new System.Random(1));
            miss.Tick(3, false);
            Check(miss.IsFinished && miss.Result == MiniGameResult.Miss && miss.Progress == 0, "魚を外すとMiss");
            miss.Tick(2, true);
            Check(miss.Progress == 0, "終了後の更新で結果を変えない");

            // 捕獲する刻みを開始猶予で指定し、70%と時間切れの境界を再現する
            gauge.TimeLimitSeconds = 1f;
            gauge.HeightRange = new Vector2(0.15f, 0.15f);
            gauge.GainPerSecond = 120f;
            foreach (float captureTime in new[] { 0.69f, 0.7f, 0.71f, 1f })
            {
                gauge.GraceSeconds = captureTime;
                var timed = new GaugeMiniGameModel(gauge, new System.Random(1));
                timed.Tick(2f, false);
                var expected = captureTime < 0.7f ? MiniGameResult.Great
                    : captureTime < 1f ? MiniGameResult.Good : MiniGameResult.Miss;
                Check(timed.IsFinished && timed.Result == expected, $"赤{captureTime:P0}での捕獲判定は{expected}");
                if (captureTime == 1f)
                    Check(timed.TimeProgress == 1f && timed.Progress < 1f, "時間切れは同時の捕獲より優先する");
                float stoppedTime = timed.TimeProgress;
                timed.Tick(2f, true);
                Check(timed.TimeProgress == stoppedTime && timed.Result == expected, "終了後は時間と成績を固定する");
            }

            // 海図の難易度、逃走後の到達性、時間境界を実データで確認する
            var chart = AssetDatabase.LoadAssetAtPath<RouteMiniGameSettings>("Assets/_Project/SO/MiniGame/SO_TidalRoute.asset");
            var easyRoute = new RouteRound(chart, _Project.Scripts.MiniGame.Difficulty.Easy, 1);
            var hardRoute = new RouteRound(chart, _Project.Scripts.MiniGame.Difficulty.Hard, 1);
            var assisted = new RouteRound(chart, _Project.Scripts.MiniGame.Difficulty.Hard, 1.7f);
            Check(easyRoute.Limit > hardRoute.Limit && assisted.Limit > hardRoute.Limit, "魚と釣具の両方で時間が変わる");
            Check(hardRoute.Cells.Count == chart.Route.Length + 2 && assisted.Cells.Count == chart.Route.Length + 1, "強化すると逃走回数が減る");
            var paths = new System.Collections.Generic.HashSet<string>();
            var obstacles = new System.Collections.Generic.HashSet<string>();
            for (int seed = 0; seed < 128; seed++)
            {
                var round = new RouteRound(chart, _Project.Scripts.MiniGame.Difficulty.Hard, 1, new System.Random(seed));
                var occupied = round.Cells.Concat(round.Boots).Concat(round.Seaweed).ToArray();
                Check(occupied.All(c => c >= 0 && c < RouteMiniGameSettings.Columns * RouteMiniGameSettings.Rows)
                    && occupied.Distinct().Count() == occupied.Length, $"盤面内で経路と障害物が重複しない seed={seed}");
                Check(round.Cells.Count == chart.Route.Length + 2 && round.Boots.Count == chart.Boots.Length
                    && round.Seaweed.Count == chart.Seaweed.Length, $"逃走先と障害物の個数を維持する seed={seed}");
                for (int i = 1; i < round.Cells.Count; i++)
                {
                    var direction = RouteRound.Direction(round.Cells[i - 1], round.Cells[i]);
                    Check(direction.sqrMagnitude == 1 && round.Press(direction), $"隣接するマスへ進める seed={seed}");
                }
                Check(round.Caught, $"最後の逃走先で捕獲できる seed={seed}");
                paths.Add(string.Join(",", round.Cells));
                obstacles.Add(string.Join(",", round.Boots.Concat(round.Seaweed).OrderBy(c => c)));
            }
            Check(paths.Count > 1 && obstacles.Count > 1, "抽選で経路と障害物の配置が変わる");
            int initialGoal = hardRoute.Goal;
            while (!hardRoute.Caught)
                Check(hardRoute.Press(RouteRound.Direction(hardRoute.Cells[hardRoute.Step], hardRoute.Cells[hardRoute.Step + 1])), "逃走後も矢印で到達できる");
            Check(hardRoute.Goal == initialGoal + 2 && hardRoute.Perfect, "途中の逃走で二手延長される");
            easyRoute.Tick(0);
            Check(easyRoute.Remaining == easyRoute.Limit, "ポーズ中は時間を消費しない");
            easyRoute.Tick(easyRoute.Limit);
            Check(!easyRoute.Press(RouteRound.Direction(easyRoute.Cells[0], easyRoute.Cells[1])) && !easyRoute.Caught, "期限ちょうどの入力は捕獲にならない");

            // すべての魚の設定と種類が実際に解決できることを検証する
            foreach (string guid in AssetDatabase.FindAssets("t:FishDefinition", new[] { "Assets/_Project/SO/Item/Fish" }))
            {
                var asset = AssetDatabase.LoadAssetAtPath<FishDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                Check(asset.MiniGameOptions?.Any(o => o?.Type == MiniGameType.TidalRoute && o.Weight > 0) == true,
                    $"{asset.name}: 海図を抽選できる重みで登録する");
                selector.Select(asset, () => 0);
                var last = selector.Select(asset, () => 0.999f);
                if (asset.ItemId is 1001 or 1009)
                {
                    Check(last is RippleMiniGameSettings, $"{asset.name}の抽選で波紋合わせを開始できる");
                    var r = (RippleMiniGameSettings)last;
                    foreach (float edge in new[] { r.Inner, r.GreatInner, r.GreatOuter, r.Outer })
                    {
                        bool great = edge == r.GreatInner || edge == r.GreatOuter;
                        Check(r.Judge(edge) == (great ? MiniGameResult.Great : MiniGameResult.Good), "帯の両端を含む");
                        Check(r.Judge(edge - .0001f) == (edge == r.Inner ? MiniGameResult.Miss :
                            edge == r.GreatOuter ? MiniGameResult.Great : MiniGameResult.Good), "境界の直下");
                        Check(r.Judge(edge + .0001f) == (edge == r.Outer ? MiniGameResult.Miss :
                            edge == r.GreatInner ? MiniGameResult.Great : MiniGameResult.Good), "境界の直上");
                    }
                }
            }
            // 難易度は円の個数だけを変え、同じ道具なら帯の位置と通過時間は一致する
            var rippleBase = AssetDatabase.LoadAssetAtPath<RippleMiniGameSettings>("Assets/_Project/SO/MiniGame/SO_Ripple.asset");
            VerifyArtwork(chart, rippleBase);
            foreach (_Project.Scripts.MiniGame.Difficulty rank in Enum.GetValues(typeof(_Project.Scripts.MiniGame.Difficulty)))
            foreach (float gear in new[] { 1f, 1.7f, 3f })
            {
                var r = new RippleRound(rippleBase, rank, gear, new System.Random(7));
                var baseline = new RippleRound(rippleBase, _Project.Scripts.MiniGame.Difficulty.Normal, gear, new System.Random(11));
                Check(r.Count == (int)rank + 1 && r.Travel == baseline.Travel && r.Inner == baseline.Inner && r.Outer == baseline.Outer
                    && r.GreatInner == baseline.GreatInner && r.GreatOuter == baseline.GreatOuter, "難易度で円の数だけが変わる");
                Check(!Mathf.Approximately(r.RadiusAt(.1f), baseline.RadiusAt(.1f)), "到達タイミングを抽選する");
                float first = r.RadiusAt(.1f);
                for (int i = 0; i < r.Count; i++)
                {
                    Check(!r.Finished && r.Completed == i && r.RadiusAt(0) == 1, "各円は外側から始まる");
                    if (i == 1) Check(!Mathf.Approximately(first, r.RadiusAt(.1f)), "次の円も別のタイミングを使う");
                    r.Press(i == 0 ? r.Outer : r.GreatInner);
                }
                Check(r.Finished && r.Result == MiniGameResult.Good, "全円の成功が必要で、途中のGoodを保持する");
                baseline.Press(0);
                Check(baseline.Finished && baseline.Result == MiniGameResult.Miss, "時間切れで終了する");
            }

            return "PASS: 抽選50%/重み/空設定/重複登録/入力持ち越し/30・144fps/ポーズ/上下端/Great/Good/Miss/赤70%境界/時間切れ/全魚設定/波紋の難易度";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fish);
            UnityEngine.Object.DestroyImmediate(rotation);
            UnityEngine.Object.DestroyImmediate(gauge);
        }
    }

    /// <summary>検証用の抽選設定を保存する</summary>
    /// <param name="option">配列要素</param>
    /// <param name="settings">ゲーム設定</param>
    /// <param name="weight">抽選重み</param>
    /// <example>SetOption(element, gauge, 1)</example>
    private static void SetOption(SerializedProperty option, MiniGameSettings settings, float weight)
    {
        option.FindPropertyRelative("Type").intValue = (int)settings.GameType;
        option.FindPropertyRelative("Weight").floatValue = weight;
        var list = option.FindPropertyRelative("Settings");
        list.arraySize = 1;
        list.GetArrayElementAtIndex(0).objectReferenceValue = settings;
    }

    /// <summary>不正設定が明示的に拒否されることを確認する</summary>
    /// <param name="action">不正設定を渡す操作</param>
    /// <param name="message">期待する条件</param>
    /// <example>ExpectFailure(() => selector.Select(fish, random), "空設定")</example>
    private static void ExpectFailure(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        catch (ArgumentException) { return; }
        throw new Exception(message);
    }

    /// <summary>条件不成立なら検証を停止する</summary>
    /// <param name="condition">検証条件</param>
    /// <param name="message">条件の説明</param>
    /// <example>Check(model.Progress == 0, "失敗")</example>
    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    /// <summary>完了したゲームの失敗だけを数え、成功や中断を除外する</summary>
    /// <param name="registry">結果を固定した検証用の登録</param>
    /// <param name="selector">ゲーム抽選処理</param>
    /// <param name="fish">検証対象の魚</param>
    /// <param name="success">成功する設定</param>
    /// <param name="failure">失敗する設定</param>
    /// <example>Runから3回目の失敗まで検査する</example>
    private static void VerifyMissCounting(MiniGameRegistry registry, MiniGameSelector selector, FishDefinition fish,
        MiniGameSettings success, MiniGameSettings failure)
    {
        var rule = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_HardMinigame.asset");
        using var progress = new _Project.Scripts.Core.GameProgress();
        using var menus = new Input.MenuInputService();
        using var rules = new WeeklyRuleService(new[] { rule }, progress, menus, new Controller.ClockController(), null);
        rules.BeginWeek(1);
        Check(rules.Select(rule.RuleId), "失敗回数の掟を選ぶ");
        var flow = new MiniGameFlowPresenter(registry, selector, rules);
        flow.PlayConfiguredAsync(success, fish, CancellationToken.None).GetAwaiter().GetResult();
        try { flow.PlayConfiguredAsync(failure, fish, new CancellationToken(true)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        Check(rules.Capture().misses == 0, "成功か中断を失敗として数えた");

        for (int i = 1; i <= 3; i++)
        {
            flow.PlayConfiguredAsync(failure, fish, CancellationToken.None).GetAwaiter().GetResult();
            var state = rules.Capture();
            Check(state.misses == i && state.effects.Count == (i == 3 ? 1 : 0), "ミニゲーム失敗の記録と違反予約");
        }
    }

    private sealed class Stub : IMiniGameController
    {
        public MiniGameType GameType { get; }
        /// <summary>検証で対応させる種類を指定する</summary>
        /// <param name="type">登録する種類</param>
        /// <example>new Stub(MiniGameType.Gauge)</example>
        public Stub(MiniGameType type) => GameType = type;
        /// <inheritdoc />
        public bool CanPlay(MiniGameSettings settings) => settings.GameType == GameType;
        /// <inheritdoc />
        public UniTask<MiniGameResult> PlayAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
            => UniTask.FromResult(GameType == MiniGameType.Gauge ? MiniGameResult.Miss : MiniGameResult.Good);
    }
}
