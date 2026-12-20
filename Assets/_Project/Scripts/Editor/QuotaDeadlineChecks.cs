using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using Controller;
using Quota;
using R3;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>独立した進行データでノルマの朝の期限と重複判定を検証する</summary>
public static class QuotaDeadlineChecks
{
    /// <summary>初回昼の一匹制限と、夜ノルマの先行告知・継続釣り・手動帰還を検証する</summary>
    /// <returns>昼の制限、告知、進捗、期限、帰還が新仕様を満たす場合の結果</returns>
    /// <example>修正前後にRunTutorialQuotaを実行する</example>
    public static string RunTutorialQuota()
    {
        VerifyFirstDayLimit();

        using var fixture = new Fixture(3);
        fixture.StartNightDeparture();
        Check(fixture.Presenter.CurrentQuota.Value != null && fixture.Service.Progress == 0,
            "最初のキャスト前に夜ノルマを発行しない");
        Check(fixture.IsAnnouncementPending, "初回夜ノルマの中央告知を開始しない");
        double deadline = fixture.Presenter.DeadlineSeconds;

        fixture.DismissAnnouncement();
        fixture.ReportFirstNightEncounter();
        Check(!fixture.IsAnnouncementPending,
            "遭遇後の帰還・再出発で中央ノルマ告知を重複表示した");
        Check(fixture.Presenter.DeadlineSeconds == deadline && fixture.Service.Progress == 0,
            "遭遇後の報告でノルマの期限または進捗が変わった");

        fixture.Tutorial.NotifyEnteredFishingStage();
        for (int count = 1; count <= 5; count++)
        {
            Check(fixture.Tutorial.CanStartFishing, "必要数を釣る前に釣りが禁止された");
            fixture.Progress.RecordFishCaught(1001);
            fixture.Tutorial.NotifyFishCaught();
            Check(fixture.Service.Progress == Math.Min(count, 3)
                && fixture.Presenter.DeadlineSeconds == deadline,
                "夜の追加釣果でノルマ進捗または期限が不正に変わった");
            Check(fixture.Tutorial.CurrentStep == TutorialStep.CatchNightFish,
                "ノルマ達成だけで夜釣りから強制帰還した");
        }

        Check(!fixture.Progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted),
            "ノルマ達成だけで夜釣り完了フラグを立てた");
        Check(fixture.Tutorial.NotifyReturnedToCollection()
            && fixture.Tutorial.CurrentStep == TutorialStep.TalkToRadioAfterNightFishing,
            "達成後に自分で帰還しても次のラジオ案内へ進まない");
        Check(fixture.Progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted),
            "達成後の手動帰還を完了状態として記録しない");
        Check(fixture.Tutorial.NotifyRadioInteracted()
            && fixture.Tutorial.IsCompleted
            && fixture.Progress.CurrentDay.CurrentValue == 1
            && fixture.Progress.CurrentWeek.CurrentValue == 1
            && fixture.Progress.GameHours.CurrentValue == 7,
            "帰還後の案内から本編1週目へ進めない");
        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value?.QuotaAmount == 2,
            "初回夜の達成確認後に本編ノルマへ進めない");

        using var earlyReturn = new Fixture(3);
        earlyReturn.StartNightDeparture();
        double earlyReturnDeadline = earlyReturn.Presenter.DeadlineSeconds;
        earlyReturn.DismissAnnouncement();
        earlyReturn.ReportFirstNightEncounter();
        earlyReturn.Tutorial.NotifyEnteredFishingStage();
        earlyReturn.Progress.RecordFishCaught(1001);
        earlyReturn.Tutorial.NotifyFishCaught();
        float beforeEarlyReturn = earlyReturn.Progress.GameSeconds.CurrentValue;
        Check(!earlyReturn.Tutorial.NotifyReturnedToCollection()
            && earlyReturn.Tutorial.CurrentStep == TutorialStep.CatchNightFish
            && earlyReturn.Progress.GameSeconds.CurrentValue == beforeEarlyReturn,
            "ノルマ未達の帰還で時計・案内を先へ進めた");
        earlyReturn.Tutorial.NotifyEnteredFishingStage();
        Check(earlyReturn.Tutorial.CanStartFishing && earlyReturn.Service.Progress == 1
            && earlyReturn.Presenter.DeadlineSeconds == earlyReturnDeadline,
            "未達帰還後の再入場で夜釣りの進捗または期限を失った");

        return "PASS: 初回昼1匹制限、初回夜の先行告知、遭遇後の期限・進捗保持、5匹まで継続、達成後の手動帰還、未達帰還";
    }

    /// <summary>初回昼の一匹目で帰還案内へ進み、二匹目を拒否することを検証する</summary>
    /// <example>RunTutorialQuotaの冒頭で実行する</example>
    private static void VerifyFirstDayLimit()
    {
        using var fixture = new Fixture(3);
        fixture.Tutorial.NotifyRadioInteracted();
        Check(fixture.Tutorial.CanStartFishing, "初回昼の釣りを開始できない");
        fixture.Progress.RecordFishCaught(1001);
        Check(fixture.Tutorial.NotifyFishCaught()
            && fixture.Tutorial.CurrentStep == TutorialStep.ReturnToCollectionAtNight,
            "初回昼の一匹目で帰還案内へ進まない");
        Check(!fixture.Tutorial.CanStartFishing && !fixture.Tutorial.NotifyFishCaught(),
            "初回昼の二匹目を釣れてしまう");
    }

    /// <summary>翌朝と週末の境界、達成と未達、未発行と破棄後を検証する</summary>
    /// <returns>すべての条件を満たした場合の結果文字列</returns>
    /// <example>Tools/Quota/Validate Morning Deadlineから実行する</example>
    [MenuItem("Tools/Quota/Validate Morning Deadline")]
    public static string Run()
    {
        using (var fixture = new Fixture())
        {
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeByHours(24);
            Check(fixture.Service.Progress == 0 && fixture.Logs.Count == 0, "未発行のノルマを進行または判定した");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartNightQuota();
            fixture.Progress.AdvanceGameTimeHours(0);
            fixture.Progress.AdvanceGameTimeHours(4);
            fixture.Progress.AdvanceGameTimeSeconds(3 * 3600 - 1);
            Check(fixture.Logs.Count == 0, "翌朝7時より前に判定した");
            Check(fixture.Results.Count == 0, "期限前に結果UIを通知した");
            fixture.Progress.AdvanceGameTimeSeconds(1);
            Check(fixture.Logs.Count == 1 && fixture.Logs[0].Contains("GameOver"), "未達の翌朝にGameOver判定がない");
            Check(fixture.Results.Count == 1 && !fixture.Results[0].Succeeded,
                "未達結果を一度だけUIへ通知できない");
            Check(!fixture.Results[0].IsFinalWeek, "練習ノルマの失敗を最終週として扱った");
            fixture.Progress.AdvanceGameTimeByHours(48);
            Check(fixture.Logs.Count == 1, "判定を繰り返した");
            Check(fixture.Results.Count == 1, "同じ期限の結果UIを繰り返し通知した");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartNightQuota();
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeHours(7);
            Check(fixture.Logs.Count == 1 && fixture.Logs[0].Contains("継続可能"), "目標数ちょうどで達成にならない");
            Check(fixture.Service.Progress == 1, "判定後に進捗をリセットした");
            Check(fixture.Results.Count == 1 && fixture.Results[0].Succeeded
                && fixture.Results[0].Current == 1 && fixture.Results[0].Target == 1,
                "達成結果に期限時点の数量を保持できない");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartNightQuota();
            Check(fixture.Presenter.TryBeginFishing(), "期限前の釣りを開始できない");
            fixture.ReachDeadline();
            Check(fixture.Results.Count == 0 && !fixture.Presenter.TryBeginFishing(),
                "進行中の釣りを待たずに判定したか、新しい釣りを許可した");
            fixture.Progress.RecordFishCaught(1);
            fixture.Presenter.EndFishing();
            fixture.Presenter.EndFishing();
            Check(fixture.Results.Count == 1 && fixture.Results[0].Succeeded,
                "最後の釣果を含めて一度だけ判定できない");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartMainQuota();
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeByHours(6 * 24 + 17);
            Check(fixture.Progress.CurrentWeek.CurrentValue == 2 && fixture.Service.Progress == 1
                && fixture.Logs.Count == 0, "8日目0時に進捗が消えたか期限前に判定した");
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeByHours(7);
            Check(fixture.Logs.Count == 1 && fixture.Logs[0].Contains("継続可能")
                && fixture.Service.Progress == 3, "週の期限朝に超過達成を判定できない");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartMainQuota();
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeByHours(8 * 24);
            Check(fixture.Logs.Count == 1 && fixture.Logs[0].Contains("GameOver"), "朝を飛び越す時間更新で週の未達判定がない");
            fixture.Progress.RecordFishCaught(1);
            Check(fixture.Service.Progress == 1, "期限後の釣果で判定済みの進捗が変わった");
        }

        using (var fixture = new Fixture())
        {
            fixture.StartNightQuota();
            fixture.Presenter.Dispose();
            fixture.Progress.RecordFishCaught(1);
            fixture.Progress.AdvanceGameTimeByHours(48);
            Check(fixture.Logs.Count == 0 && fixture.Service.Progress == 0, "破棄後も時計か釣果を購読している");
        }

        return "PASS: 未発行、翌朝7時の前後、達成・未達・超過達成、週変更時の進捗保持、朝をまたぐ時間更新、一度だけの判定、期限後の釣果、購読解除";
    }

    /// <summary>条件を満たさない場合に検証を失敗させる</summary>
    /// <param name="condition">成立すべき条件</param>
    /// <param name="message">失敗時の説明</param>
    /// <example>Check(logs.Count == 1, "判定回数が異なる")</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>4週分の切り替えと、釣果・売上・指定魚の条件を独立した所持品で検証する</summary>
    /// <returns>すべての条件を満たした場合の結果文字列</returns>
    /// <example>Tools/Quota/Validate Weekly Quotasから実行する</example>
    [MenuItem("Tools/Quota/Validate Weekly Quotas")]
    public static string RunWeekly()
    {
        using var fixture = new Fixture();
        fixture.StartMainQuota();
        var fish = (_Project.Scripts.Data.Fish.FishDefinition)fixture.Exchange.Catalog.FindById(1001);
        var target = (_Project.Scripts.Data.Fish.FishDefinition)fixture.Exchange.Catalog.FindById(1002);
        fixture.Inventory.Add(fish.ItemId, 1002);
        Check(fixture.Exchange.TrySell(fish, 1, out _) && fixture.Service.Progress == 0,
            "1週目の匹数目標に売上を加算した");
        fixture.Progress.RecordFishCaught(1);
        fixture.Progress.RecordFishCaught(1);
        fixture.Progress.AdvanceGameTimeSeconds((float)(fixture.Presenter.DeadlineSeconds
            - fixture.Progress.GameSeconds.CurrentValue));
        Check(fixture.Service.Progress == 2 && fixture.Results.Count == 1 && fixture.Results[0].Succeeded,
            "1週目の結果確認前に進捗を消した");
        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.EarnMoney
            && fixture.Service.Progress == 0, "2週目の金額ノルマに切り替わらない");
        fixture.Progress.RecordFishCaught(1);
        Check(fixture.Service.Progress == 0, "金額ノルマに魚の匹数を加算した");

        // 発行前の売上を除外し、その週の売上は購入しても減らさない
        Check(fixture.Exchange.TrySell(fish, 500, out _) && fixture.Service.Progress == 50000,
            "2週目に売上金額が加算されないか、前週の売上を持ち越した");
        Check(fixture.Exchange.TryBuy(fixture.Exchange.Catalog.FindById(2000), 1, out _)
            && fixture.Service.Progress == 50000, "購入で売上ノルマの進捗が減った");
        Check(!fixture.Exchange.TrySell(fish, 10000, out _) && fixture.Service.Progress == 50000,
            "失敗した売却で金額を加算した");
        Check(fixture.Exchange.TrySell(fish, 500, out _) && fixture.Service.Progress == 100000,
            "2週目の10万円を達成できない");
        fixture.ReachDeadline();
        Check(fixture.Results.Count == 2 && fixture.Results[1].Succeeded, "2週目の期限判定に失敗した");
        Check(fixture.Exchange.TrySell(fish, 1, out _) && fixture.Service.Progress == 100000,
            "結果確認中の売上で確定済みの進捗が変わった");
        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.CatchFish
            && fixture.Presenter.CurrentQuota.Value.QuotaAmount == 100 && fixture.Service.Progress == 0,
            "3週目の魚100匹に切り替わらない");
        for (int i = 0; i < 100; i++) fixture.Progress.RecordFishCaught(fish.ItemId);
        fixture.ReachDeadline();
        Check(fixture.Results.Count == 3 && fixture.Results[2].Succeeded, "3週目の魚100匹を達成できない");

        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.CatchSpecialFish
            && fixture.Service.Progress == 0, "4週目の指定魚に切り替わらない");
        fixture.Progress.RecordFishCaught(fish.ItemId);
        Check(fixture.Service.Progress == 0, "未設定の指定魚を別の魚で達成させた");
        var serialized = new SerializedObject(fixture.Presenter.CurrentQuota.Value);
        serialized.FindProperty("_fishDefinition").objectReferenceValue = target;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        fixture.Progress.RecordFishCaught(fish.ItemId);
        Check(fixture.Service.Progress == 0, "指定とは異なる魚を加算した");
        fixture.Progress.RecordFishCaught(target.ItemId);
        fixture.ReachDeadline();
        Check(fixture.Results.Count == 4 && fixture.Results[3].Succeeded, "指定された魚を釣っても達成できない");

        // 最後の成功だけを結末にし、確認の重複で次の週を発行しない
        Check(fixture.Results[3].IsFinalWeek, "4週目の結果をエンディングとして識別できない");
        for (int i = 0; i < 3; i++)
            Check(!fixture.Results[i].IsFinalWeek, "途中週の結果を最終週として扱った");

        // 設定のない5週目へ進んだときは前のノルマを残さない
        fixture.Presenter.AcknowledgeResult();
        Check(fixture.Presenter.CurrentQuota.Value == null, "未設定週に前週のノルマが残った");
        fixture.Presenter.AcknowledgeResult();
        fixture.Progress.AdvanceGameTimeByHours(7 * 24);
        Check(fixture.Presenter.CurrentQuota.Value == null && fixture.Results.Count == 4,
            "契約終了後の確認または時間更新でノルマが再開した");

        // 同じ最終週でも未達成なら、成功の結末へ進めず失敗状態を保持する
        using (var failed = new Fixture())
        {
            failed.StartMainQuota();
            for (int week = 1; week < 4; week++)
            {
                var quota = failed.Presenter.CurrentQuota.Value;
                if (quota.Type == QuotaData.QuotaType.EarnMoney)
                    failed.Service.RecordMoneyEarned(quota.QuotaAmount);
                else
                    for (int i = 0; i < quota.QuotaAmount; i++) failed.Progress.RecordFishCaught(fish.ItemId);

                failed.ReachDeadline();
                failed.Presenter.AcknowledgeResult();
            }

            failed.ReachDeadline();
            Check(failed.Results.Count == 4 && failed.Results[3].IsFinalWeek && !failed.Results[3].Succeeded,
                "4週目の未達成を成功または途中週として扱った");
            failed.Presenter.AcknowledgeResult();
            Check(failed.Presenter.CurrentQuota.Value != null, "最終週の失敗で契約終了としてノルマを消した");
        }

        // 金額目標の途中でPresenterを破棄しても、以後の売上で進捗を変えない
        using (var disposed = new Fixture())
        {
            disposed.StartMainQuota();
            disposed.Progress.RecordFishCaught(fish.ItemId);
            disposed.Progress.RecordFishCaught(fish.ItemId);
            disposed.ReachDeadline();
            disposed.Presenter.AcknowledgeResult();
            disposed.Presenter.Dispose();
            disposed.Inventory.Add(fish.ItemId);
            Check(disposed.Exchange.TrySell(fish, 1, out _) && disposed.Service.Progress == 0,
                "破棄後も売上を購読している");
        }
        return "PASS: 1〜4週の切り替え、10万円の売上、購入・失敗・期限後の除外、魚100匹、指定魚の未設定・不一致・一致、最終週の識別と終了後の重複防止、購読解除";
    }

    /// <summary>実際の表示Prefabと一時的なノルマ設定を使う検証環境</summary>
    private sealed class Fixture : IDisposable
    {
        public readonly GameProgress Progress = new();
        public readonly QuotaService Service = new();
        public readonly InventoryData.Inventory Inventory = new();
        public readonly ExchangePoint.ExchangePointService Exchange;
        public readonly List<string> Logs = new();
        public readonly List<QuotaResult> Results = new();
        public readonly QuotaPresenter Presenter;
        private readonly TutorialController _tutorial;
        public TutorialController Tutorial => _tutorial;
        private readonly QuotaView _view;
        private readonly QuotaData[] _data;
        private readonly IDisposable _resultSubscription;
        /// <summary>中央告知を閉じるための新しいJ入力を待っているか</summary>
        public bool IsAnnouncementPending => (bool)typeof(QuotaView).GetField("_awaitingConfirmation",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(_view);

        /// <summary>保存済みデータを変更せず、検証用Presenterを初期化する</summary>
        /// <example>using var fixture = new Fixture()</example>
        public Fixture(int tutorialAmount = 1)
        {
            _tutorial = new TutorialController(Progress, new ClockController());
            _view = Object.Instantiate(AssetDatabase.LoadAssetAtPath<QuotaView>("Assets/_Project/Prefab/Canvas/QuotaCanvas.prefab"));
            // Edit Modeでも、Presentより先に表示参照を初期化する
            typeof(QuotaView).GetMethod("Awake", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).Invoke(_view, null);
            _data = new[] { CreateQuota(tutorialAmount), CreateQuota(2), CreateQuota(100000, QuotaData.QuotaType.EarnMoney),
                CreateQuota(100, QuotaData.QuotaType.CatchFish), CreateQuota(1, QuotaData.QuotaType.CatchSpecialFish) };
            Exchange = new ExchangePoint.ExchangePointService(Inventory,
                AssetDatabase.LoadAssetAtPath<_Project.Scripts.Data.Item.ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset"));
            Presenter = new QuotaPresenter(_tutorial, _view, Service, _data, Progress, Exchange);
            _resultSubscription = Presenter.Results.Subscribe(result => Results.Add(result));
            Application.logMessageReceived += CaptureLog;
            Presenter.Initialize();
        }

        /// <summary>公開APIで最初の夜のノルマ発行まで進める</summary>
        /// <example>翌朝判定の検証前に呼ぶ</example>
        public void StartNightQuota()
        {
            StartNightDeparture();
            ReportFirstNightEncounter();
        }

        /// <summary>初回夜ノルマが先に発行される出発段階まで進める</summary>
        /// <example>遭遇より前の告知と期限を確認する</example>
        public void StartNightDeparture()
        {
            _tutorial.NotifyRadioInteracted();
            _tutorial.NotifyFishCaught();
            _tutorial.NotifyReturnedToCollection();
            _tutorial.NotifyRadioInteracted();
            _tutorial.NotifyExchangeCompleted();
            _tutorial.NotifyRadioInteracted();
        }

        /// <summary>検証用ノルマ告知を閉じ、続く遷移の重複発表を確認できるようにする</summary>
        /// <example>初回の中央告知を確認した直後に一度だけ呼ぶ</example>
        public void DismissAnnouncement()
        {
            typeof(QuotaView).GetMethod("ShowCompact", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).Invoke(_view, null);
        }

        /// <summary>初回遭遇から集荷所への報告を経て再出発できる段階へ進める</summary>
        /// <example>練習ノルマを検証するときにStartNightDeparture後に呼ぶ</example>
        public void ReportFirstNightEncounter()
        {
            _tutorial.NotifyEnteredFishingStage();
            _tutorial.NotifyFirstNightEncounter();
            _tutorial.NotifyReturnedToCollection();
            _tutorial.NotifyRadioInteracted();
        }

        /// <summary>練習ノルマを達成して本編1週目のノルマ発行まで進める</summary>
        /// <example>週の境界の検証前に呼ぶ</example>
        public void StartMainQuota()
        {
            StartNightQuota();
            _tutorial.NotifyEnteredFishingStage();
            Progress.RecordFishCaught(1);
            _tutorial.NotifyFishCaught();
            _tutorial.NotifyReturnedToCollection();
            _tutorial.NotifyRadioInteracted();
            Check(Logs.Count == 1 && Logs[0].Contains("継続可能") && Service.Progress == 1,
                "結果を確認する前に練習ノルマの進捗がリセットされた");
            Presenter.AcknowledgeResult();
            Check(Service.Progress == 0 && Presenter.CurrentQuota.Value == _data[1],
                "結果の確認後に本編1週目のノルマへ進めない");
            Logs.Clear();
            Results.Clear();
        }

        /// <summary>現在のノルマの期限ちょうどまで独立したゲーム時間を進める</summary>
        /// <example>進捗を追加した後にReachDeadline()を呼ぶ</example>
        public void ReachDeadline()
        {
            Progress.AdvanceGameTimeSeconds((float)(Presenter.DeadlineSeconds - Progress.GameSeconds.CurrentValue));
        }

        /// <summary>目標数を設定した一時的なSOを作成する</summary>
        /// <param name="amount">検証用の目標数</param>
        /// <param name="type">匹数・金額・指定魚などの条件</param>
        /// <returns>ディスクへ保存しないノルマ設定</returns>
        /// <example>CreateQuota(2)で魚2匹を目標にする</example>
        private static QuotaData CreateQuota(int amount, QuotaData.QuotaType type = QuotaData.QuotaType.Tutorial)
        {
            var data = ScriptableObject.CreateInstance<QuotaData>();
            var serialized = new SerializedObject(data);
            serialized.FindProperty("_quotaAmount").intValue = amount;
            serialized.FindProperty("_type").enumValueIndex = (int)type;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return data;
        }

        /// <summary>この検証中のノルマ判定ログを収集する</summary>
        /// <param name="message">ログ本文</param>
        /// <param name="stackTrace">呼び出し履歴</param>
        /// <param name="type">ログ種別</param>
        /// <example>Application.logMessageReceivedから呼ばれる</example>
        private void CaptureLog(string message, string stackTrace, LogType type)
        {
            if (message.StartsWith("[Quota]", StringComparison.Ordinal)) Logs.Add(message);
        }

        /// <summary>購読と一時オブジェクトを解放し、シーンとアセットを保存しない</summary>
        /// <example>usingブロック終了時に呼ばれる</example>
        public void Dispose()
        {
            Presenter.Dispose();
            _resultSubscription.Dispose();
            Application.logMessageReceived -= CaptureLog;
            _tutorial.Dispose();
            Progress.Dispose();
            Object.DestroyImmediate(_view.gameObject);
            foreach (QuotaData data in _data) Object.DestroyImmediate(data);
        }
    }
}
