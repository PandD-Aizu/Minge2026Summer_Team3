using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Material;
using _Project.Scripts.Fishing;
using Controller;
using Cysharp.Threading.Tasks;
using ExchangePoint;
using Fishing;
using InventoryData;
using LifetimeScopes;
using MiniGame;
using Quota;
using R3;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using Upgrades;
using VContainer;

/// <summary>独立した一時セーブで目標ごとの釣果と強化を時系列で検証する</summary>
public static class FishingGoalPlayChecks
{
    private static IObjectResolver _root;
    private static GameSaveCoordinator _save;
    private static GameProgress _progress;
    private static Inventory _inventory;
    private static QuotaPresenter _quota;
    private static UpgradeService _upgrades;
    private static SeabirdFlight _flight;
    private static FishingTargetProvider _spot;
    private static MethodInfo _dispatch;
    private static QuotaData[] _quotas;
    private static QuotaData _original, _temporary;
    private static IDisposable _subscription;
    private static System.Threading.Tasks.Task<bool> _load;
    private static System.Random _random;
    private static int _goal, _phase, _rodFish, _shadowFish, _birdFish, _attempts, _success;
    private static int _scoopFish, _lampFish;
    private static bool _extended;
    private static bool _seaOnly;
    private static bool _withShadow;
    private static bool _optimized;
    private static bool _birdFirst;
    private static FishLampService _lamp;
    private static float _scale;
    private static double _now, _rodAt, _shadowAt, _birdAt, _end, _timeout;
    private static double _scoopAt, _lampAt, _lastScoop;
    private static string _path;
    public static string Result { get; private set; } = "未実行";

    /// <summary>Play中に指定目標を一時セーブで検証する</summary>
    /// <param name="goal">1000、2000、5000、10000、15000のいずれか</param>
    /// <param name="extended">集魚灯と網も使用する場合true</param>
    /// <param name="seaOnly">海釣りと竿・針の強化だけを使用する場合true</param>
    /// <param name="withShadow">海釣り限定時に影釣りも使用する場合true</param>
    /// <param name="optimized">獲得速度の増分と価格で強化を選ぶ場合true</param>
    /// <param name="birdFirst">海鳥を優先する比較戦略の場合true</param>
    /// <example>Run(1000)で独立した1週間を検証する</example>
    public static void Run(int goal, bool extended = false, bool seaOnly = false, bool withShadow = false, bool optimized = false, bool birdFirst = false)
    {
        if (!EditorApplication.isPlaying || _phase != 0 || (goal != 1000 && goal != 2000 && goal != 5000 && goal != 10000 && goal != 15000))
            throw new InvalidOperationException("Play中に有効な目標を指定する");
        _scale = Time.timeScale;
        try
        {
            _goal = goal;
            _extended = extended;
            _seaOnly = seaOnly;
            _withShadow = withShadow;
            _optimized = optimized;
            _birdFirst = birdFirst;
            _rodFish = _shadowFish = _birdFish = _attempts = _success = 0;
            _scoopFish = _lampFish = 0;
            _root = UnityEngine.Object.FindAnyObjectByType<GameLifetimeScope>().Container;
            _path = Path.Combine(Application.dataPath, "../Temp", "fishing-goal-" + Guid.NewGuid().ToString("N") + ".json");
            typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_root.Resolve<SaveService>(), _path);
            _save = _root.Resolve<GameSaveCoordinator>();
            _progress = _root.Resolve<GameProgress>();
            _inventory = _root.Resolve<Inventory>();
            _lamp = _root.Resolve<FishLampService>();
            _quota = _root.Resolve<QuotaPresenter>();
            _upgrades = _root.Resolve<UpgradeService>();
            Check(_save.BeginNewGame(), "新規状態");
            _progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
            _progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
            _progress.SetStoryFlag(StoryFlag.FirstExchangeCompleted);
            _progress.BeginMainGame();
            Check(_root.Resolve<TutorialController>().TryRestorePersistentData(
                new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編");
            var day = _root.Resolve<DayStartController>();
            day.TryStartDay(day.MorningId);
            Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 500 }, out _), "初期資金");
            if (_birdFirst) Buy(UpgradeEffect.Seabirds, 1);
            else if (!_optimized)
            {
                Buy(UpgradeEffect.MultiHook, 1);
                if (!_seaOnly || _withShadow) Buy(UpgradeEffect.ShadowFishing, 1);
                Buy(UpgradeEffect.SplitRod, 1);
                if (_extended && !_seaOnly) BuyLamp();
            }
            _load = _root.Resolve<SceneLoadService>().LoadSceneAsync("FisshingStage").AsTask();
            _random = new System.Random(42);
            _phase = 1;
            _timeout = EditorApplication.timeSinceStartup + 600;
            Result = "検証中 " + goal;
            EditorApplication.update += Tick;
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>実シーンのサービスを使い、仮想時刻順に釣果を確定する</summary>
    /// <example>EditorApplication.updateから呼ぶ</example>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            if (EditorApplication.timeSinceStartup > _timeout) throw new TimeoutException();
            if (_phase == 1)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "釣り場");
                _spot = UnityEngine.Object.FindObjectsByType<FishingTargetProvider>(FindObjectsSortMode.None)
                    .First(x => x.FishCandidates != null && x.FishCandidates.Count > 0);
                _flight = UnityEngine.Object.FindAnyObjectByType<FishingSceneLifetimeScope>()
                    .Container.Resolve<SeabirdFlight>();
                _dispatch = typeof(SeabirdFlight).GetMethod("Dispatch", BindingFlags.Instance | BindingFlags.NonPublic);
                _root.Resolve<Input.InputModeService>().SwitchToPlayer();
                _quotas = (QuotaData[])typeof(QuotaPresenter).GetField("_quotaData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_quota);
                _original = _quotas[1];
                _temporary = UnityEngine.Object.Instantiate(_original);
                typeof(QuotaData).GetField("_quotaAmount", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_temporary, _goal);
                _quotas[1] = _temporary;
                typeof(QuotaPresenter).GetMethod("IssueQuota", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(_quota, new object[] { 1, 7, "一週間後の朝まで", false });
                var rules = _root.Resolve<WeeklyRuleService>();
                if (rules.NeedsSelection && rules.Candidates.Count > 0) rules.Select(rules.Candidates[0]);
                _subscription = _quota.Results.Subscribe(r => { });
                _now = 0;
                _end = (_quota.DeadlineSeconds - _progress.GameSeconds.CurrentValue) / 60d;
                _rodAt = 30;
                if (_optimized) OptimizeBuy();
                if (_birdFirst) BirdFirstBuy();
                _shadowAt = _upgrades.ShadowFishingEnabled
                    ? UpgradeService.GetShadowWaitSeconds(_upgrades.ShadowFishingLevel) + 7 : double.PositiveInfinity;
                _birdAt = double.PositiveInfinity;
                if (_upgrades.SeabirdLevel > 0) _birdAt = SeabirdFlight.Interval(_upgrades.SeabirdLevel);
                _scoopAt = _lampAt = double.PositiveInfinity;
                _lastScoop = double.NegativeInfinity;
                if (_extended && !_seaOnly && _inventory.Has(FishLampService.ItemId))
                {
                    PlaceLamp();
                }
                Time.timeScale = 0;
                _phase = 2;
                return;
            }
            if (_phase != 2) return;
            for (int i = 0; i < 4; i++)
            {
                if ((_extended || _seaOnly) && _root.Resolve<QuotaService>().Progress >= _goal)
                {
                    FinishReport();
                    return;
                }
                double next = Math.Min(Math.Min(_rodAt, _shadowAt), Math.Min(_birdAt, Math.Min(_scoopAt, _lampAt)));
                if (next >= _end)
                {
                    Advance(_end);
                    FinishReport();
                    return;
                }
                bool rod = next == _rodAt;
                bool shadow = !rod && next == _shadowAt;
                bool scoop = !rod && !shadow && next == _scoopAt;
                bool lamp = !rod && !shadow && !scoop && next == _lampAt;
                Advance(next);
                if (rod)
                {
                    _rodAt = _now + 30;
                    if (_extended && !_seaOnly && _upgrades.FishScoopEnabled && _now - _lastScoop >= 10.5)
                    {
                        _scoopAt = _now + 0.5;
                        _rodAt += 0.5;
                    }
                    _attempts++;
                    if (_random.NextDouble() < 0.7)
                    {
                        var fish = PickFish();
                        if (fish != null)
                        {
                            _success++;
                            var result = _random.NextDouble() < 0.5 ? MiniGameResult.Great : MiniGameResult.Good;
                            int count = MiniGameResultPresenter.GetMainCount(result, _upgrades.MultiHookLevel);
                            var extras = _spot.SelectExtras(fish, _upgrades.SplitRodLevel);
                            var items = new Dictionary<int, int> { [fish.ItemId] = count };
                            foreach (var extra in extras) items.Add(extra.ItemId, 1);
                            Check(_save.TrySaveRodCatch(items, fish.ItemId, extras.Select(x => x.ItemId)), "海釣り保存");
                            _rodFish += count + extras.Count;
                        }
                    }
                }
                else if (shadow)
                {
                    var fish = PickFish();
                    if (fish != null && _random.NextDouble() < _upgrades.ShadowFishingSuccessRate)
                    {
                        Check(_save.TrySaveShadowCatch(fish.ItemId), "影保存");
                        _shadowFish++;
                    }
                    _shadowAt = _now + _upgrades.ShadowFishingWaitSeconds + 7;
                }
                else if (scoop)
                {
                    _scoopAt = double.PositiveInfinity;
                    _lastScoop = _now;
                    var rules = _root.Resolve<WeeklyRuleService>();
                    int? excluded = rules.ActiveItem(WeeklyRuleEffect.ExcludeFish);
                    var candidates = _spot.FishCandidates.Where(f => f != null && !f.IsAbnormal
                        && f.ItemId != excluded && (rules.ForcedFish == null || rules.ForcedFish == f)).ToArray();
                    if (candidates.Length > 0)
                    {
                        var fish = candidates[_random.Next(candidates.Length)];
                        Check(_save.TrySaveSingleCatch(fish.ItemId, true), "網保存");
                        _scoopFish++;
                    }
                }
                else if (lamp)
                {
                    if (_lamp.Count < FishLampService.Capacity) _lampAt = _now + 1;
                    else
                    {
                        int count = _lamp.Count;
                        Check(_save.TryCollectFishLamp(), "集魚灯回収");
                        _lampFish += count;
                        _lampAt = _now + 180;
                    }
                }
                else
                {
                    var quotaService = _root.Resolve<QuotaService>();
                    int before = quotaService.Progress;
                    _save.SetSeabirdCooldown(0);
                    _dispatch.Invoke(_flight, new object[] { false });
                    _birdFish += quotaService.Progress - before;
                    _birdAt = _now + (_save.SeabirdCooldownRemaining > 0 ? _save.SeabirdCooldownRemaining : 30);
                }
                SellAndBuy();
                if (_optimized || _birdFirst)
                {
                    if (_upgrades.ShadowFishingEnabled && double.IsPositiveInfinity(_shadowAt))
                        _shadowAt = _now + _upgrades.ShadowFishingWaitSeconds + 7;
                    if (_inventory.Has(FishLampService.ItemId) && double.IsPositiveInfinity(_lampAt))
                        PlaceLamp();
                }
                if (!_seaOnly && _upgrades.SeabirdLevel > 0)
                    _birdAt = Math.Min(_birdAt, _now + SeabirdFlight.Interval(_upgrades.SeabirdLevel));
            }
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>設置済み魚候補を使い集魚灯を設置する</summary>
    /// <example>購入直後に呼ぶ</example>
    private static void PlaceLamp()
    {
        Check(_lamp.TryArm(), "集魚灯装備");
        var pose = new Pose(_spot.transform.position, Quaternion.identity);
        Check(_lamp.TryPlace("goal-check", pose, pose.position,
            _spot.FishCandidates.Where(f => f != null).Select(f => f.ItemId).ToList(),
            () => _save.SaveManual()), "集魚灯設置");
        _lampAt = _now + 180;
    }

    /// <summary>比較プレイで使う集魚灯を1個だけ購入する</summary>
    private static void BuyLamp()
    {
        var shop = _root.Resolve<ExchangePointService>();
        var lamp = shop.Catalog.FindById(FishLampService.ItemId);
        if (CanBuyLamp(lamp)) Check(shop.TryBuy(lamp, 1, out _), "集魚灯購入");
    }

    /// <summary>比較プレイで集魚灯を未購入かつ購入できるか確認する</summary>
    /// <param name="lamp">購入する集魚灯の定義</param>
    /// <returns>集魚灯が未所持かつ未設置で、その価格を払える場合true</returns>
    private static bool CanBuyLamp(ItemDefinition lamp) => lamp != null && lamp.PurchasePrice > 0
        && _lamp?.Placed != true && !_inventory.Has(lamp.ItemId) && _inventory.Balance >= lamp.PurchasePrice;

    /// <summary>次の購入による魚の獲得速度の増分を価格で割り、購入順を選ぶ</summary>
    /// <example>売却後の残高で買える間に呼ぶ</example>
    private static void OptimizeBuy()
    {
        var effects = new[] { UpgradeEffect.MultiHook, UpgradeEffect.SplitRod, UpgradeEffect.ShadowFishing,
            UpgradeEffect.Seabirds, UpgradeEffect.FishScoop };
        var shop = _root.Resolve<ExchangePointService>();
        var lamp = shop.Catalog.FindById(FishLampService.ItemId);
        int extraLimit = Math.Max(0, _spot.FishCandidates.Where(f => f != null && !f.IsAbnormal)
            .Select(f => f.ItemId).Distinct().Count() - 1);
        while (true)
        {
            UpgradeDefinition best = null;
            float bestScore = 0;
            foreach (var effect in effects)
            {
                var definition = _upgrades.Definitions.Single(x => x.Effect == effect);
                int level = _upgrades.GetEffectLevel(effect);
                var stage = definition.GetNextStage(level);
                if (stage == null || stage.Price > _inventory.Balance) continue;
                float gain = Rate(effect, level + 1, extraLimit) - Rate(effect, level, extraLimit);
                float score = gain / stage.Price;
                if (score <= bestScore) continue;
                best = definition;
                bestScore = score;
            }
            if (CanBuyLamp(lamp) && 1f / (60f * lamp.PurchasePrice) > bestScore)
            {
                Check(shop.TryBuy(lamp, 1, out _), "集魚灯購入");
                continue;
            }
            if (best == null) return;
            Check(_upgrades.TryBuy(best, _upgrades.GetEffectLevel(best.Effect), out _), "強化購入");
        }
    }

    /// <summary>海鳥を優先して購入し、余った資金で釣りの強化を進める</summary>
    /// <example>比較用の購入方針として呼ぶ</example>
    private static void BirdFirstBuy()
    {
        Buy(UpgradeEffect.Seabirds, 20);
        Buy(UpgradeEffect.MultiHook, 5);
        Buy(UpgradeEffect.SplitRod, 5);
        Buy(UpgradeEffect.ShadowFishing, 6);
        BuyLamp();
        Buy(UpgradeEffect.FishScoop, 1);
        Buy(UpgradeEffect.MultiHook, 20);
        Buy(UpgradeEffect.SplitRod, 20);
    }

    /// <summary>検証条件での段階別の魚獲得速度を秒単位で概算する</summary>
    /// <param name="effect">比較する強化</param><param name="level">購入回数</param>
    /// <param name="extraLimit">釣り場の追加魚種数の上限</param><returns>魚の期待匹数毎秒</returns>
    /// <example>次の購入段階との差を比較する</example>
    private static float Rate(UpgradeEffect effect, int level, int extraLimit)
    {
        if (level <= 0 && effect != UpgradeEffect.MultiHook) return 0;
        switch (effect)
        {
            case UpgradeEffect.MultiHook:
                float good = MiniGameResultPresenter.GetMainCount(MiniGameResult.Good, level);
                float great = MiniGameResultPresenter.GetMainCount(MiniGameResult.Great, level);
                return 0.7f * (good + great) * 0.5f / 30f;
            case UpgradeEffect.SplitRod: return 0.7f * Mathf.Min(level, extraLimit) / 30f;
            case UpgradeEffect.ShadowFishing:
                return UpgradeService.GetShadowSuccessRate(level) / (UpgradeService.GetShadowWaitSeconds(level) + 7);
            case UpgradeEffect.Seabirds: return SeabirdFlight.Birds(level) * 0.5f / SeabirdFlight.Interval(level);
            case UpgradeEffect.FishScoop: return 1f / 30.5f;
            default: return 0;
        }
    }

    /// <summary>目標到達時または期限時点の内訳を記録する</summary>
    /// <example>各目標の検証終了時に呼ぶ</example>
    private static void FinishReport()
    {
        var service = _root.Resolve<QuotaService>();
        Finish("目標=" + _goal + " 実績=" + service.Progress + " " + (service.Progress >= _goal ? "達成" : "未達")
            + " 海釣り=" + _rodFish + " 影=" + _shadowFish + " 海鳥=" + _birdFish
            + " 網=" + _scoopFish + " 集魚灯=" + _lampFish + " 経過分=" + (_now / 60).ToString("F1")
            + " 成功=" + _success + "/" + _attempts + " 残高=" + _inventory.Balance
            + " 針Lv=" + _upgrades.MultiHookLevel + " 影Lv=" + _upgrades.ShadowFishingLevel
            + " 鳥Lv=" + _upgrades.SeabirdLevel + " 竿Lv=" + _upgrades.SplitRodLevel);
    }

    /// <summary>仮想時刻の差分をゲーム内時計へ反映する</summary>
    /// <param name="next">開始からの実時間換算秒</param>
    /// <example>30秒後の釣果を処理する前に呼ぶ</example>
    private static void Advance(double next)
    {
        _progress.AdvanceGameTimeSeconds((float)((next - _now) * 60));
        _now = next;
    }

    /// <summary>現在の時間帯と掟に合う魚を釣り場から選ぶ</summary>
    /// <returns>候補がなければnull</returns>
    /// <example>海釣りと影の釣果抽選に使う</example>
    private static FishDefinition PickFish()
    {
        var rules = _root.Resolve<WeeklyRuleService>();
        int? excluded = rules.ActiveItem(WeeklyRuleEffect.ExcludeFish);
        bool night = _progress.CurrentTimeOfDay == TimeOfDay.Night;
        var candidates = _spot.FishCandidates.Where(f => f != null && f.ItemId != excluded
            && (night || !f.IsAbnormal) && (rules.ForcedFish == null || rules.ForcedFish == f)).ToArray();
        return candidates.Length == 0 ? null : candidates[_random.Next(candidates.Length)];
    }

    /// <summary>指定の強化を上限まで購入する</summary>
    /// <param name="effect">購入する強化</param><param name="limit">購入回数の上限</param>
    /// <example>Buy(UpgradeEffect.MultiHook, 1)で初回購入する</example>
    private static void Buy(UpgradeEffect effect, int limit)
    {
        var definition = _upgrades.Definitions.Single(x => x.Effect == effect);
        int level = _upgrades.GetEffectLevel(effect);
        while (level < limit)
        {
            var stage = definition.GetNextStage(level);
            if (stage == null || _inventory.Balance < stage.Price) return;
            Check(_upgrades.TryBuy(definition, level, out _), "強化購入");
            level++;
        }
    }

    /// <summary>運搬物を即時売却し、決めた順で強化を購入する</summary>
    /// <example>各釣果確定後に呼ぶ</example>
    private static void SellAndBuy()
    {
        var catalog = _root.Resolve<ItemCatalog>();
        var exchange = _root.Resolve<ExchangePointService>();
        foreach (var pair in _inventory.Items.ToArray())
        {
            if (pair.Value <= 0) continue;
            var item = catalog.FindById(pair.Key);
            if (item is FishDefinition fish)
            {
                exchange.TrySell(fish, pair.Value, out _);
            }
            else if (item is MaterialDefinition material) exchange.TrySell(material, pair.Value, out _);
        }
        if (_optimized) { OptimizeBuy(); return; }
        if (_birdFirst) { BirdFirstBuy(); return; }
        if (_seaOnly)
        {
            Buy(UpgradeEffect.MultiHook, 5);
            if (_withShadow) Buy(UpgradeEffect.ShadowFishing, 6);
            Buy(UpgradeEffect.SplitRod, 5);
            Buy(UpgradeEffect.MultiHook, 20);
            Buy(UpgradeEffect.SplitRod, 20);
            return;
        }
        Buy(UpgradeEffect.MultiHook, 5);
        Buy(UpgradeEffect.ShadowFishing, 6);
        if (_extended)
        {
            Buy(UpgradeEffect.FishScoop, 1);
            Buy(UpgradeEffect.FishingGain, 20);
            Buy(UpgradeEffect.MoveSpeed, 20);
            Buy(UpgradeEffect.FishVisibility, 1);
        }
        Buy(UpgradeEffect.Seabirds, 20);
        Buy(UpgradeEffect.MultiHook, 20);
        Buy(UpgradeEffect.SplitRod, 20);
    }

    /// <summary>検査失敗時に理由を通知する</summary>
    /// <param name="ok">検査結果</param><param name="message">検査名</param>
    /// <example>保存成功の確認に使う</example>
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    /// <summary>一時設定を戻して再生を停止する</summary>
    /// <param name="result">検証結果</param>
    /// <example>期限到達時に呼ぶ</example>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _subscription?.Dispose();
        _subscription = null;
        if (_quotas != null && _original != null) _quotas[1] = _original;
        _quotas = null;
        _original = null;
        _temporary = null;
        Time.timeScale = _scale;
        _phase = 0;
        Result = result;
        Debug.Log("[FishingGoalPlayCheck] " + result);
        EditorApplication.isPlaying = false;
    }
}
