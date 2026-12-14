using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using _Project.Scripts.View;
using Cysharp.Threading.Tasks;
using Fishing;
using MiniGame;
using Quota;
using SaveSettings;
using SceneLoadServices;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using VContainer;

/// <summary>EnemyFishの登録、夜間抽選、釣果画像と4週目の達成を実データで確認する</summary>
public static class CheckEnemyFish
{
    private const string FishPath = "Assets/_Project/SO/Item/Fish/Strange/SO_Fish_1013_EnemyFish.asset";
    private const string ImagePath = "Assets/_Project/Graphics/G_Fish/G_FishStrange/EnemyFish.png";
    private const string Output = "Artifacts/EnemyFish";

    /// <summary>保存済みSO・Sprite・カタログ・全釣り場の参照を検証する</summary>
    /// <returns>検証できたデータと透過状態の説明</returns>
    /// <example>Edit Modeでrun_scriptからCheckEnemyFish.RunEditを実行する</example>
    public static string RunEdit()
    {
        var fish = AssetDatabase.LoadAssetAtPath<FishDefinition>(FishPath);
        var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
        var quota = AssetDatabase.LoadAssetAtPath<QuotaData>("Assets/_Project/SO/Quota/SO_Week4_Quota.asset");
        Require(fish != null && fish.ItemId == 1013 && fish.ItemName == "EnemyFish" && fish.IsAbnormal, "EnemyFishのID・名前・分類が不正");
        Require(fish.ItemImage != null && AssetDatabase.GetAssetPath(fish.ItemImage) == ImagePath, "SOに画像が設定されていない");
        Require(catalog.Items.Count(item => item != null && item.ItemId == 1013) == 1 && catalog.FindById(1013) == fish,
            "カタログのEnemyFishが未登録または重複");
        Require(quota.FishDefinition == fish && quota.QuotaAmount == 1 && quota.Type == QuotaData.QuotaType.CatchSpecialFish,
            "4週目がEnemyFish1匹を参照していない");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefab/Fishing/FishingSpots.prefab");
        var providers = prefab.GetComponentsInChildren<FishingTargetProvider>(true);
        Require(providers.Length == 25, "釣り場の数が変わった");
        foreach (var provider in providers)
        {
            var array = new SerializedObject(provider).FindProperty("_fishCandidates");
            int matches = 0;
            for (int i = 0; i < array.arraySize; i++)
                if (array.GetArrayElementAtIndex(i).objectReferenceValue == fish) matches++;
            Require(matches == 1, provider.name + "にEnemyFishが未登録または重複");
        }

        // 元画像は読み取りだけ行い、生成された透過チャンネルを保持する
        var texture = new Texture2D(2, 2);
        try
        {
            Require(texture.LoadImage(File.ReadAllBytes(ImagePath)), "生成PNGを読めない");
            var pixels = texture.GetPixels32();
            Require(pixels[0].a == 0 && pixels.Any(pixel => pixel.a == 255), "透過背景または魚本体がない");
            string report = $"PASS: EnemyFish SOとSprite、ID重複なし、カタログ、4週目1匹、釣り場25か所、元画像{texture.width}x{texture.height}の透過背景、全魚ミニゲーム設定\n"
                + FishingMiniGameChecks.Run();
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, "EditValidation.txt"), report);
            return report;
        }
        finally { UnityEngine.Object.DestroyImmediate(texture); }
    }

    /// <summary>週別検証で4週目へ進めた一時セーブを使い、実FishingStageで釣果を確定する</summary>
    /// <returns>表示・所持・ノルマ達成の確認結果</returns>
    /// <example>CheckWeeklyQuotas.Runの後にCheckEnemyFish.RunPlayを実行する</example>
    public static async Task<string> RunPlay()
    {
        var oldEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
        var oldBackground = InputSystem.settings.backgroundBehavior;
        bool oldRun = Application.runInBackground;
        var randomState = UnityEngine.Random.state;
        PlayerInputAction actions = null;
        bool playerEnabled = false;
        bool miniEnabled = false;
        Task<bool> catchTask = null;
        using var cancellation = new CancellationTokenSource();
        Directory.CreateDirectory(Output);
        try
        {
            Application.runInBackground = true;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.EnableDevice(Keyboard.current);
            var root = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameLifetimeScope>().Container;
            Require(TutorialRetryChecks.PlaySave != null && ReferenceEquals(root.Resolve<SaveService>(), TutorialRetryChecks.PlaySave),
                "一時セーブへ隔離できていない");
            var progress = root.Resolve<GameProgress>();
            var quota = root.Resolve<Quota.QuotaPresenter>();
            var service = root.Resolve<QuotaService>();
            var fish = (FishDefinition)root.Resolve<ItemCatalog>().FindById(1013);
            Require(quota.CurrentQuota.Value.FishDefinition == fish && service.Progress == 0, "4週目の開始状態ではない");
            using var pause = root.Resolve<Controller.ClockController>().Pause();
            Require(await root.Resolve<SceneLoadService>().LoadSceneAsync(AssetDatabase.AssetPathToGUID("Assets/_Project/Scenes/FishingStage.unity")),
                "実FishingStageを読み込めない");
            await Frames(20);
            var scene = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.FishingSceneLifetimeScope>().Container;
            var reader = scene.Resolve<PlayerInputReader>();
            Require(!reader.IsGameplayInputBlocked, "釣り場で別の操作が進行している");
            var provider = UnityEngine.Object.FindObjectsByType<FishingTargetProvider>().First();
            UnityEngine.Random.InitState(1013);
            for (int i = 0; i < 128; i++)
            {
                provider.SelectFish();
                Require(provider.FishDefinition != null && !provider.FishDefinition.IsAbnormal, "昼に異形魚が出現した");
            }
            progress.AdvanceGameTimeHours(19);
            bool found = false;
            for (int i = 0; i < 256; i++)
            {
                provider.SelectFish();
                if (provider.FishDefinition == fish) { found = true; break; }
            }
            Require(found, "夜の抽選でEnemyFishが出現しない");
            var selector = scene.Resolve<MiniGameSelector>();
            selector.Select(fish, () => 0f);
            selector.Select(fish, () => .999f);

            // 実ミニゲームの成功通知からの経路を使い、追加とノルマ加算を一度だけ確認する
            actions = root.Resolve<PlayerInputAction>();
            playerEnabled = actions.Player.enabled;
            miniEnabled = actions.MiniGame.enabled;
            actions.Player.Disable();
            actions.MiniGame.Enable();
            int before = root.Resolve<InventoryData.Inventory>().GetCount(1013);
            catchTask = scene.Resolve<MiniGameResultPresenter>().PlayResultAsync(MiniGameResult.Good, fish, cancellation.Token).AsTask();
            var resultView = scene.Resolve<MiniGameResultView>();
            bool visible = false;
            for (int i = 0; i < 240; i++)
            {
                await Frames(1);
                var canvas = Get<CanvasGroup>(resultView, "_fishCanvasGroup");
                var header = Get<RectTransform>(resultView, "_fishHeader");
                if (canvas != null && canvas.alpha >= .99f && header.gameObject.activeInHierarchy) { visible = true; break; }
            }
            Require(visible && Get<Image>(resultView, "_fishImage").sprite == fish.ItemImage
                && Get<TextMeshProUGUI>(resultView, "_fishName").text == "EnemyFish", "釣果の魚画像または名前を表示できない");
            await Capture("CaughtEnemyFish.png");
            await Press(Key.J);
            Require(await catchTask && root.Resolve<InventoryData.Inventory>().GetCount(1013) == before + 1 && service.Progress == 1,
                "EnemyFishの獲得が所持数またはノルマへ一度だけ反映されない");
            actions.MiniGame.Disable();
            if (playerEnabled) actions.Player.Enable();

            // 一覧は実F入力で開き、既存の魚タブのアイコンを確認する
            await Press(Key.F);
            var inventory = root.Resolve<InventoryView>();
            Require(inventory.gameObject.activeInHierarchy, "Fで所持品一覧を開けない");
            Get<Button>(inventory, "fishButton").onClick.Invoke();
            await Frames(3);
            var slot = inventory.GetComponentsInChildren<Transform>(true).Single(t => t.name == "InventoryItem_1013");
            Require(slot.gameObject.activeInHierarchy && slot.GetComponentsInChildren<Image>(true).Any(icon => icon.sprite == fish.ItemImage),
                "所持品の魚タブにEnemyFishの画像が出ない");
            await Capture("InventoryEnemyFish.png");
            await Press(Key.Escape);
            progress.AdvanceGameTimeSeconds((float)(quota.DeadlineSeconds - progress.GameSeconds.CurrentValue));
            var result = root.Resolve<QuotaResultView>();
            for (int i = 0; i < 180 && !Get<Dialogue.DialogueService>(result, "_dialogue").IsPlaying; i++) await Frames(1);
            for (int i = 0; i < 16 && !result.IsShowingResult; i++) await Press(Key.J);
            Require(result.IsShowingResult && !result.IsShowingGameOver, "EnemyFish獲得後の期限にノルマ達成にならない");
            await Capture("Week4_Result.png");
            await Press(Key.J);
            Require(quota.CurrentQuota.Value == null, "未設定の5週目に前のノルマが残った");
            string report = "PASS: 一時セーブの実FishingStage、昼は異形魚なし・夜はEnemyFish抽選可能、両ミニゲーム設定の解決、成功結果からの釣果表示・所持数1増加・ノルマ1加算、Fで所持品と画像、4週目の期限達成とJ確認\n未確認: 投げ入れ・ミニゲーム操作は成功通知で代替、価格・難易度・見た目は仮設定\n";
            File.WriteAllText(Path.Combine(Output, "PlayValidation.txt"), report);
            return report;
        }
        catch (Exception exception)
        {
            File.WriteAllText(Path.Combine(Output, "PlayValidation.txt"), "FAIL: " + exception);
            throw;
        }
        finally
        {
            cancellation.Cancel();
            if (catchTask != null) await catchTask;
            if (actions != null)
            {
                actions.Disable();
                if (playerEnabled) actions.Player.Enable();
                if (miniEnabled) actions.MiniGame.Enable();
            }
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.settings.editorInputBehaviorInPlayMode = oldEditor;
            InputSystem.settings.backgroundBehavior = oldBackground;
            Application.runInBackground = oldRun;
            UnityEngine.Random.state = randomState;
            TutorialRetryChecks.FinishPlayValidation();
        }
    }

    /// <summary>指定したキーを押して離し、実UIの入力を処理する</summary>
    private static async Task Press(Key key)
    {
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
        await Frames(3);
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        await Frames(3);
    }

    /// <summary>実ゲーム画面を検証フォルダーへ保存する</summary>
    private static async Task Capture(string name)
    {
        await Frames(3);
        ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(Output, name)));
        await Frames(3);
    }

    /// <summary>指定フレーム数のゲーム更新を待つ</summary>
    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await UniTask.NextFrame();
    }

    /// <summary>表示状態の検証用に非公開のUI参照を取得する</summary>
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
