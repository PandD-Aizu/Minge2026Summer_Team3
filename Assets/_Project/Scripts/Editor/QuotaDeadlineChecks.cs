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
    /// <summary>初回遭遇前の未発行と、必要数まで夜釣りを続けられることを検証する</summary>
    /// <returns>提示の重複・進捗初期化・早期帰還がない場合の結果</returns>
    /// <example>修正前後にRunTutorialQuotaを実行する</example>
    public static string RunTutorialQuota()
    {
        using var fixture = new Fixture(3);
        fixture.StartNightDeparture();
        Check(fixture.Presenter.CurrentQuota.Value == null, "遭遇前の出発時にノルマを提示した");
        fixture.ReportFirstNightEncounter();
        Check(fixture.Presenter.CurrentQuota.Value != null && fixture.Service.Progress == 0,
            "遭遇の報告後にノルマを発行しない");
        double deadline = fixture.Presenter.DeadlineSeconds;
        fixture.Tutorial.NotifyEnteredFishingStage();
        for (int count = 1; count <= 3; count++)
        {
            Check(fixture.Tutorial.CanStartFishing, "必要数を釣る前に釣りが禁止された");
            fixture.Progress.RecordFishCaught(1001);
            fixture.Tutorial.NotifyFishCaught();
            Check(fixture.Service.Progress == count && fixture.Presenter.DeadlineSeconds == deadline,
                "夜釣りの途中で進捗または期限をリセットした");
            Check(fixture.Tutorial.CurrentStep == (count < 3
                    ? TutorialStep.CatchNightFish : TutorialStep.ReturnFromNightFishing),
                "夜釣りの帰還段階とノルマの必要数が一致しない");
        }

        return "PASS: 遭遇前のノルマなし、報告後に発行、1・2匹後も釣り継続、3匹で帰還、進捗と期限の保持";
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

        /// <summary>ノルマを発行せずに初回夜へ出発する</summary>
        /// <example>遭遇報告前に画面へノルマが出ないことを確認する</example>
        public void StartNightDeparture()
        {
            _tutorial.NotifyRadioInteracted();
            _tutorial.NotifyFishCaught();
            _tutorial.NotifyReturnedToCollection();
            _tutorial.NotifyRadioInteracted();
            _tutorial.NotifyExchangeCompleted();
            _tutorial.NotifyRadioInteracted();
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
