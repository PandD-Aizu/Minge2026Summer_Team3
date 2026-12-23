using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using Dialogue;
using ExchangePoint;
using InventoryData;
using Quota;
using SaveSettings;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using VContainer;

/// <summary>一時セーブの実CampStageで4週分のノルマ表示と実入力による切り替えを確認する</summary>
public static class CheckWeeklyQuotas
{
    private const string DirectoryPath = "Artifacts/EnemyFish/WeeklyQuota";

    /// <summary>実RootのDI、期限の結果会話、Jでの次週表示、売上加算を確認する</summary>
    /// <returns>確認できた範囲の結果文字列</returns>
    /// <example>TutorialRetryChecks.StartPlayValidationでPlay開始後にrun_scriptから呼ぶ</example>
    public static async Task<string> Run()
    {
        var oldEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
        var oldBackground = InputSystem.settings.backgroundBehavior;
        bool oldRun = Application.runInBackground;
        Directory.CreateDirectory(DirectoryPath);
        try
        {
            Application.runInBackground = true;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.EnableDevice(Keyboard.current);
            var root = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameLifetimeScope>().Container;
            Require(TutorialRetryChecks.PlaySave != null
                && ReferenceEquals(root.Resolve<SaveService>(), TutorialRetryChecks.PlaySave), "一時セーブに隔離できていない");
            var sceneDialogue = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameplayDialogueLifetimeScope>()
                .Container.Resolve<DialogueService>();
            for (int i = 0; i < 180; i++)
            {
                if (sceneDialogue.IsPlaying) sceneDialogue.Advance();
                await Frames(1);
                if (!sceneDialogue.IsPlaying && i > 60) break;
            }

            var progress = root.Resolve<GameProgress>();
            var tutorial = root.Resolve<TutorialController>();
            var presenter = root.Resolve<QuotaPresenter>();
            var service = root.Resolve<QuotaService>();
            var view = root.Resolve<QuotaView>();
            var result = root.Resolve<QuotaResultView>();
            var exchange = root.Resolve<ExchangePointService>();
            using var pause = root.Resolve<ClockController>().Pause();
            root.Resolve<DayStartController>().TryStartDay(root.Resolve<DayStartController>().MorningId);

            // チュートリアルを公開通知で進め、以後は実際の結果UIをJで確認する
            tutorial.NotifyRadioInteracted();
            progress.RecordFishCaught(1001);
            tutorial.NotifyFishCaught();
            tutorial.NotifyReturnedToCollection();
            tutorial.NotifyRadioInteracted();
            tutorial.NotifyExchangeCompleted();
            tutorial.NotifyRadioInteracted();
            Require(presenter.CurrentQuota.Value.QuotaAmount == 3, "練習ノルマが発行されない");
            await ConfirmGoal(view);
            tutorial.NotifyEnteredFishingStage();
            for (int i = 0; i < 3; i++) progress.RecordFishCaught(1001);
            tutorial.NotifyFishCaught();
            tutorial.NotifyReturnedToCollection();
            tutorial.NotifyRadioInteracted();
            await ConfirmResult(result);
            Require(progress.CurrentWeek.CurrentValue == 1 && presenter.CurrentQuota.Value.QuotaAmount == 50,
                "本編1週目へ移れない");
            await ConfirmGoal(view);

            for (int i = 0; i < 50; i++) progress.RecordFishCaught(1001);
            ReachDeadline(progress, presenter);
            await ConfirmResult(result);
            Require(presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.EarnMoney
                && presenter.CurrentQuota.Value.QuotaAmount == 100000 && service.Progress == 0,
                "実データの2週目へ移れない");
            await Capture("Week2_Center.png");
            await ConfirmGoal(view);
            await Capture("Week2_Compact.png");

            // 既存残高は含めず、その週の売却成功分だけを加算する
            progress.RecordFishCaught(1001);
            Require(service.Progress == 0, "2週目に匹数を加算した");
            root.Resolve<Inventory>().Add(1001, 1000);
            await Frames(12);
            Require(exchange.TrySell((_Project.Scripts.Data.Fish.FishDefinition)exchange.Catalog.FindById(1001), 1000, out _)
                && service.Progress == 100000, "実際の売却成功が金額目標に反映されない");
            await Frames(12);
            ReachDeadline(progress, presenter);
            await ConfirmResult(result);
            Require(presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.CatchFish
                && presenter.CurrentQuota.Value.QuotaAmount == 100 && service.Progress == 0, "3週目の魚100匹へ移れない");
            await Capture("Week3_Center.png");
            await ConfirmGoal(view);
            for (int i = 0; i < 100; i++) progress.RecordFishCaught(1001);
            ReachDeadline(progress, presenter);
            await ConfirmResult(result);
            Require(presenter.CurrentQuota.Value.Type == QuotaData.QuotaType.CatchSpecialFish
                && presenter.CurrentQuota.Value.FishDefinition != null
                && presenter.CurrentQuota.Value.FishDefinition.ItemId == 1013 && service.Progress == 0,
                "4週目のEnemyFish目標へ移れない");
            Require(Get<TMP_Text>(view, "_goal").text == "EnemyFishを1匹釣る", "4週目の目標文が異なる");
            await Capture("Week4_Center.png");
            await ConfirmGoal(view);
            progress.RecordFishCaught(1001);
            Require(service.Progress == 0, "EnemyFish目標に通常魚を加算した");
            string report = "PASS: 実CampStageとRoot DI、練習→1→2→3→4週の期限会話とJ確認、中央→右上表示、2週目の売上10万円、3週目魚100匹、4週目EnemyFish参照と通常魚の除外\n未確認: 実釣り入力・販売UI操作は公開APIで代替　EnemyFishの釣果表示は別のCheckEnemyFish.RunPlayで検証\n";
            File.WriteAllText(Path.Combine(DirectoryPath, "PlayValidation.txt"), report);
            return report;
        }
        catch (Exception exception)
        {
            File.WriteAllText(Path.Combine(DirectoryPath, "PlayValidation.txt"), "FAIL: " + exception);
            throw;
        }
        finally
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.settings.editorInputBehaviorInPlayMode = oldEditor;
            InputSystem.settings.backgroundBehavior = oldBackground;
            Application.runInBackground = oldRun;
            TutorialRetryChecks.FinishPlayValidation();
        }
    }

    /// <summary>暗転と会話を待ち、実J入力で達成結果を閉じる</summary>
    private static async Task ConfirmResult(QuotaResultView result)
    {
        for (int i = 0; i < 180 && !Get<DialogueService>(result, "_dialogue").IsPlaying; i++) await Frames(1);
        for (int i = 0; i < 16 && !result.IsShowingResult; i++) await Press();
        Require(result.IsShowingResult && !result.IsShowingGameOver, "期限の達成会話から結果画面へ進めない");
        await Press();
        Require(!result.IsShowingResult && Time.timeScale > 0, "Jで結果確認しても通常時間へ戻らない");
    }

    /// <summary>中央で目標を確認し、実J入力で右上へ切り替える</summary>
    private static async Task ConfirmGoal(QuotaView view)
    {
        var panel = Get<GameObject>(view, "_progressPanel").GetComponent<RectTransform>();
        Require(panel.gameObject.activeInHierarchy && panel.anchorMin == new Vector2(.5f, .5f), "新しい目標が中央に出ない");
        await Frames(3);
        await Press();
        Require(panel.anchorMin == Vector2.one && !Get<bool>(view, "_awaitingConfirmation"), "Jで右上表示へ切り替わらない");
    }

    /// <summary>現在の期限ちょうどまでゲーム時間を進める</summary>
    private static void ReachDeadline(GameProgress progress, QuotaPresenter presenter)
    {
        progress.AdvanceGameTimeSeconds((float)(presenter.DeadlineSeconds - progress.GameSeconds.CurrentValue));
    }

    /// <summary>確認キーを押して離し、次のUIへの押しっぱなしを防ぐ</summary>
    private static async Task Press()
    {
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.J));
        await Frames(3);
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        await Frames(3);
    }

    /// <summary>実ゲーム画面をプロジェクト内の検証用フォルダーへ保存する</summary>
    private static async Task Capture(string name)
    {
        await Frames(3);
        ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(DirectoryPath, name)));
        await Frames(3);
    }

    /// <summary>指定フレーム数だけ実際のゲーム更新を待つ</summary>
    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await UniTask.NextFrame();
    }

    /// <summary>表示状態の確認だけに非公開参照を読み取る</summary>
    private static T Get<T>(object instance, string name)
    {
        return (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance);
    }

    /// <summary>確認条件に失敗したら理由を通知する</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
