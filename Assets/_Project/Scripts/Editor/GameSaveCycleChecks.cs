using System;
using System.IO;
using _Project.Scripts.Core;
using Cysharp.Threading.Tasks;
using Controller;
using InventoryData;
using Quota;
using R3;
using SaveSettings;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>独立した一時セーブで手動保存、朝夜の自動保存、週進行と失敗復帰を検証する</summary>
public static class GameSaveCycleChecks
{
    /// <summary>一時ファイルで進行と保存失敗の回帰検査をまとめて実行する</summary>
    /// <example>UnityのexecuteMethodにGameSaveCycleChecks.RunBatchを指定する</example>
    public static void RunBatch()
    {
        Debug.Log(Run());
        Debug.Log(SaveServiceChecks.Run());
        Debug.Log(ClockControllerChecks.Run());
        Debug.Log(TutorialRetryChecks.Run());
        Debug.Log(TutorialRetryChecks.RunAsync().GetAwaiter().GetResult());
        Debug.Log(FishingMiniGameChecks.Run());
        AutoNetChecks.Run();
    }

    /// <summary>追加不具合の3経路を独立して検査し、失敗しても残る経路を続ける</summary>
    public static void RunAdditionalBatch()
    {
        int failures = 0;
        void Test(string name, Action action)
        {
            try { action(); Debug.Log("PASS EXTRA: " + name); }
            catch (Exception ex) { failures++; Debug.LogError("FAIL EXTRA: " + name + " " + ex); }
        }

        Test("旧保存点の網と返金", RunLegacyNetRetry);
        Test("大型魚の網すくい候補", RunSpecialScoopTarget);
        Test("自動網回収", AutoNetChecks.Run);
        if (failures != 0) throw new InvalidOperationException($"追加検査の不合格: {failures}件");
    }

    /// <summary>保存の復元、夜と朝の自動保存、週末の達成と週初めへの復帰を検証する</summary>
    /// <returns>全検査に成功した場合の結果文字列</returns>
    /// <example>Tools/Save/Validate Game Save Cycleから実行する</example>
    [MenuItem("Tools/Save/Validate Game Save Cycle")]
    public static string Run()
    {
        RunManualSaveAndRestore();
        RunFirstCatchRestart();
        RunFirstExchangeRestart(false);
        RunFirstExchangeRestart(true);
        RunFirstExchangeRestart(false, true);
        RunInputAfterCaptureFailure();
        RunFishingAcrossMorning();
        RunRuleSaveAndRestore();
        RunTutorialSaveAndResume();
        RunNightRetry(false);
        RunNightRetry(true);
        RunWeekWriteFailure();
        RunLampDeadline(0f);
        RunLampDeadline(1f);
        RunMorningAndNightAutosave();
        RunWeeklyAdvanceAndRetry();
        RunMidweekSaveRestartAndRetry();
        RunLegacyNetRetry();
        RunSpecialScoopTarget();
        RunDeadlineRestart(RuleType.MustCatchFish);
        RunDeadlineRestart(RuleType.CatchExactCount);
        RunNewGameReset();
        RunFishDiscovery();
        RunSeabirds();
        return "PASS: 手動保存と再起動復元、初回夜ノルマ途中・達成後の再開、朝・夜の自動保存、週達成と未達復帰、新規開始時の状態初期化";
    }

    /// <summary>初回の釣果確定直後に終了しても、魚と夕方の帰還案内が同時に復元されるか確認する</summary>
    /// <example>Runから演出終了前の再起動を検査する</example>
    private static void RunFirstCatchRestart()
    {
        using var f = new Fixture();
        f.Tutorial.NotifyRadioInteracted();
        var catchItems = new System.Collections.Generic.Dictionary<int, int> { [1001] = 1 };
        int before = f.Inventory.GetCount(1001);
        Check(f.Coordinator.SaveManual(), "初回昼の事前保存");

        // 保存失敗で釣果や時計、物語フラグが先行しない
        using (new FileStream(f.SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!f.Coordinator.TrySaveRodCatch(catchItems, 1001, Array.Empty<int>())
                && f.Inventory.GetCount(1001) == before && f.Tutorial.IsFirstFishingPending
                && f.Tutorial.CurrentStep == TutorialStep.CatchDayFish && f.Progress.GameSeconds.CurrentValue == 7 * 3600,
                "初回の保存失敗で進行が変化した");

        Check(f.Coordinator.TrySaveRodCatch(catchItems, 1001, Array.Empty<int>()), "初回釣果の再試行");
        using var resumed = new Fixture(f.SavePath, false);
        Check(resumed.Inventory.GetCount(1001) == before + 1 && !resumed.Tutorial.IsFirstFishingPending
            && resumed.Tutorial.CurrentStep == TutorialStep.ReturnToCollectionAtNight
            && resumed.Progress.GameSeconds.CurrentValue == 17 * 3600 && !resumed.Tutorial.CanCast,
            "初回の魚と夕方の帰還案内が同時に復元されない");
        Check(f.Tutorial.NotifyFishCaught() && !f.Tutorial.NotifyFishCaught()
            && f.Progress.GameSeconds.CurrentValue == resumed.Progress.GameSeconds.CurrentValue,
            "演出終了時の進行と再開時の進行が異なる");
    }

    /// <summary>初回の売却、直接交換、一括売却の直後に保存済みの案内と所持品が一致するか検証する</summary>
    /// <param name="direct">直接交換ならtrue</param>
    /// <param name="batch">一括売却ならtrue</param>
    private static void RunFirstExchangeRestart(bool direct, bool batch = false)
    {
        using var f = new Fixture(withPresenter: true);
        f.SetTutorialStep(TutorialStep.ExchangeFirstFish);
        f.Progress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
        f.RestoreEconomy(100, 1, 0);
        var fish = (_Project.Scripts.Data.Fish.FishDefinition)f.Exchange.Catalog.FindById(1001);
        var recipe = EconomyChecks.Assets.Recipes[0];
        Check(f.Coordinator.SaveManual(), "初回交換の事前保存");

        bool Trade() => direct ? f.Exchange.TryExchange(recipe, 1, out _)
            : batch ? f.Exchange.TrySellAll(1, fish.SellPrice, out _)
            : f.Exchange.TrySell(fish, 1, out _);
        using (new FileStream(f.SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!Trade() && f.Tutorial.CurrentStep == TutorialStep.ExchangeFirstFish
                && !f.Progress.HasStoryFlag(StoryFlag.FirstExchangeCompleted)
                && f.Inventory.GetCount(1001) == 1 && f.Inventory.Balance == 100,
                "初回交換の保存失敗で進行や所持品が変化した");

        Check(Trade() && f.Tutorial.CurrentStep == TutorialStep.TalkToRadioAfterFirstExchange,
            "初回交換の進行が更新されない");
        using var resumed = new Fixture(f.SavePath, false);
        Check(resumed.Tutorial.CurrentStep == TutorialStep.TalkToRadioAfterFirstExchange
            && resumed.Progress.HasStoryFlag(StoryFlag.FirstExchangeCompleted)
            && resumed.Inventory.GetCount(1001) == 0
            && resumed.Inventory.Balance == (direct ? 100 : 100 + fish.SellPrice),
            "初回交換直後の再開で進行と所持品が一致しない");
        Check(resumed.Tutorial.NotifyRadioInteracted(), "再開後のラジオで進行できない");
    }

    /// <summary>捕獲中の釣り終了から遷移失敗で現場に戻った場合の入力マップを検証する</summary>
    private static void RunInputAfterCaptureFailure()
    {
        var player = new GameObject("Input restore check");
        var actions = new PlayerInputAction();
        using var menus = new Input.MenuInputService();
        try
        {
            var reader = player.AddComponent<PlayerInputReader>();
            reader.Construct(actions, menus);
            var mode = new Input.InputModeService(actions);
            Check(reader.CanStartGameplayAction, "通常操作の初期状態");
            mode.SwitchToMiniGame();
            var capture = reader.BlockGameplayInput();
            var presentation = reader.BlockGameplayInput();

            // 釣り終了時にはまだ捕獲中なので、通常入力を有効化しない
            actions.MiniGame.Disable();
            reader.RestorePlayerMapAfterGameplayBlock();
            Check(!actions.Player.enabled && !reader.CanOpenPauseMenu, "捕獲中に通常入力を解放した");
            presentation.Dispose();
            Check(!actions.Player.enabled && !reader.CanStartGameplayAction, "別の入力制限を無視した");
            capture.Dispose();
            Check(actions.Player.enabled && !actions.MiniGame.enabled && reader.CanStartGameplayAction
                && reader.CanOpenPauseMenu, "捕獲終了後の通常操作が復元されない");

            // 次のシーンへ移る場合は古いプレイヤーの保留を破棄する
            mode.SwitchToMiniGame();
            var leaving = reader.BlockGameplayInput();
            actions.MiniGame.Disable();
            reader.RestorePlayerMapAfterGameplayBlock();
            player.SetActive(false);
            leaving.Dispose();
            Check(!actions.Player.enabled, "無効になったプレイヤーが入力を再開した");
        }
        finally
        {
            Object.DestroyImmediate(player);
            actions.Disable();
            Object.DestroyImmediate(actions.asset);
        }
    }

    /// <summary>投竿中に朝を迎えたときは選択を保留し、釣り終了後に一度だけ受け付ける</summary>
    /// <example>Runで日付変更をまたぐ釣りを検査する</example>
    private static void RunFishingAcrossMorning()
    {
        using var f = new Fixture(withPresenter: true);
        f.Progress.BeginMainGame();
        f.SetTutorialStep(TutorialStep.Completed);
        f.Presenter.Initialize();
        Check(f.Rules.Select(f.Rules.Candidates[0]) && f.Presenter.TryBeginFishing(), "投竿開始");
        f.Progress.AdvanceGameTimeSeconds(86400);
        string candidate = f.Rules.Candidates[0];
        Check(f.Rules.NeedsSelection && !f.Rules.Select(candidate), "釣り中に掟が決定された");
        f.Presenter.EndFishing();
        Check(!f.Presenter.TryBeginFishing() && f.Rules.Select(candidate)
            && !f.Rules.Select(candidate) && f.Presenter.TryBeginFishing(), "釣り終了後の掟選択と再投竿");
        f.Presenter.EndFishing();
    }

    /// <summary>初回夜の再開後に未達で戻り、新規開始後には以前の経済状態を復元しない</summary>
    /// <param name="legacy">旧形式のように出発時点を除いて再開する場合true</param>
    /// <example>Runで新旧の両形式を調べる</example>
    private static void RunNightRetry(bool legacy)
    {
        using var source = new Fixture(withPresenter: true);
        source.Presenter.Initialize();
        source.Progress.StartNight();
        source.Tutorial.RestoreNightFishing(false);
        source.SetTutorialStep(TutorialStep.CatchNightFish);
        source.Progress.AdvanceGameTimeByHours(3);
        Check(source.Coordinator.TrySaveSingleCatch(1001), "夜釣り途中の保存に失敗");
        var data = source.Save.LoadSaveData();
        Check(data.gameplay.quotaProgress == 1, "練習の釣果を保存できない");
        if (legacy)
        {
            data.hasWeekStart = false;
            data.weekStart = null;
            Check(source.Save.WriteSaveData(data), "旧形式の作成に失敗");
        }

        using var f = new Fixture(source.SavePath, false, true);
        using var placements = new StagePlacements();
        using var retry = new TutorialRetryController(f.Progress, f.Tutorial, f.DayStart, f.Inventory,
            f.Effects, placements, () => UniTask.FromResult(true), f.Lamps, f.Coordinator);
        retry.Initialize();
        f.Presenter.Initialize();
        Check(f.Quota.Progress == 1 && f.Inventory.GetCount(1001) == 3, "再開前に釣果が失われた");
        f.Progress.AdvanceGameTimeSeconds((float)f.Presenter.DeadlineSeconds - f.Progress.GameSeconds.CurrentValue);
        Check(f.Results.Count == 1 && !f.Results[0].Succeeded && retry.HasCheckpoint, "練習失敗時の保存点がない");
        Check(retry.RestartAsync().GetAwaiter().GetResult() && f.Quota.Progress == 0
            && f.Progress.GameSeconds.CurrentValue == 19 * 3600 && f.Inventory.GetCount(1001) == (legacy ? 3 : 2)
            && f.Save.LoadSaveData().gameplay.quotaProgress == 0, "練習再挑戦で夜の状態を復元できない");

        // 同じRootを使う新規ゲームで前回の保存点を再利用しない
        Check(f.Coordinator.BeginNewGame() && !retry.HasCheckpoint, "新規開始に夜釣り保存点が残った");
        f.Progress.StartNight();
        f.Tutorial.RestoreNightFishing(false);
        Check(retry.RestartAsync().GetAwaiter().GetResult() && f.Inventory.Balance == 100
            && f.Inventory.GetCount(1001) == 0, "新規開始後に旧所持品を復元した");
    }

    /// <summary>週切替の保存が失敗しても、次の保存で新しい週の開始時点を残す</summary>
    /// <example>Runで2週目の書き込みだけを拒否する</example>
    private static void RunWeekWriteFailure()
    {
        using var f = new Fixture(withPresenter: true);
        f.Progress.BeginMainGame();
        f.SetTutorialStep(TutorialStep.Completed);
        f.Presenter.Initialize();
        f.Progress.RecordFishCaught(1001);
        f.Progress.RecordFishCaught(1001);
        float start = (float)f.Presenter.DeadlineSeconds;
        f.Progress.AdvanceGameTimeSeconds(start - f.Progress.GameSeconds.CurrentValue);
        using (new FileStream(f.SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            f.Presenter.AcknowledgeResult();

        f.Progress.AdvanceGameTimeByHours(2);
        Check(f.Coordinator.SaveManual(), "ロック解除後に保存できない");
        var data = f.Save.LoadSaveData();
        Check(data.gameplay.quotaWeek == 2 && data.weekStart.quotaWeek == 2
            && data.weekStart.progress.gameSeconds == start, "前週または途中の保存点を保存した");
        using var resumed = new Fixture(f.SavePath, false, true);
        resumed.Presenter.Initialize();
        resumed.Progress.AdvanceGameTimeSeconds((float)resumed.Presenter.DeadlineSeconds - resumed.Progress.GameSeconds.CurrentValue);
        var retry = new WeeklyRetryController(resumed.Coordinator, resumed.Presenter, () => UniTask.FromResult(true));
        Check(retry.RestartAsync().GetAwaiter().GetResult() && resumed.Progress.CurrentWeek.CurrentValue == 2
            && resumed.Progress.GameSeconds.CurrentValue == start, "2週目の失敗で前週へ戻った");
    }

    /// <summary>期限到達と集魚灯の蓄積が重なっても直前の保存を保持する</summary>
    /// <param name="over">期限から進める秒数</param>
    /// <example>Runで期限ちょうどと1秒後を検査する</example>
    private static void RunLampDeadline(float over)
    {
        using var f = new Fixture(withPresenter: true);
        f.Progress.BeginMainGame();
        f.SetTutorialStep(TutorialStep.Completed);
        f.Presenter.Initialize();
        float due = (float)f.Presenter.DeadlineSeconds;
        f.Progress.AdvanceGameTimeSeconds(due - f.Progress.GameSeconds.CurrentValue - FishLampService.Interval);
        f.Lamps.Restore(new FishLampSaveData { spotId = "test", position = new float[3],
            waterPosition = new float[3], nextSeconds = due, candidateIds = new() { 1001 } });
        Check(f.Coordinator.SaveManual(), "集魚灯の保存に失敗");
        f.Progress.AdvanceGameTimeSeconds(FishLampService.Interval + over);
        Check(f.Lamps.Count == 1 && f.Results.Count == 1, "期限と蓄積が同時に発生しない");
        using var resumed = new Fixture(f.SavePath, false, true);
        resumed.Presenter.Initialize();
        Check(resumed.Coordinator.HasPlayableSave && resumed.Results.Count == 0
            && resumed.Progress.GameSeconds.CurrentValue == due - FishLampService.Interval, "期限切れの蓄積で上書きした");

        // 旧版ですでに期限超過したデータは同じ週の開始点から復元し、読み込みだけでは書き換えない
        if (over <= 0f) return;
        var old = f.Save.LoadSaveData();
        old.gameplay.progress.gameSeconds = due + over;
        Check(f.Save.WriteSaveData(old), "期限超過データの準備に失敗");
        using var recovered = new Fixture(f.SavePath, false, true);
        recovered.Presenter.Initialize();
        Check(recovered.Coordinator.HasPlayableSave && recovered.Results.Count == 0
            && recovered.Progress.GameSeconds.CurrentValue == old.weekStart.progress.gameSeconds
            && f.Save.LoadSaveData().gameplay.progress.gameSeconds == due + over, "期限超過データの復元に失敗");
    }

    /// <summary>日次の一括獲得・翌日効果・週初めへの巻き戻しを実ファイル経由で確認する</summary>
    /// <example>Runで通常の手動保存と合わせて実行する</example>
    private static void RunRuleSaveAndRestore()
    {
        using var source = new Fixture();
        source.Progress.BeginMainGame();
        source.SetTutorialStep(TutorialStep.Completed);
        source.Quota.StartQuota(source.Quotas[1]);
        source.Coordinator.UpdateQuotaState(1, source.Progress.GameSeconds.CurrentValue + 7 * 86400, true);
        Check(source.Coordinator.CaptureWeekStart(), "掟選択前の保存");
        var limit = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/Rule_CatchLimit.asset");
        Check(source.Rules.Select(limit.RuleId), "匹数制限の確定");
        Check(source.Coordinator.TrySaveRodCatch(
            new System.Collections.Generic.Dictionary<int, int> { [1001] = 9, [1002] = 2 },
            1001, new[] { 1002 }), "複数匹の保存");

        using var resumed = new Fixture(source.SavePath, false);
        Check(resumed.Rules.Is(RuleType.CatchLimit) && resumed.Rules.Capture().day.fishCount == 11, "匹数制限の進捗復元");
        resumed.Progress.AdvanceGameTimeSeconds(86400);
        Check(resumed.Coordinator.SaveManual(), "翌日効果の保存");
        using var next = new Fixture(source.SavePath, false);
        Check(next.Rules.ActiveItem(WeeklyRuleEffect.HalfPrice).HasValue, "半額の復元");
        Check(next.Coordinator.TryRestoreWeekStart(out _) && next.Rules.NeedsSelection
            && next.Rules.ActiveItem(WeeklyRuleEffect.HalfPrice) == null, "週初めで違反を取り消す");
    }

    /// <summary>海鳥の混合運搬、ノルマ、売却、保存復元と強化データを検証する</summary>
    /// <example>Validate Game Save Cycleから実行する</example>
    private static void RunSeabirds()
    {
        using var fixture = new Fixture(withPresenter: true);
        fixture.Progress.BeginMainGame();
        fixture.SetTutorialStep(TutorialStep.Completed);
        fixture.Presenter.Initialize();

        fixture.Coordinator.SetSeabirdCooldown(11f);
        Check(fixture.Coordinator.TryDeliverSeabirds(
            new System.Collections.Generic.Dictionary<int, int> { [1001] = 2, [4003] = 1 },
            new[] { 1001, 1001 }), "海鳥の混合運搬を保存できない");
        Check(fixture.Inventory.GetCount(1001) == 4 && fixture.Inventory.GetCount(4003) == 1
            && fixture.Quota.Progress == 2, "海鳥の所持品またはノルマが一致しない");

        var catalog = AssetDatabase.LoadAssetAtPath<_Project.Scripts.Data.Item.ItemCatalog>(
            "Assets/_Project/SO/Item/ItemCatalog.asset");
        var can = catalog.FindById(4003) as _Project.Scripts.Data.Material.MaterialDefinition;
        Check(can != null && can.SellPrice == 10 && can.PurchasePrice == 0 && can.ItemImage != null,
            "空き缶のカタログまたは画像が無効");
        var exchange = new ExchangePoint.ExchangePointService(fixture.Inventory, catalog);
        int balance = fixture.Inventory.Balance;
        Check(exchange.TrySell(can, 1, out _) && fixture.Inventory.GetCount(4003) == 0
            && fixture.Inventory.Balance == balance + 10, "空き缶を10円で売却できない");
        Check(!exchange.TrySell(can, 1, out _), "所持していない空き缶を売却できた");

        using var restored = new Fixture(fixture.SavePath, false);
        Check(Mathf.Approximately(restored.Coordinator.SeabirdCooldownRemaining, 11f)
            && restored.Inventory.GetCount(1001) == 4, "海鳥の保存状態が復元されない");

        var upgrade = AssetDatabase.LoadAssetAtPath<Upgrades.UpgradeDefinition>(
            "Assets/_Project/AddressableAssets/Economy/Upgrades/Seabirds.asset");
        Check(upgrade != null && upgrade.IsValid() && upgrade.MaxLevel == 20, "海鳥の強化定義が無効");
        for (int i = 0; i < 20; i++)
            Check(upgrade.GetNextStage(i).Price == (i + 1) * 500, "海鳥の強化価格が一致しない");
        Check(_Project.Scripts.Fishing.SeabirdFlight.Birds(20) == 10
            && _Project.Scripts.Fishing.SeabirdFlight.Interval(20) == 5f, "海鳥の最大強化値が一致しない");
    }

    /// <summary>主人公の釣果、補助釣果、売却、週初め復元の発見履歴を検証する</summary>
    private static void RunFishDiscovery()
    {
        using var source = new Fixture();
        Check(!source.Progress.IsFishDiscovered(1001), "旧セーブの発見履歴は空で始まる");
        source.Progress.RecordFishCaught(1003);
        Check(!source.Progress.IsFishDiscovered(1003), "補助釣果を発見に含めない");

        var legacy = JsonUtility.FromJson<GameProgressSaveData>(
            "{\"gameSeconds\":25200,\"storyFlags\":[],\"lastCaughtFishId\":1003}");
        Check(source.Progress.TryRestorePersistentData(legacy, out _)
            && !source.Progress.IsFishDiscovered(1003), "旧形式の進行を復元できない");

        Check(source.Coordinator.TrySaveRodCatch(
            new System.Collections.Generic.Dictionary<int, int> { [1001] = 2, [1002] = 1 },
            1001, new[] { 1002 }), "竿の釣果を保存できない");
        Check(source.Progress.IsFishDiscovered(1001) && source.Progress.IsFishDiscovered(1002),
            "分裂竿の魚種が記録されない");

        source.Quota.StartQuota(source.Quotas[1]);
        source.Coordinator.UpdateQuotaState(1, 500000f, true);
        Check(source.Coordinator.CaptureWeekStart(), "発見履歴の週初め保存に失敗");
        Check(source.Coordinator.TrySaveSingleCatch(1004, true), "網の釣果を保存できない");
        Check(source.Coordinator.TrySaveSingleCatch(1004, true), "同種を再取得できない");
        Check(source.Coordinator.TrySaveShadowCatch(1003)
            && !source.Progress.IsFishDiscovered(1003), "影釣りの魚を発見に含めた");
        Check(source.Inventory.Remove(1004, 2) && source.Progress.IsFishDiscovered(1004),
            "売却で発見履歴が消えた");

        using var restored = new Fixture(source.SavePath, false);
        Check(restored.Progress.IsFishDiscovered(1001) && restored.Progress.IsFishDiscovered(1002)
            && restored.Progress.IsFishDiscovered(1004) && !restored.Progress.IsFishDiscovered(1003),
            "続きからの発見履歴が一致しない");
        Check(source.Coordinator.TryRestoreWeekStart(out _) && !source.Progress.IsFishDiscovered(1004)
            && source.Progress.IsFishDiscovered(1001), "週初めの発見履歴が一致しない");
        source.Progress.ResetForNewGame();
        Check(!source.Progress.IsFishDiscovered(1001), "新規開始で発見履歴が残った");
    }

    /// <summary>初回夜の2匹目と5匹目の保存から再開し、追加の釣果を続けられることを検証する</summary>
    /// <example>Runの前半で実行する</example>
    private static void RunTutorialSaveAndResume()
    {
        VerifyTutorialSaveAndResume(2, 2);
        VerifyTutorialSaveAndResume(5, 3);
    }

    /// <summary>期限とノルマ進捗を復元し、再開後の釣果を所持品へ追加できることを検証する</summary>
    /// <param name="caughtFish">保存前の所持魚数</param>
    /// <param name="quotaProgress">保存する練習ノルマの進捗</param>
    /// <example>2匹の途中と5匹の達成後を別々の一時セーブで検証する</example>
    private static void VerifyTutorialSaveAndResume(int caughtFish, int quotaProgress)
    {
        using var source = new Fixture(withPresenter: true);
        SetTutorialStep(source, TutorialStep.CatchNightFish);
        source.Quota.StartQuota(source.Quotas[0]);
        Check(source.Quota.TryRestoreProgress(source.Quotas[0], quotaProgress),
            "夜ノルマの途中または達成済み進捗を設定できない");
        source.Tutorial.SetNightFishingQuotaProgress(quotaProgress, source.Quotas[0].QuotaAmount);
        float deadline = source.Progress.GameSeconds.CurrentValue + 24f * 3600f;
        source.Coordinator.UpdateQuotaState(0, deadline, true);
        for (int i = 0; i < caughtFish; i++) source.Inventory.Add(1001);
        int expectedFishCount = source.Inventory.GetCount(1001);
        Check(source.Coordinator.SaveManual(), "初回夜のノルマと所持魚を保存できない");

        using var restored = new Fixture(source.SavePath, false, true);
        restored.Presenter.Initialize();
        Check(restored.Tutorial.CurrentStep == TutorialStep.CatchNightFish
            && restored.Tutorial.CanStartFishing,
            "保存再開後に初回夜の釣りを続けられない");
        Check(restored.Coordinator.TryGetRestoredQuota(out int week, out int progress, out float restoredDeadline)
            && week == 0 && progress == quotaProgress && Mathf.Approximately(restoredDeadline, deadline),
            "初回夜ノルマの進捗または期限が保存再開で変わった");
        Check(!restored.IsAnnouncementPending, "保存再開で初回夜ノルマを中央告知し直した");
        Check(restored.Inventory.GetCount(1001) == expectedFishCount,
            "保存再開後に夜の所持魚数が一致しない");

        restored.Progress.RecordFishCaught(1001);
        restored.Inventory.Add(1001);
        Check(!restored.Tutorial.NotifyFishCaught()
            && restored.Tutorial.CurrentStep == TutorialStep.CatchNightFish,
            "保存再開後の追加釣果で夜釣りが強制終了した");
        Check(restored.Inventory.GetCount(1001) == expectedFishCount + 1
            && restored.Quota.Progress == Math.Min(3, quotaProgress + 1),
            "保存再開後の追加釣果が所持品またはノルマへ正しく反映されない");
        Check(restored.Presenter.DeadlineSeconds == deadline,
            "保存再開後の追加釣果で期限が変わった");
        Check(restored.Coordinator.SaveManual(), "再開後の追加釣果を保存できない");
    }

    /// <summary>時計、チュートリアル、所持品、強化、ノルマを保存して新規サービスへ復元する</summary>
    private static void RunManualSaveAndRestore()
    {
        using var source = new Fixture();
        source.Progress.BeginMainGame();
        source.Progress.AdvanceGameTimeByHours(2);
        source.RestoreEconomy(7500, 4, 3);
        source.SetTutorialStep(TutorialStep.Completed);
        source.Quota.StartQuota(source.Quotas[1]);
        Check(source.Quota.TryRestoreProgress(source.Quotas[1], 1), "試験ノルマの進捗を設定できない");
        const float deadline = 500000f;
        source.Coordinator.UpdateQuotaState(1, deadline, true);
        Check(source.Coordinator.SaveManual(), "ポーズ相当の手動保存に失敗した");
        source.Inventory.Add(1001, 2);

        using var restored = new Fixture(source.SavePath, false);
        Check(Mathf.Approximately(restored.Progress.GameSeconds.CurrentValue, source.Progress.GameSeconds.CurrentValue),
            "続きからの時計を復元できない");
        Check(restored.Tutorial.CurrentStep == TutorialStep.Completed, "チュートリアル段階を復元できない");
        Check(restored.Inventory.Balance == 7500 && restored.Inventory.Items[1001] == 6
            && restored.Inventory.GetUpgradeLevel(1) == 3, "所持品、残高、強化を復元できない");
        Check(restored.Save.LoadSaveData().gameplay.economy.ownedItems[0].count == 6,
            "セーブ後の取引でゲーム進行内の経済状態が古くなった");
        Check(restored.Coordinator.TryGetRestoredQuota(out int week, out int progress, out float restoredDeadline)
            && week == 1 && progress == 1 && Mathf.Approximately(restoredDeadline, deadline),
            "ノルマの週、進捗、期限を復元できない");

        var data = restored.Save.LoadSaveData();
        Check(Mathf.Approximately(data.audioSettings.masterVolume, .4f)
            && data.shownDialogueIds.Contains("save-cycle-history"), "既存音量または会話履歴を保持できない");
    }

    /// <summary>朝の確認完了と19時の夜切り替わりで独立セーブへ自動保存する</summary>
    private static void RunMorningAndNightAutosave()
    {
        using var fixture = new Fixture();
        var initialSave = fixture.Save.LoadSaveData();
        Check(initialSave != null && !initialSave.hasGameplay && !fixture.Coordinator.HasPlayableSave
            && !fixture.Coordinator.HasWeekStartCheckpoint
            && Mathf.Approximately(fixture.Progress.CapturePersistentData().gameSeconds, 7f * 3600f),
            "新規ゲームで未保存の時計や週初めを保存済みと誤認した");
        int morning = fixture.DayStart.MorningId;
        Check(fixture.DayStart.TryStartDay(morning), "朝の確認を完了できない");
        var afterMorning = fixture.Save.LoadSaveData()?.gameplay;
        Check(afterMorning != null && afterMorning.confirmedMorning == morning,
            "朝の確認完了時に自動保存されない");

        fixture.Progress.AdvanceToTimeOfDay(TimeOfDay.Night);
        var afterNight = fixture.Save.LoadSaveData()?.gameplay;
        Check(afterNight != null && Mathf.Approximately(afterNight.progress.gameSeconds,
            fixture.Progress.GameSeconds.CurrentValue), $"夜への切り替わりで自動保存されない: "
                + $"saved={afterNight?.progress?.gameSeconds}, current={fixture.Progress.GameSeconds.CurrentValue}, "
                + $"period={fixture.Progress.CurrentTimeOfDay}");
    }

    /// <summary>期限達成後に次週を発行し、次週失敗後に発行時の状態へ保存・復帰する</summary>
    private static void RunWeeklyAdvanceAndRetry()
    {
        using var fixture = new Fixture(withPresenter: true);
        fixture.Progress.BeginMainGame();
        fixture.SetTutorialStep(TutorialStep.Completed);
        fixture.RestoreEconomy(7500, 4, 3);
        fixture.Presenter.Initialize();

        Check(fixture.Presenter.CurrentQuota.Value == fixture.Quotas[1], "本編1週目のノルマが発行されない");
        fixture.Progress.RecordFishCaught(1001);
        fixture.Progress.RecordFishCaught(1001);
        fixture.Progress.AdvanceGameTimeSeconds((float)(fixture.Presenter.DeadlineSeconds
            - fixture.Progress.GameSeconds.CurrentValue));
        Check(fixture.Results.Count == 1 && fixture.Results[0].Succeeded,
            "目標達成時の週末判定に成功しない");
        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value == fixture.Quotas[2]
            && fixture.Progress.CurrentWeek.CurrentValue == 2 && fixture.Quota.Progress == 0,
            "達成確認後に次週へ進まない");

        float weekStartSeconds = fixture.Progress.GameSeconds.CurrentValue;
        // 売却と同じ保存で売上ノルマも復元できることを確認する
        var fish = (_Project.Scripts.Data.Fish.FishDefinition)fixture.Exchange.Catalog.FindById(1001);
        Check(fixture.Exchange.TrySell(fish, 1, out var error), error);
        using (var resumed = new Fixture(fixture.SavePath, false))
            Check(resumed.Quota.Progress == fish.SellPrice && fixture.Quota.Progress == fish.SellPrice
                && resumed.Inventory.GetCount(1001) == 3 && resumed.Inventory.Balance == 7500 + fish.SellPrice,
                "売却直後の再開で所持品と売上ノルマが一致しない");

        // 素材の単品売却は残高だけに反映し、魚との一括売却でも魚の売上だけを数える
        var can = (_Project.Scripts.Data.Material.MaterialDefinition)fixture.Exchange.Catalog.FindById(4003);
        fixture.Inventory.Add(can.ItemId, 3);
        Check(fixture.Exchange.TrySell(can, 1, out error)
            && fixture.Quota.Progress == fish.SellPrice
            && fixture.Save.LoadSaveData().gameplay.quotaProgress == fish.SellPrice, "素材売却が魚のノルマに加算された");
        int balanceBefore = fixture.Inventory.Balance;
        Check(fixture.Exchange.TryGetSale(out var counts, out long revenue)
            && counts[1001] == 3 && counts[can.ItemId] == 2, "魚と素材の一括売却の見積もり");
        long fishRevenue = 3L * fixture.Exchange.SalePrice(fish);
        using (new FileStream(fixture.SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!fixture.Exchange.TrySellAll(5, revenue, out _) && fixture.Quota.Progress == fish.SellPrice
                && fixture.Inventory.GetCount(1001) == 3 && fixture.Inventory.Balance == balanceBefore,
                "一括売却の保存失敗で進行が変わった");
        Check(fixture.Exchange.TrySellAll(5, revenue, out error)
            && fixture.Inventory.Balance == balanceBefore + revenue
            && fixture.Save.LoadSaveData().gameplay.quotaProgress == fish.SellPrice + fishRevenue
            && fixture.Quota.Progress == fish.SellPrice + fishRevenue, "魚の売上だけが一度加算されない");
        using (var resumed = new Fixture(fixture.SavePath, false))
            Check(resumed.Inventory.Balance == balanceBefore + revenue
                && resumed.Quota.Progress == fish.SellPrice + fishRevenue, "一括売却後の再開で売上が変わった");

        fixture.Progress.StartNight();
        fixture.RestoreEconomy(12000, 6, 2);
        fixture.Progress.AdvanceGameTimeByHours(2);
        fixture.Progress.AdvanceGameTimeSeconds((float)(fixture.Presenter.DeadlineSeconds
            - fixture.Progress.GameSeconds.CurrentValue));
        Check(fixture.Results.Count == 2 && !fixture.Results[1].Succeeded,
            "未達の週末判定に失敗しない");

        var retry = new WeeklyRetryController(fixture.Coordinator, fixture.Presenter,
            () => UniTask.FromResult(true));
        Check(retry.RestartAsync().GetAwaiter().GetResult(),
            "週初めへの復帰に失敗した: " + retry.LastError);
        Check(Mathf.Approximately(fixture.Progress.GameSeconds.CurrentValue, weekStartSeconds)
            && fixture.Progress.CurrentWeek.CurrentValue == 2 && fixture.Quota.Progress == 0,
            "失敗後に週初めの日付とノルマ進捗へ戻らない");
        Check(fixture.Inventory.Balance == 7500 && fixture.Inventory.Items[1001] == 4
            && fixture.Inventory.GetUpgradeLevel(1) == 3,
            "失敗後に週初めの経済状態へ戻らない");
        var persisted = fixture.Save.LoadSaveData();
        Check(Mathf.Approximately(persisted.gameplay.progress.gameSeconds, weekStartSeconds)
            && persisted.gameplay.quotaWeek == 2 && persisted.gameplay.quotaProgress == 0,
            "復元した週初めの状態がディスクへ確定されない");

        fixture.Progress.StartNight();
        Check(fixture.Save.LoadSaveData().gameplay.progress.gameSeconds == fixture.Progress.GameSeconds.CurrentValue,
            "再挑戦で同じ日付の夜に自動保存されない");
    }

    /// <summary>週途中の手動保存を再起動後に失敗しても週初めの保存点へ戻す</summary>
    /// <example>Runの週進行検証の後に実行する</example>
    private static void RunMidweekSaveRestartAndRetry()
    {
        using var source = new Fixture(withPresenter: true);
        source.Progress.BeginMainGame();
        source.SetTutorialStep(TutorialStep.Completed);
        source.RestoreEconomy(7500, 4, 3);
        source.Presenter.Initialize();

        double weekStartSeconds = source.Progress.GameSeconds.CurrentValue;
        double deadline = source.Presenter.DeadlineSeconds;
        Check(source.Coordinator.HasWeekStartCheckpoint,
            "週のノルマ発行時に週初めの保存点が作られない");

        source.Progress.AdvanceGameTimeByHours(24);
        source.Progress.RecordFishCaught(1001);
        source.Inventory.Add(1001);
        source.RestoreEconomy(12000, 5, 1);
        Check(source.Coordinator.SaveManual(), "週途中の手動保存に失敗した");

        using var restored = new Fixture(source.SavePath, false, true);
        restored.Presenter.Initialize();
        Check(restored.Coordinator.HasWeekStartCheckpoint
            && restored.Presenter.CurrentQuota.Value == restored.Quotas[1]
            && restored.Quota.Progress == 1
            && Mathf.Approximately((float)restored.Presenter.DeadlineSeconds, (float)deadline),
            "再起動後に週途中のノルマ、進捗、期限または週初めの保存点を復元できない");

        restored.Progress.AdvanceGameTimeSeconds((float)(restored.Presenter.DeadlineSeconds
            - restored.Progress.GameSeconds.CurrentValue));
        Check(restored.Results.Count == 1 && !restored.Results[0].Succeeded,
            "再起動後の未達期限で週末失敗を判定しない");

        var retry = new WeeklyRetryController(restored.Coordinator, restored.Presenter,
            () => UniTask.FromResult(true));
        Check(retry.RestartAsync().GetAwaiter().GetResult(),
            "再起動後の週初め復帰に失敗した: " + retry.LastError);
        Check(Mathf.Approximately(restored.Progress.GameSeconds.CurrentValue, (float)weekStartSeconds)
            && restored.Progress.CurrentWeek.CurrentValue == 1
            && restored.Quota.Progress == 0
            && Mathf.Approximately((float)restored.Presenter.DeadlineSeconds, (float)deadline),
            "再起動後の週失敗から週初めの日付、進捗、期限へ戻らない");
        Check(restored.Inventory.Balance == 7500
            && restored.Inventory.GetCount(1001) == 4
            && restored.Inventory.GetUpgradeLevel(1) == 3,
            "再起動後の週失敗から週初めの経済状態へ戻らない");

        var persisted = restored.Save.LoadSaveData();
        Check(persisted.hasGameplay && persisted.hasWeekStart
            && Mathf.Approximately(persisted.gameplay.progress.gameSeconds, (float)weekStartSeconds)
            && Mathf.Approximately(persisted.weekStart.progress.gameSeconds, (float)weekStartSeconds),
            "再起動後に復元した週初めが現在セーブと再挑戦点へ保存されない");
    }

    /// <summary>週末の結果を閉じずに終了しても直前の保存と週初めの両方を使えることを確認する</summary>
    /// <param name="type">未達のまま期限を越える掟</param>
    /// <example>RunDeadlineRestart(RuleType.MustCatchFish)</example>
    private static void RunDeadlineRestart(RuleType type)
    {
        using var source = new Fixture(withPresenter: true);
        source.Progress.BeginMainGame();
        source.SetTutorialStep(TutorialStep.Completed);
        source.Presenter.Initialize();
        float start = source.Progress.GameSeconds.CurrentValue;
        float deadline = (float)source.Presenter.DeadlineSeconds;
        var rule = AssetDatabase.LoadAssetAtPath<RuleData>($"Assets/_Project/Scripts/Rule/Rule_{type}.asset");
        Check(source.Rules.Select(rule.RuleId), $"掟を選択できない {type}");

        // 期限直前の保存を作り、それまでの日次通知を処理しておく
        source.Progress.AdvanceGameTimeSeconds(deadline - start - 1f);
        source.Rules.Tick();
        Check(source.Coordinator.SaveManual(), "期限直前に保存できない");
        bool notified = false;
        source.Rules.ProgressChanged += () => notified = true;

        // 時計の通知と次のTickを通し、結果には応答しない
        source.Progress.AdvanceGameTimeSeconds(2f);
        source.Rules.Tick();
        Check(notified && source.Results.Count == 1 && !source.Results[0].Succeeded,
            $"期限超過時の掟更新または失敗判定がない {type}");
        Check(!source.Coordinator.SaveManual(), "結果待ちに期限切れの進行を保存した");

        // 同じ一時ファイルから新しいサービスを起動し、再判定後に週初めへ戻す
        using var resumed = new Fixture(source.SavePath, false, true);
        resumed.Presenter.Initialize();
        Check(resumed.Coordinator.HasPlayableSave && resumed.Coordinator.HasWeekStartCheckpoint
            && resumed.Progress.GameSeconds.CurrentValue == deadline - 1f && resumed.Rules.Is(type),
            $"期限直前の進行を再開できない {type}");
        resumed.Progress.AdvanceGameTimeSeconds(2f);
        Check(resumed.Results.Count == 1 && !resumed.Results[0].Succeeded, "再開後の未達判定がない");
        var retry = new WeeklyRetryController(resumed.Coordinator, resumed.Presenter,
            () => UniTask.FromResult(true));
        Check(retry.RestartAsync().GetAwaiter().GetResult() && resumed.Progress.GameSeconds.CurrentValue == start
            && resumed.Rules.NeedsSelection, $"週初めへ戻れない {type} {retry.LastError}");
    }

    /// <summary>自動網追加前の週初め保存から購入と週再挑戦を行い、返金と網の消去が一致するか検証する</summary>
    private static void RunLegacyNetRetry()
    {
        using var initial = new Fixture(withPresenter: true);
        initial.Progress.BeginMainGame();
        initial.SetTutorialStep(TutorialStep.Completed);
        initial.RestoreEconomy(600, 0, 1);
        initial.Presenter.Initialize();
        var legacy = initial.Save.LoadSaveData();
        legacy.weekStart.economy.hasAutoNets = false;
        legacy.weekStart.economy.autoNets = null;
        legacy.gameplay.economy.hasAutoNets = false;
        legacy.gameplay.economy.autoNets = null;
        legacy.autoNets = null;
        Check(initial.Save.WriteSaveData(legacy), "自動網追加前の週初めを再現");

        using var resumed = new Fixture(initial.SavePath, false, true);
        resumed.Presenter.Initialize();
        using var nets = new AutoNets.AutoNetService(resumed.Inventory, EconomyChecks.Assets, resumed.Progress, () => 0f);
        Check(nets.TryBuyNet(1, out _) && resumed.Inventory.Balance == 300 && nets.Count == 1, "旧セーブで網を購入");
        resumed.Progress.AdvanceGameTimeByHours(2);
        Check(nets.ProcessTime() && nets.GetStoredCount(0) == 1, "購入後の網の中身");
        Check(resumed.Coordinator.TryRestoreWeekStart(out var error), error);
        Check(resumed.Inventory.Balance == 600 && nets.Count == 0, "返金と同時に週途中で買った網を消去できない");
        var persisted = resumed.Save.LoadSaveData();
        Check(persisted.autoNets != null && persisted.autoNets.nets.Count == 0
            && persisted.gameplay.economy.hasAutoNets && persisted.weekStart.economy.hasAutoNets,
            "旧保存点の網がディスク上で初期化されない");
        using var again = new Fixture(initial.SavePath, false);
        using var restoredNets = new AutoNets.AutoNetService(again.Inventory, EconomyChecks.Assets, again.Progress, () => 0f);
        Check(again.Inventory.Balance == 600 && restoredNets.Count == 0, "再起動で返金済みの網が復活した");
    }

    private sealed class NearbyFishTarget : IInteractableTarget
    {
        public bool CanInteract => true;
    }

    /// <summary>大型魚に接近しても網すくいが通常魚を選び、専用魚だけなら候補を表示しないことを検証する</summary>
    private static void RunSpecialScoopTarget()
    {
        using var f = new Fixture(withPresenter: true);
        f.Progress.BeginMainGame();
        f.SetTutorialStep(TutorialStep.Completed);
        f.Presenter.Initialize();
        var assets = EconomyChecks.Assets;
        var specialFish = (_Project.Scripts.Data.Fish.FishDefinition)assets.Items.FindById(1026);
        var normalFish = (_Project.Scripts.Data.Fish.FishDefinition)assets.Items.FindById(1001);
        var q = new SerializedObject(f.Quotas[4]);
        q.FindProperty("_fishDefinition").objectReferenceValue = specialFish;
        q.ApplyModifiedPropertiesWithoutUndo();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(QuotaPresenter).GetMethod("IssueQuota", flags).Invoke(f.Presenter, new object[] { 4, 7, "", false });
        Check(f.Presenter.IsActiveSpecialQuota(specialFish) && !specialFish.IsAbnormal, "大型魚が出現可能な最終ノルマ");

        var root = new GameObject("Scoop selection fixture");
        try
        {
            var player = root.AddComponent<PlayerInputReader>();
            _Project.Scripts.Fishing.FishingSpot CreateSpot(float x, _Project.Scripts.Data.Fish.FishDefinition fish, bool special)
            {
                var go = new GameObject(special ? "Special" : "Normal");
                go.transform.SetParent(root.transform);
                go.transform.position = new Vector3(x, 0, 0);
                var provider = go.AddComponent<Fishing.FishingTargetProvider>();
                if (special)
                {
                    typeof(Fishing.FishingTargetProvider).GetField("_specialFish", flags).SetValue(provider, fish);
                    typeof(Fishing.FishingTargetProvider).GetField("_quota", flags).SetValue(provider, f.Presenter);
                }
                typeof(Fishing.FishingTargetProvider).GetField("_fishDefinition", flags).SetValue(provider, fish);
                var spot = go.AddComponent<_Project.Scripts.Fishing.FishingSpot>();
                var shadow = go.AddComponent<_Project.Scripts.Fishing.FishShadow>();
                var type = typeof(_Project.Scripts.Fishing.FishingSpot);
                type.GetField("_tutorial", flags).SetValue(spot, f.Tutorial);
                type.GetField("_targetProvider", flags).SetValue(spot, provider);
                type.GetField("_shadow", flags).SetValue(spot, shadow);
                type.GetField("_isAvailable", flags).SetValue(spot, true);
                type.GetField("_currentTarget", flags).SetValue(spot, new NearbyFishTarget());
                Check(spot.CanInteractShadow && provider.IsCurrentFishAllowed(), "網の候補となる接近状態");
                return spot;
            }

            var specialSpot = CreateSpot(1f, specialFish, true);
            var normalSpot = CreateSpot(2f, normalFish, false);
            using var presenter = new _Project.Scripts.Fishing.FishScoopPresenter(player, null, null, f.Tutorial, f.Clock, f.Coordinator, assets);
            var presenterType = presenter.GetType();
            var spots = presenterType.GetField("_spots", flags);
            var find = presenterType.GetMethod("FindNearest", flags);
            spots.SetValue(presenter, new[] { specialSpot, normalSpot });
            Check(ReferenceEquals(find.Invoke(presenter, null), normalSpot), "専用の大型魚を通常魚より優先して網ですくおうとする");
            spots.SetValue(presenter, new[] { specialSpot });
            Check(find.Invoke(presenter, null) == null, "専用魚だけなのに網すくい候補を表示する");
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>新規開始で進行・週初め・経済・一時効果を消し音量と会話履歴を保つ</summary>
    private static void RunNewGameReset()
    {
        using var fixture = new Fixture();
        fixture.Inventory.Add(ConsumableEffects.PotionId);
        fixture.Inventory.Add(ConsumableEffects.TorchId);
        fixture.Quota.StartQuota(fixture.Quotas[1]);
        Check(fixture.Quota.TryRestoreProgress(fixture.Quotas[1], 1), "週初め確認用のノルマを設定できない");
        fixture.Coordinator.UpdateQuotaState(1, 500000f, true);
        Check(fixture.Coordinator.CaptureWeekStart(), "新規開始前の週初め保存点を作れない");
        Check(!fixture.Effects.TryUse(ConsumableEffects.PotionId, () => false)
            && !fixture.Effects.Cloaked && fixture.Inventory.GetCount(ConsumableEffects.PotionId) == 1,
            "保存失敗で薬の個数か効果が変わった");
        Check(fixture.Effects.TryUse(ConsumableEffects.PotionId, fixture.Coordinator.SaveManual)
            && fixture.Effects.TryUse(ConsumableEffects.TorchId, fixture.Coordinator.SaveManual), "試験用の消耗品効果を開始できない");
        using (var resumed = new Fixture(fixture.SavePath, false))
            Check(resumed.Effects.Cloaked && resumed.Effects.TorchLit
                && resumed.Inventory.GetCount(ConsumableEffects.PotionId) == 0
                && resumed.Inventory.GetCount(ConsumableEffects.TorchId) == 0, "使用直後の再開で消費と効果が一致しない");
        Check(fixture.Effects.Cloaked && fixture.Effects.TorchLit, "新規開始前の効果状態が有効にならない");
        Check(fixture.Coordinator.SaveManual() && fixture.Coordinator.BeginNewGame(), "新規開始の状態リセットに失敗した");

        var data = fixture.Save.LoadSaveData();
        Check(!fixture.Coordinator.HasPlayableSave && !fixture.Coordinator.HasWeekStartCheckpoint
            && !data.hasGameplay && !data.hasWeekStart && fixture.Quota.CurrentQuota == null,
            "新規開始で古い進行または週初めが残った");
        Check(!fixture.Effects.Cloaked && !fixture.Effects.TorchLit
            && fixture.Inventory.Balance == 100 && fixture.Inventory.GetCount(1001) == 0,
            "新規開始で消耗品効果・所持品・残高が初期化されない");
        Check(Mathf.Approximately(data.audioSettings.masterVolume, .4f)
            && data.shownDialogueIds.Contains("save-cycle-history"), "新規開始で音量または会話履歴を失った");
    }

    /// <summary>テスト条件に合わせた有効な経済状態をメモリ上へ適用する</summary>
    /// <param name="fixture">操作する一時ゲーム状態</param>
    /// <param name="balance">所持金</param>
    /// <param name="fishCount">魚ID 1001の数</param>
    /// <param name="upgradeLevel">強化ID 1の段階</param>
    private static void RestoreEconomy(Fixture fixture, int balance, int fishCount, int upgradeLevel)
    {
        var economy = new EconomySnapshotData { balance = balance };
        if (fishCount > 0) economy.ownedItems.Add(new OwnedItemData { itemId = 1001, count = fishCount });
        if (upgradeLevel > 0) economy.upgradeLevels.Add(new UpgradeLevelData { upgradeId = 1, level = upgradeLevel });
        Check(fixture.Inventory.TryRestorePersistentData(economy, out string error), "経済状態を試験値へ変更できない: " + error);
    }

    /// <summary>試験状態へチュートリアル段階を通知なしで適用する</summary>
    /// <param name="fixture">操作する一時ゲーム状態</param>
    /// <param name="step">設定するチュートリアル段階</param>
    private static void SetTutorialStep(Fixture fixture, TutorialStep step)
    {
        var state = fixture.Tutorial.CapturePersistentData();
        state.step = (int)step;
        Check(fixture.Tutorial.TryRestorePersistentData(state, false, out string error),
            "チュートリアル段階を試験値へ変更できない: " + error);
    }

    /// <summary>成立しなかった保存契約を検証失敗として通知する</summary>
    /// <param name="condition">成立すべき条件</param>
    /// <param name="message">失敗時の説明</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>プレイヤーの保存先と分離したサービス、ノルマ、表示を作成して破棄する</summary>
    private sealed class Fixture : IDisposable
    {
        public readonly string SavePath;
        public readonly SaveService Save;
        public readonly GameProgress Progress = new();
        public readonly ClockController Clock = new();
        public readonly TutorialController Tutorial;
        public readonly DayStartController DayStart;
        public readonly Inventory Inventory;
        public readonly WeeklyRuleService Rules;
        private readonly global::Input.MenuInputService _menus = new();
        private readonly FishLampService _lamps;
        public FishLampService Lamps => _lamps;
        public readonly ConsumableEffects Effects;
        public readonly QuotaService Quota = new();
        public readonly QuotaData[] Quotas;
        public readonly GameSaveCoordinator Coordinator;
        public QuotaPresenter Presenter { get; private set; }
        public ExchangePoint.ExchangePointService Exchange { get; private set; }
        public readonly System.Collections.Generic.List<QuotaResult> Results = new();
        private IDisposable _resultSubscription;
        private QuotaView _view;
        private bool _ownsSavePath;
        /// <summary>復元時に新しい中央告知を待っているか</summary>
        public bool IsAnnouncementPending => _view != null && (bool)typeof(QuotaView).GetField(
            "_awaitingConfirmation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .GetValue(_view);

        /// <summary>既存一時セーブを作るか読み、ゲームサービスを初期化する</summary>
        /// <param name="savePath">再起動復元で共有する一時ファイル、未指定なら新規</param>
        /// <param name="ownsSavePath">trueなら終了時に試験ファイルを削除する</param>
        /// <param name="withPresenter">週末UIと進行の統合検証を有効にする</param>
        public Fixture(string savePath = null, bool ownsSavePath = true, bool withPresenter = false)
        {
            _ownsSavePath = ownsSavePath;
            SavePath = savePath ?? System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(Application.dataPath), "Temp", "GameSaveCycleChecks",
                Guid.NewGuid().ToString("N") + ".json");
            Save = new SaveService(SavePath);
            if (savePath == null)
            {
                var seed = new GameData { hasEconomy = true, balance = 9000,
                    audioSettings = new AudioSettingsData { masterVolume = .4f } };
                seed.ownedItems.Add(new OwnedItemData { itemId = 1001, count = 2 });
                seed.upgradeLevels.Add(new UpgradeLevelData { upgradeId = 1, level = 1 });
                seed.shownDialogueIds.Add("save-cycle-history");
                Check(Save.WriteSaveData(seed), "一時セーブを作れない");
            }

            Tutorial = new TutorialController(Progress, Clock);
            DayStart = new DayStartController(Progress, Clock);
            DayStart.Initialize();
            var assets = EconomyChecks.Assets;
            Inventory = new Inventory(Save, assets);
            const string path = "Assets/_Project/Scripts/Rule/Rule_";
            Rules = new WeeklyRuleService(new[]
            {
                AssetDatabase.LoadAssetAtPath<RuleData>(path + "CatchLimit.asset"),
                AssetDatabase.LoadAssetAtPath<RuleData>(path + "MustCatchFish.asset"),
                AssetDatabase.LoadAssetAtPath<RuleData>(path + "CatchExactCount.asset")
            }, Progress, _menus, Clock, assets, Inventory);
            _lamps = new FishLampService(Progress, Inventory, assets.Items, Rules, assets);
            Effects = new ConsumableEffects(Progress, Inventory);
            Quotas = new[]
            {
                CreateQuota(3, QuotaData.QuotaType.Tutorial),
                CreateQuota(2, QuotaData.QuotaType.CatchFish),
                CreateQuota(100000, QuotaData.QuotaType.EarnMoney),
                CreateQuota(100, QuotaData.QuotaType.CatchFish),
                CreateQuota(1, QuotaData.QuotaType.CatchSpecialFish)
            };
            Coordinator = new GameSaveCoordinator(Save, Progress, Tutorial, DayStart,
                Inventory, Effects, Quota, Quotas, Rules, _lamps);
            Coordinator.Initialize();

            if (withPresenter)
            {
                _view = Object.Instantiate(AssetDatabase.LoadAssetAtPath<QuotaView>(
                    "Assets/_Project/Prefab/Canvas/QuotaCanvas.prefab"));
                typeof(QuotaView).GetMethod("Awake", System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.NonPublic).Invoke(_view, null);
                var catalog = AssetDatabase.LoadAssetAtPath<_Project.Scripts.Data.Item.ItemCatalog>(
                    "Assets/_Project/SO/Item/ItemCatalog.asset");
                Exchange = new ExchangePoint.ExchangePointService(Inventory, catalog, rules: Rules, save: Coordinator);
                Presenter = new QuotaPresenter(Tutorial, _view, Quota, Quotas, Progress,
                    Exchange, Coordinator, Rules);
                _resultSubscription = Presenter.Results.Subscribe(result => Results.Add(result));
            }
        }

        /// <summary>テスト用の魚・金額・強化ノルマを一時ScriptableObjectで作る</summary>
        /// <param name="amount">達成に必要な数値</param>
        /// <param name="type">テストするノルマの種類</param>
        /// <returns>保存しない検証用定義</returns>
        private static QuotaData CreateQuota(int amount, QuotaData.QuotaType type)
        {
            var data = ScriptableObject.CreateInstance<QuotaData>();
            var serialized = new SerializedObject(data);
            serialized.FindProperty("_quotaAmount").intValue = amount;
            serialized.FindProperty("_type").enumValueIndex = (int)type;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return data;
        }

        /// <summary>経済スナップショットをテストデータへ差し替える</summary>
        /// <param name="balance">所持金</param>
        /// <param name="fishCount">魚ID 1001の数</param>
        /// <param name="upgradeLevel">強化ID 1の段階</param>
        public void RestoreEconomy(int balance, int fishCount, int upgradeLevel)
        {
            GameSaveCycleChecks.RestoreEconomy(this, balance, fishCount, upgradeLevel);
        }

        /// <summary>チュートリアル段階を試験条件へ変更する</summary>
        /// <param name="step">設定する段階</param>
        public void SetTutorialStep(TutorialStep step)
        {
            GameSaveCycleChecks.SetTutorialStep(this, step);
        }

        /// <summary>週表示、購読、一時ScriptableObjectと所有ファイルを片付ける</summary>
        public void Dispose()
        {
            Presenter?.Dispose();
            _resultSubscription?.Dispose();
            Coordinator.Dispose();
            _lamps.Dispose();
            Rules.Dispose();
            _menus.Dispose();
            DayStart.Dispose();
            Tutorial.Dispose();
            Progress.Dispose();
            if (_view != null) Object.DestroyImmediate(_view.gameObject);
            foreach (var data in Quotas) Object.DestroyImmediate(data);
            if (_ownsSavePath && File.Exists(SavePath)) File.Delete(SavePath);
            if (_ownsSavePath)
                foreach (var temporary in Directory.GetFiles(System.IO.Path.GetDirectoryName(SavePath),
                    System.IO.Path.GetFileName(SavePath) + "*.tmp")) File.Delete(temporary);
        }
    }
}
