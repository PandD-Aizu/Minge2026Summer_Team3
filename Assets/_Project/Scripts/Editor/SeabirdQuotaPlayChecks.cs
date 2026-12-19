using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Fishing;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data.Material;
using Controller;
using Cysharp.Threading.Tasks;
using ExchangePoint;
using InventoryData;
using LifetimeScopes;
using Quota;
using R3;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using Upgrades;
using VContainer;

/// <summary>独立した一時セーブで海鳥を強化しながら週ノルマを期限まで検証する</summary>
public static class SeabirdQuotaPlayChecks
{
    private static IObjectResolver _root;
    private static GameSaveCoordinator _save;
    private static GameProgress _progress;
    private static Inventory _inventory;
    private static QuotaPresenter _quota;
    private static IDisposable _subscription;
    private static System.Threading.Tasks.Task<bool> _load;
    private static int _week, _phase, _deliveries, _sales;
    private static float _oldScale, _oldMaximum;
    private static double _deadline, _nextSale;
    private static string _path;
    private static SeabirdFlight _flight;
    private static MethodInfo _dispatch;
    private static float _nextInterval;
    public static string Result { get; private set; } = "未実行";

    /// <summary>Play中に指定週を独立して開始する</summary>
    /// <param name="week">検証する週 1から4</param>
    /// <example>Run(1)で50匹の期限判定を確認する</example>
    public static void Run(int week)
    {
        if (!EditorApplication.isPlaying || _phase != 0 || week < 1 || week > 4)
            throw new InvalidOperationException("Play中に有効な週を指定する");
        _oldScale = Time.timeScale;
        _oldMaximum = Time.maximumDeltaTime;
        try
        {
            _week = week;
            _deliveries = _sales = 0;
            _root = UnityEngine.Object.FindAnyObjectByType<GameLifetimeScope>().Container;
            _path = Path.Combine(Application.dataPath, "../Temp", "seabird-quota-" + Guid.NewGuid().ToString("N") + ".json");
            typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_root.Resolve<SaveService>(), _path);
            _save = _root.Resolve<GameSaveCoordinator>();
            _progress = _root.Resolve<GameProgress>();
            _inventory = _root.Resolve<Inventory>();
            _quota = _root.Resolve<QuotaPresenter>();
            Check(_save.BeginNewGame(), "新規状態");
            _progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
            _progress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
            _progress.SetStoryFlag(StoryFlag.FirstExchangeCompleted);
            _progress.BeginMainGame();
            Check(_root.Resolve<TutorialController>().TryRestorePersistentData(
                new TutorialSaveData { step = (int)TutorialStep.Completed }, true, out _), "本編段階");
            var day = _root.Resolve<DayStartController>();
            day.TryStartDay(day.MorningId);
            // 初回購入費用だけを準備し、以後は運搬物の売上で強化する
            Check(_inventory.TryRestorePersistentData(new EconomySnapshotData { balance = 500 }, out _), "購入資金");
            var upgrades = _root.Resolve<UpgradeService>();
            var bird = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.Seabirds);
            Check(upgrades.TryBuy(bird, 0, out _), "初回強化");
            Check(_inventory.Balance == 0, "購入後残高");
            _load = _root.Resolve<SceneLoadService>().LoadSceneAsync("FisshingStage").AsTask();
            _phase = 1;
            _deadline = EditorApplication.timeSinceStartup + 120;
            Result = "検証中 " + week;
            EditorApplication.update += Tick;
        }
        catch (Exception ex) { Finish("不合格 " + ex); }
    }

    /// <summary>実シーンで運搬物を売却し、自然進行による期限判定を待つ</summary>
    /// <example>EditorApplication.updateから呼ぶ</example>
    private static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
            if (EditorApplication.timeSinceStartup > _deadline) throw new TimeoutException("期限判定待ち");
            if (_phase == 1)
            {
                if (!_load.IsCompleted) return;
                Check(_load.GetAwaiter().GetResult(), "釣り場");
                var rules = _root.Resolve<WeeklyRuleService>();
                if (rules.NeedsSelection && rules.Candidates.Count > 0) rules.Select(rules.Candidates[0]);
                _root.Resolve<Input.InputModeService>().SwitchToPlayer();
                typeof(QuotaPresenter).GetMethod("IssueQuota", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(_quota, new object[] { _week, 7, "一週間後の朝まで", false });
                if (rules.NeedsSelection && rules.Candidates.Count > 0) rules.Select(rules.Candidates[0]);
                _subscription = _quota.Results.Subscribe(result =>
                {
                    Result = "週" + result.Week + " " + (result.Succeeded ? "達成" : "未達") +
                        " " + result.Current + "/" + result.Target + " 売上=" + _sales +
                        " 所持=" + _inventory.Items.Values.Sum() + " 強化=" + _root.Resolve<UpgradeService>().SeabirdLevel;
                });
                _flight = UnityEngine.Object.FindAnyObjectByType<FishingSceneLifetimeScope>()
                    .Container.Resolve<SeabirdFlight>();
                _dispatch = typeof(SeabirdFlight).GetMethod("Dispatch", BindingFlags.Instance | BindingFlags.NonPublic);
                _nextInterval = _save.SeabirdCooldownRemaining;
                // 自動更新を止め、実際の出発間隔ごとに時計と運搬処理を進める
                Time.timeScale = 0f;
                _deadline = EditorApplication.timeSinceStartup + 600;
                _phase = 2;
                return;
            }
            if (_phase != 2) return;
            if (Result != "検証中 " + _week) { Finish(Result); return; }
            // 1更新あたりの処理数を制限してEditorの操作を可能にする
            for (int step = 0; step < 4; step++)
            {
                float seconds = Mathf.Max(0.01f, _nextInterval) * 60f;
                double remaining = _quota.DeadlineSeconds - _progress.GameSeconds.CurrentValue;
                if (remaining <= seconds)
                {
                    _progress.AdvanceGameTimeSeconds((float)Math.Max(0, remaining));
                    if (Result != "検証中 " + _week) Finish(Result);
                    return;
                }
                _progress.AdvanceGameTimeSeconds(seconds);
                _save.SetSeabirdCooldown(0);
                _dispatch.Invoke(_flight, new object[] { false });
                var upgrades = _root.Resolve<UpgradeService>();
                float interval = SeabirdFlight.Interval(upgrades.SeabirdLevel);
                // 候補がない場合は次の時間帯まで待って再抽選する
                _nextInterval = _save.SeabirdCooldownRemaining > 0
                    ? Mathf.Min(_save.SeabirdCooldownRemaining, interval) : 30f;
                SellAndUpgrade();
            }
        }
        catch (Exception ex) { Finish("不合格 " + ex); }
    }

    /// <summary>運搬物を売却し、売上の範囲内で次の段階を購入する</summary>
    /// <example>各出発の直後に呼ぶ</example>
    private static void SellAndUpgrade()
    {
            var catalog = _root.Resolve<ItemCatalog>();
            var exchange = _root.Resolve<ExchangePointService>();
            foreach (var pair in _inventory.Items.ToArray())
            {
                if (pair.Value <= 0) continue;
                var item = catalog.FindById(pair.Key);
                int before = _inventory.Balance;
                bool sold = item is FishDefinition fish ? exchange.TrySell(fish, pair.Value, out _) :
                    item is MaterialDefinition material && exchange.TrySell(material, pair.Value, out _);
                if (sold) _sales += _inventory.Balance - before;
            }
            // 売上の範囲内で次の段階を順に購入する
            var upgrades = _root.Resolve<UpgradeService>();
            var bird = upgrades.Definitions.Single(x => x.Effect == UpgradeEffect.Seabirds);
            while (upgrades.SeabirdLevel < 20)
            {
                int level = upgrades.SeabirdLevel;
                var stage = bird.GetNextStage(level);
                if (stage == null || _inventory.Balance < stage.Price) break;
                Check(upgrades.TryBuy(bird, level, out _), "追加強化 " + level);
            }
    }

    /// <summary>検査が失敗した場合に理由を通知する</summary>
    /// <param name="ok">検査結果</param><param name="message">検査名</param>
    /// <example>購入の成功確認に使う</example>
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    /// <summary>購読と時間倍率を戻して再生を停止する</summary>
    /// <param name="result">期限判定または検査失敗の内容</param>
    /// <example>期限判定後に呼ぶ</example>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        _subscription?.Dispose();
        _subscription = null;
        Time.timeScale = _oldScale;
        Time.maximumDeltaTime = _oldMaximum;
        _phase = 0;
        Result = result;
        Debug.Log("[SeabirdQuotaPlayCheck] " + result);
        EditorApplication.isPlaying = false;
    }
}

