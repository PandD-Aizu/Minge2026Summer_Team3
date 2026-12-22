using System;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

/// <summary>時計の停止所有権、チュートリアル段階、実フレームの進行を検証する</summary>
public static class ClockControllerChecks
{
    public static string PlayResult { get; private set; } = "未実行";

    /// <summary>描画や実セーブを使わず、停止の重複と段階変更と明示的な時間更新を検証する</summary>
    /// <returns>全条件を満たした場合の結果文字列</returns>
    /// <example>Tools/Clock/Validate Clock Controllerから実行する</example>
    [MenuItem("Tools/Clock/Validate Clock Controller")]
    public static string Run()
    {
        ValidateOwnership();
        ValidateTutorial();
        ValidateMorningRadio();
        return "PASS: 停止の所有権、毎朝のラジオ待ち、会話後の進行、初回遭遇と同夜の再出発、釣果後の進行、朝と本編開始の境界、重複通知、破棄時解除";
    }

    /// <summary>停止の解除順序と二重Disposeが他の所有者に影響しないことを検証する</summary>
    /// <example>Runから呼ぶ</example>
    private static void ValidateOwnership()
    {
        var clock = new ClockController();
        float originalTimeScale = Time.timeScale;
        Check(!clock.IsPaused, "初期状態で時計が停止している");

        // 設定画面の寿命だけ時計を止め、破棄時に解除する
        using (new Presentation.OptionUIPresenter(null, null, null, clock))
            Check(clock.IsPaused, "設定画面で時計が進む");
        Check(!clock.IsPaused, "設定画面の終了後も時計が停止している");

        // 先に得た停止を複数回解除しても、後の停止は維持する
        using IDisposable first = clock.Pause();
        using IDisposable second = clock.Pause();
        Check(clock.IsPaused && Time.timeScale == originalTimeScale, "時計停止がtimeScaleを変更した");
        first.Dispose();
        first.Dispose();
        Check(clock.IsPaused, "二重解除で他の停止要求が消えた");
        second.Dispose();
        Check(!clock.IsPaused, "全要求の解除後も停止している");

        // 別の解除順序と、解除済みの権利が新しい停止を消さないことを確認する
        using IDisposable third = clock.Pause();
        second.Dispose();
        Check(clock.IsPaused, "古い権利が新しい停止を解除した");
        using (clock.Pause()) { }
        Check(clock.IsPaused, "後に得た停止の解除で先の停止が消えた");
        third.Dispose();
        Check(!clock.IsPaused, "再停止から復帰できない");

        // 停止するのは自動進行だけで、イベントによる日付越えは許可する
        using var progress = new GameProgress();
        progress.BeginMainGame();
        using (clock.Pause())
        {
            progress.AdvanceGameTimeSeconds(24f * 3600f);
            Check(progress.CurrentDay.CurrentValue == 2 && progress.GameHours.CurrentValue == 7,
                "停止中に明示的な時間更新ができない");
        }
    }

    /// <summary>現行チュートリアルを公開APIで一周し、時刻の固定と出来事による更新を検証する</summary>
    /// <example>Runから呼ぶ</example>
    private static void ValidateTutorial()
    {
        var clock = new ClockController();
        using var progress = new GameProgress();
        using var tutorial = new TutorialController(progress, clock);
        using var dayStart = new DayStartController(progress, clock);
        dayStart.Initialize();
        Check(clock.IsPaused, "最初のラジオ案内待ちで時間が進む");

        using (clock.Pause())
        {
            dayStart.TryStartDay(dayStart.MorningId);
            tutorial.NotifyRadioInteracted();
            Check(clock.IsPaused, "釣り開始で他の停止要求を解除した");
        }
        Check(!clock.IsPaused && progress.GameSeconds.CurrentValue == 7f * 3600f,
            "朝のラジオ確認後も時計の停止が残る");
        tutorial.NotifyFishCaught();
        Check(!clock.IsPaused && progress.GameHours.CurrentValue == 17
            && progress.CurrentTimeOfDay == TimeOfDay.Evening, "昼釣り完了後の時刻が17時で固定されていない");
        float eveningSeconds = progress.GameSeconds.CurrentValue;
        Check(!tutorial.NotifyFishCaught() && progress.GameSeconds.CurrentValue == eveningSeconds,
            "昼釣り完了の重複通知で時刻が変わった");
        tutorial.NotifyReturnedToCollection();
        float nightSeconds = progress.GameSeconds.CurrentValue;
        Check(!clock.IsPaused && nightSeconds == 19f * 3600f
            && progress.CurrentTimeOfDay == TimeOfDay.Night, "昼釣り帰還後の時刻が19時で固定されていない");
        Check(!tutorial.NotifyReturnedToCollection() && progress.GameSeconds.CurrentValue == nightSeconds,
            "昼釣り帰還の重複通知で時刻が変わった");
        tutorial.NotifyRadioInteracted();
        Check(!clock.IsPaused && progress.GameSeconds.CurrentValue == nightSeconds, "交換案内の段階通知で時計が停止した");
        tutorial.NotifyExchangeCompleted();
        Check(!clock.IsPaused && progress.GameSeconds.CurrentValue == nightSeconds, "交換後の案内待ちで時計が停止した");
        tutorial.NotifyRadioInteracted();
        Check(!clock.IsPaused && progress.GameSeconds.CurrentValue == nightSeconds, "夜釣りへの移動中に時計が停止した");

        // 夜釣り開始時も、会話など他の所有者の停止要求は維持する
        using (clock.Pause())
        {
            tutorial.NotifyEnteredFishingStage();
            Check(clock.IsPaused, "夜釣り開始で他の停止要求を解除した");
        }
        Check(tutorial.CurrentStep == TutorialStep.SeeUpperBeing && tutorial.CanCast && !tutorial.CanStartFishing,
            "初回夜に遭遇用キャスト以外の釣りが許可された");
        Check(!tutorial.NotifyFishCaught() && !progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted),
            "遭遇前に夜釣り完了を記録した");
        Check(tutorial.NotifyFirstNightEncounter() && tutorial.ControlsFirstNightEncounter
            && !tutorial.NotifyFirstNightEncounter(), "初回遭遇の段階を二重に進めた");

        // 帰還失敗なら投げ直し、帰還成功なら魚と時計を保って報告へ進む
        tutorial.RetryFirstNightEncounter();
        Check(tutorial.IsFirstNightCastPending && tutorial.NotifyFirstNightEncounter(),
            "帰還失敗後に遭遇をやり直せない");
        Check(tutorial.NotifyReturnedToCollection() && !tutorial.NotifyReturnedToCollection()
            && progress.HasStoryFlag(StoryFlag.FirstNightEncounterReturned)
            && !progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted)
            && progress.GameSeconds.CurrentValue == nightSeconds,
            "初回帰還が夜釣り完了や翌日の時刻を記録した");
        Check(tutorial.NotifyRadioInteracted() && tutorial.NotifyEnteredFishingStage()
            && tutorial.CurrentStep == TutorialStep.CatchNightFish && tutorial.CanStartFishing,
            "初回遭遇の報告後に同じ夜の釣りを始められない");
        Check(!clock.IsPaused && progress.GameSeconds.CurrentValue == nightSeconds,
            "夜釣り開始後もチュートリアルの停止が残る");
        Check(!tutorial.NotifyFishCaught(), "夜の釣果で手動帰還より先に進行した");
        tutorial.SetNightFishingQuotaProgress(1, 1);
        Check(tutorial.CurrentStep == TutorialStep.CatchNightFish
            && !clock.IsPaused && progress.GameSeconds.CurrentValue == nightSeconds,
            "夜の魚を釣った後にチュートリアルの停止が復活した");
        Check(!tutorial.NotifyFishCaught() && !clock.IsPaused,
            "夜の釣果の重複通知で停止状態が変わった");
        Check(tutorial.NotifyReturnedToCollection()
            && progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted),
            "達成後の手動帰還で初回夜釣りを完了できない");
        float dawnSeconds = progress.GameSeconds.CurrentValue;
        Check(!clock.IsPaused && dawnSeconds == 28f * 3600f && progress.CurrentDay.CurrentValue == 0
            && progress.CurrentWeek.CurrentValue == 0
            && progress.GameHours.CurrentValue == 4 && progress.CurrentTimeOfDay == TimeOfDay.Dawn,
            "夜釣り帰還後の時計・日付・時間帯が翌4時で一致していない");
        Check(!tutorial.NotifyReturnedToCollection() && progress.GameSeconds.CurrentValue == dawnSeconds,
            "夜釣り帰還の重複通知で時刻が変わった");

        // 完了時も、会話やショップなど別の所有者による停止を勝手に解除しない
        using (clock.Pause())
        {
            tutorial.NotifyRadioInteracted();
            Check(tutorial.IsCompleted && clock.IsPaused, "完了時に外部の停止要求を解除した");
        }
        Check(tutorial.IsCompleted && clock.IsPaused && dayStart.NeedsMorningRadio,
            "本編開始の朝にラジオ待ちが設定されていない");
        dayStart.TryStartDay(dayStart.MorningId);
        Check(!clock.IsPaused, "本編の朝のラジオを確認しても再開しない");
        Check(progress.GameSeconds.CurrentValue == 31f * 3600f && progress.GameHours.CurrentValue == 7
            && progress.CurrentDay.CurrentValue == 1 && progress.CurrentWeek.CurrentValue == 1,
            "チュートリアル終了後の朝が本編1週目・1日目になっていない");
        Check(!tutorial.NotifyRadioInteracted() && progress.GameSeconds.CurrentValue == 31f * 3600f,
            "完了の重複通知で時刻が変わった");

        // Root終了時に残る案内用の停止を解放し、他の所有者の停止は保つ
        using (clock.Pause())
        {
            var pending = new TutorialController(progress, clock);
            pending.Dispose();
            Check(clock.IsPaused, "チュートリアル破棄で外部の停止要求を解除した");
        }
        Check(!clock.IsPaused, "チュートリアル破棄後に停止が残る");
    }

    /// <summary>朝7時の到来、同じ朝の再通知、古い会話と他所有者の停止を検証する</summary>
    /// <example>Runから呼ぶ</example>
    private static void ValidateMorningRadio()
    {
        using var progress = new GameProgress();
        var clock = new ClockController();
        using var dayStart = new DayStartController(progress, clock);
        dayStart.Initialize();
        Check(clock.IsPaused && dayStart.NeedsMorningRadio, "初日のラジオ前に時計が進む");
        int firstMorning = dayStart.MorningId;
        Check(!dayStart.TryStartDay(firstMorning - 1) && clock.IsPaused, "過去の会話で現在の朝を開始した");
        Check(dayStart.TryStartDay(firstMorning) && !clock.IsPaused, "朝の確認で時計を再開できない");
        Check(!dayStart.TryStartDay(firstMorning), "同じ朝の確認を二重に処理した");
        progress.AdvanceGameTimeHours(19);
        progress.AdvanceGameTimeHours(0);
        Check(!dayStart.NeedsMorningRadio && !clock.IsPaused, "0時に翌朝のラジオ待ちが始まった");
        progress.AdvanceGameTimeHours(7);
        Check(dayStart.NeedsMorningRadio && clock.IsPaused, "翌朝7時にラジオ待ちにならない");
        Check(!dayStart.TryStartDay(firstMorning), "前日の会話で翌朝を確認済みにした");
        using (clock.Pause())
        {
            dayStart.TryStartDay(dayStart.MorningId);
            Check(clock.IsPaused, "ラジオ確認で別の所有者の停止を解除した");
        }
        Check(!clock.IsPaused, "外部停止の解除後も再開しない");
        progress.AdvanceGameTimeByHours(48);
        Check(dayStart.NeedsMorningRadio && clock.IsPaused, "焚火などの時間更新で朝の確認を飛ばした");
        dayStart.Dispose();
        Check(!clock.IsPaused && !dayStart.TryStartDay(dayStart.MorningId), "破棄後も停止か確認処理が残る");
    }

    /// <summary>Play中の実フレームで1日5分の進行速度、停止・再開、timeScaleによるポーズ停止を検証する</summary>
    /// <example>Play中にTools/Clock/Validate Clock In Play Modeから実行し、PlayResultで結果を読む</example>
    [MenuItem("Tools/Clock/Validate Clock In Play Mode")]
    public static void StartPlayChecks()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Play Modeで実行する");
        if (PlayResult == "RUNNING") throw new InvalidOperationException("時計の検証は既に実行中");
        PlayResult = "RUNNING";
        ValidatePlayAsync().Forget(exception => PlayResult = "FAIL: " + exception);
    }

    /// <summary>実フレームのdeltaTimeを使って時計を検証し、終了理由にかかわらず元のtimeScaleへ戻す</summary>
    /// <returns>全検証とtimeScale復元まで待つUniTask</returns>
    /// <example>StartPlayChecksから一度だけ呼ぶ</example>
    private static async UniTask ValidatePlayAsync()
    {
        float originalTimeScale = Time.timeScale;
        using var progress = new GameProgress();
        var clock = new ClockController();
        var ticker = new GameClock(progress, clock);
        try
        {
            Time.timeScale = 1f;
            int firstFrame = Time.frameCount;
            await UniTask.NextFrame();
            Check(Time.frameCount > firstFrame && Time.deltaTime > 0f, "Play中のフレームが進んでいない");
            float before = progress.GameSeconds.CurrentValue;
            float deltaTime = Time.deltaTime;
            ticker.Tick();
            Check(Mathf.Abs(progress.GameSeconds.CurrentValue - before - deltaTime * 288f) < 0.01f,
                "時計が1日5分の速度で進まない");

            before = progress.GameSeconds.CurrentValue;
            using (clock.Pause())
            {
                await UniTask.NextFrame();
                ticker.Tick();
                Check(progress.GameSeconds.CurrentValue == before, "停止要求中に時計が進んだ");
            }
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue > before, "停止解除後に時計が再開しない");

            await ValidateTutorialClockAsync();

            Time.timeScale = 0f;
            await UniTask.NextFrame();
            before = progress.GameSeconds.CurrentValue;
            ticker.Tick();
            Check(Time.deltaTime == 0f && progress.GameSeconds.CurrentValue == before, "ポーズ中に時計が進んだ");
            PlayResult = "PASS: 実フレーム進行、1日5分、朝のラジオ前停止と確認後再開、昼と夜の自然進行、会話中の停止と再開、本編開始朝の確認待ち、timeScale=0で停止";
        }
        finally
        {
            Time.timeScale = originalTimeScale;
        }
    }

    /// <summary>朝のラジオ前は停止し、確認後は昼と夜に進み、翌朝に再び確認を待つことを検証する</summary>
    /// <returns>チュートリアル各区間と完了後の複数フレームの検証まで待つUniTask</returns>
    /// <example>ValidatePlayAsyncからtimeScale=1の状態で呼ぶ</example>
    private static async UniTask ValidateTutorialClockAsync()
    {
        using var progress = new GameProgress();
        var clock = new ClockController();
        using var tutorial = new TutorialController(progress, clock);
        using var dayStart = new DayStartController(progress, clock);
        dayStart.Initialize();
        var ticker = new GameClock(progress, clock);

        // 出発前の準備に時間をかけても、朝のラジオ確認までは7時を保つ
        for (int i = 0; i < 5; i++)
        {
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue == 7f * 3600f, "朝のラジオ確認前に自然進行した");
        }
        dayStart.TryStartDay(dayStart.MorningId);
        tutorial.NotifyRadioInteracted();
        float startedSeconds = progress.GameSeconds.CurrentValue;
        await UniTask.NextFrame();
        ticker.Tick();
        Check(progress.GameSeconds.CurrentValue > startedSeconds, "朝のラジオ確認後に自然進行しない");

        tutorial.NotifyFishCaught();
        tutorial.NotifyReturnedToCollection();
        tutorial.NotifyRadioInteracted();
        tutorial.NotifyExchangeCompleted();
        tutorial.NotifyRadioInteracted();
        tutorial.NotifyEnteredFishingStage();

        // 初回遭遇から帰還してラジオへ報告し、同じ夜に釣り場へ戻る
        tutorial.NotifyFirstNightEncounter();
        tutorial.NotifyReturnedToCollection();
        tutorial.NotifyRadioInteracted();
        tutorial.NotifyEnteredFishingStage();

        // 夜釣り中は各フレームで進み、会話側の停止中だけ固定する
        for (int i = 0; i < 5; i++)
        {
            float before = progress.GameSeconds.CurrentValue;
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue > before, "夜釣り中に自然進行しない");
        }
        using (clock.Pause())
        {
            float before = progress.GameSeconds.CurrentValue;
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue == before, "夜釣り中の会話側の停止が無効になった");
        }

        // 釣果確定後も、キャンプへ戻るまで時計を進め続ける
        tutorial.NotifyFishCaught();
        for (int i = 0; i < 5; i++)
        {
            float before = progress.GameSeconds.CurrentValue;
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue > before, "夜の魚を釣った後に自然進行が停止した");
        }
        tutorial.NotifyReturnedToCollection();
        float returnedSeconds = progress.GameSeconds.CurrentValue;
        await UniTask.NextFrame();
        ticker.Tick();
        Check(progress.GameSeconds.CurrentValue > returnedSeconds, "同じ日の帰還後に自然進行が停止した");

        using (clock.Pause())
        {
            tutorial.NotifyRadioInteracted();
            float before = progress.GameSeconds.CurrentValue;
            await UniTask.NextFrame();
            ticker.Tick();
            Check(progress.GameSeconds.CurrentValue == before, "チュートリアル完了で会話側の停止が無効になった");
        }

        float beforeMorningRadio = progress.GameSeconds.CurrentValue;
        await UniTask.NextFrame();
        ticker.Tick();
        Check(progress.GameSeconds.CurrentValue == beforeMorningRadio, "本編開始の朝にラジオ待ちで停止しない");
        dayStart.TryStartDay(dayStart.MorningId);
        float completedSeconds = progress.GameSeconds.CurrentValue;
        await UniTask.NextFrame();
        ticker.Tick();
        Check(progress.GameSeconds.CurrentValue > completedSeconds, "チュートリアル完了後に自然進行が再開しない");
    }

    /// <summary>条件を満たさない場合に検証を失敗させる</summary>
    /// <param name="condition">成立すべき条件</param>
    /// <param name="message">失敗時に報告する内容</param>
    /// <example>Check(clock.IsPaused, "停止していない")</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
