using System;
using System.Collections.Generic;
using System.IO;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using InventoryData;
using Quota;
using R3;
using SaveSettings;
using UnityEditor;
using UnityEngine;
using Upgrades;
using VContainer;
using VContainer.Unity;
using Object = UnityEngine.Object;

/// <summary>実セーブを使わず、夜釣りの保存点への巻き戻しと再挑戦後のノルマ判定を検証する</summary>
public static class TutorialRetryChecks
{
    private const string PlayValidationKey = "TutorialRetryChecks.Play";
    private const string PlaySaveKey = "TutorialRetryChecks.Save";
    private static IDisposable _saveOverride;
    public static SaveService PlaySave { get; private set; }

    private sealed class RetryTestSave : SaveService
    {
        /// <summary>実プレイヤーの保存先と区別できる検証専用の保存先を使う</summary>
        public RetryTestSave(string path) : base(path) { }
    }

    /// <summary>次のPlayでRootの保存先だけを一時ファイルへ差し替える</summary>
    /// <example>実シーン検証を始める前にEdit Modeのevalから呼ぶ</example>
    public static void StartPlayValidation()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Edit Modeで準備する");
        SessionState.SetBool(PlayValidationKey, true);
        EditorApplication.EnterPlaymode();
    }

    /// <summary>Root生成前に、魚1匹・強化1段階の検証用セーブを登録する</summary>
    /// <example>StartPlayValidationで準備したPlayのAfterAssembliesLoadedだけで実行する</example>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void PreparePlaySave()
    {
        if (!SessionState.GetBool(PlayValidationKey, false)) return;
        string path = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp", "TutorialRetryChecks",
            "play-" + Guid.NewGuid().ToString("N") + ".json");
        SessionState.SetString(PlaySaveKey, path);
        var save = new RetryTestSave(path);
        var upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>("Assets/_Project/AddressableAssets/Economy/Upgrades/MoveSpeed.asset");
        var data = new GameData { hasEconomy = true, balance = 1000000, useDefaultAudioSettings = true };
        data.ownedItems.Add(new OwnedItemData { itemId = 1001, count = 1 });
        data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = upgrade.Id, level = 1 });
        if (!save.WriteSaveData(data)) throw new InvalidOperationException("検証用セーブを作れない");
        PlaySave = save;
        _saveOverride = LifetimeScope.Enqueue(builder => builder.RegisterInstance(save).As<SaveService>());
    }

    /// <summary>テスト用DIの差し替えを解除し、Play停止後は作成した保存ファイルだけを消す</summary>
    /// <example>検証終了時と、その後のEdit Modeで呼ぶ</example>
    public static void FinishPlayValidation()
    {
        SessionState.SetBool(PlayValidationKey, false);
        _saveOverride?.Dispose();
        _saveOverride = null;
        if (!EditorApplication.isPlaying)
        {
            string path = SessionState.GetString(PlaySaveKey, "");
            if (!string.IsNullOrEmpty(path)) File.Delete(path);
            SessionState.EraseString(PlaySaveKey);
        }
    }

    /// <summary>所持品・強化・時刻・フラグの復元、保存失敗、再挑戦の繰り返しを確認する</summary>
    /// <returns>すべての条件を満たした場合の検証結果</returns>
    /// <example>Tools/Quota/Validate Tutorial Retryから実行する</example>
    [MenuItem("Tools/Quota/Validate Tutorial Retry")]
    public static string Run()
    {
        using (var fixture = new Fixture())
        {
            Check(!fixture.Retry.TryRestoreCheckpoint(out _), "夜釣り前なのに保存点へ戻れた");
            fixture.StartNight();
            float checkpointSeconds = fixture.Progress.GameSeconds.CurrentValue;
            Check(fixture.Retry.HasCheckpoint, "最初の夜釣り出発で保存点が作られない");

            // 釣果・売買・強化購入・消耗品使用・本編開始を保存点より後で進める
            fixture.Inventory.Add(1001, 2);
            fixture.Inventory.Add(ConsumableEffects.PotionId);
            Check(fixture.Effects.TryUse(ConsumableEffects.PotionId), "検証用の薬を使えない");
            Check(fixture.Upgrades.TryBuy(fixture.Upgrade, 1, out _), "検証用の強化を購入できない");
            fixture.Tutorial.NotifyEnteredFishingStage();
            fixture.Tutorial.NotifyFirstNightEncounter();
            fixture.Tutorial.NotifyReturnedToCollection();
            fixture.Tutorial.NotifyRadioInteracted();
            fixture.Tutorial.NotifyEnteredFishingStage();
            fixture.Progress.RecordFishCaught(1001);
            fixture.Tutorial.NotifyFishCaught();
            fixture.Tutorial.NotifyReturnedToCollection();
            fixture.Tutorial.NotifyRadioInteracted();
            Check(fixture.Tutorial.IsCompleted && fixture.Progress.CurrentDay.CurrentValue == 1,
                "巻き戻し前の本編状態を作れない");
            fixture.Quota.AcknowledgeResult();
            fixture.Progress.AdvanceGameTimeSeconds((float)(fixture.Quota.DeadlineSeconds
                - fixture.Progress.GameSeconds.CurrentValue));

            using (fixture.Clock.Pause())
            {
                Check(fixture.Retry.TryRestoreCheckpoint(out _), "保存点への復元に失敗");
                Check(fixture.Clock.IsPaused, "復元が他の所有者の時計停止を消した");
            }
            Check(fixture.Progress.GameSeconds.CurrentValue == checkpointSeconds
                && fixture.Progress.CurrentDay.CurrentValue == 0 && fixture.Progress.CurrentWeek.CurrentValue == 0,
                "夜釣りの時計とDay 0・Week 0に戻らない");
            Check(fixture.Progress.IsRetryReturnPending && fixture.Progress.ConsumeRetryReturn()
                && !fixture.Progress.ConsumeRetryReturn(), "再挑戦の帰還会話を一度だけ取り出せない");
            Check(fixture.Inventory.GetCount(1001) == 1 && fixture.Inventory.Balance == 1000000
                && fixture.Inventory.GetUpgradeLevel(fixture.Upgrade.Id) == 1,
                "魚・所持金・強化が保存点と一致しない");
            Check(!fixture.Effects.Cloaked && fixture.Inventory.GetCount(ConsumableEffects.PotionId) == 0,
                "保存点後に使った薬や効果が残っている");
            Check(fixture.Progress.LastCaughtFishId == 1001
                && fixture.Progress.HasStoryFlag(StoryFlag.FirstFishingCompleted)
                && !fixture.Progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted)
                && !fixture.DayStart.NeedsMorningRadio && !fixture.Clock.IsPaused,
                "フラグ・最後の魚・朝のラジオ確認が復元されない");
            var saved = fixture.Save.LoadSaveData();
            Check(saved.balance == 1000000 && saved.ownedItems.Count == 1
                && saved.upgradeLevels[0].level == 1 && saved.shownDialogueIds.Contains("keep-history")
                && Mathf.Approximately(saved.audioSettings.masterVolume, 0.37f),
                "復元が保存へ反映されないか、音量や会話履歴が消えた");

            // 何度失敗しても、最初に保存した魚と強化へ戻る
            fixture.Inventory.Add(1001, 5);
            Check(fixture.Retry.TryRestoreCheckpoint(out _) && fixture.Inventory.GetCount(1001) == 1,
                "二度目の復元で保存点が失敗時の状態に上書きされた");
            fixture.Progress.ConsumeRetryReturn();

            // 復元後にノルマを達成した場合も、本編の目標へ進める
            fixture.Tutorial.NotifyEnteredFishingStage();
            Check(fixture.Tutorial.IsFirstNightCastPending,
                "保存点へ戻しても初回遭遇が復元されない");
            fixture.Tutorial.NotifyFirstNightEncounter();
            fixture.Tutorial.NotifyReturnedToCollection();
            fixture.Tutorial.NotifyRadioInteracted();
            fixture.Tutorial.NotifyEnteredFishingStage();
            fixture.Progress.RecordFishCaught(1001);
            fixture.Tutorial.NotifyFishCaught();
            fixture.Tutorial.NotifyReturnedToCollection();
            fixture.Tutorial.NotifyRadioInteracted();
            fixture.Quota.AcknowledgeResult();
            Check(fixture.Quota.CurrentQuota.Value == fixture.Quotas[1],
                "再挑戦後の達成に、前回の未達成判定が残った");
        }

        using (var fixture = new Fixture(true))
        {
            fixture.StartNight();
            fixture.Progress.AdvanceGameTimeByHours(24);
            float before = fixture.Progress.GameSeconds.CurrentValue;
            Check(!fixture.Retry.TryRestoreCheckpoint(out _)
                && fixture.Progress.GameSeconds.CurrentValue == before,
                "保存失敗時に時計だけ巻き戻ってしまった");
        }
        return "PASS: 夜釣り前の拒否、魚・所持金・強化の保存と復元、Day 0とフラグとラジオ、薬の効果、他所有者の停止維持、再復元、再挑戦後の本編ノルマ、保存失敗時の状態維持、音量と会話履歴の保持";
    }

    /// <summary>読み込み中の二重起動拒否と、読み込み失敗後の再試行を確認する</summary>
    /// <returns>非同期の再開処理の検証結果</returns>
    /// <example>Editorのevalからawait TutorialRetryChecks.RunAsync()を呼ぶ</example>
    public static async UniTask<string> RunAsync()
    {
        using var fixture = new Fixture();
        fixture.StartNight();
        var completion = new UniTaskCompletionSource<bool>();
        int loads = 0;
        using var retry = new TutorialRetryController(fixture.Progress, fixture.Tutorial, fixture.DayStart,
            fixture.Inventory, fixture.Effects, fixture.Placements, () => { loads++; return completion.Task; });
        retry.Initialize();
        var first = retry.RestartAsync();
        Check(!await retry.RestartAsync() && loads == 1, "再読み込みを二重に起動した");
        completion.TrySetResult(false);
        Check(!await first && retry.LastError != null, "読み込み失敗を成功として扱った");
        Check(!fixture.Progress.IsRetryReturnPending, "読み込み失敗後に帰還会話の予約が残った");
        completion = new UniTaskCompletionSource<bool>();
        var second = retry.RestartAsync();
        completion.TrySetResult(true);
        Check(await second && loads == 2 && retry.LastError == null, "失敗後に再試行できない");
        Check(fixture.Progress.IsRetryReturnPending, "キャンプで再生する帰還会話が予約されない");
        return "PASS: シーン読み込みの二重起動拒否、失敗通知、再試行成功";
    }

    /// <summary>条件に失敗した箇所を検証結果へ含める</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        public readonly GameProgress Progress = new();
        public readonly ClockController Clock = new();
        public readonly TutorialController Tutorial;
        public readonly DayStartController DayStart;
        public readonly Inventory Inventory;
        public readonly ConsumableEffects Effects;
        public readonly StagePlacements Placements = new();
        public readonly SaveService Save;
        public readonly UpgradeDefinition Upgrade;
        public readonly UpgradeService Upgrades;
        public readonly QuotaPresenter Quota;
        public readonly QuotaData[] Quotas;
        public readonly TutorialRetryController Retry;
        private readonly string _savePath;
        private readonly QuotaView _quotaView;

        /// <summary>独立した一時セーブと実Prefabのノルマ表示で検証用モデルを作る</summary>
        public Fixture(bool invalidSave = false)
        {
            string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp", "TutorialRetryChecks");
            Directory.CreateDirectory(directory);
            _savePath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
            Save = new SaveService(_savePath);
            Upgrade = AssetDatabase.LoadAssetAtPath<UpgradeDefinition>("Assets/_Project/AddressableAssets/Economy/Upgrades/MoveSpeed.asset");
            var data = new GameData { hasEconomy = true, balance = 1000000,
                shownDialogueIds = new List<string> { "keep-history" },
                audioSettings = new AudioSettingsData { masterVolume = 0.37f } };
            data.ownedItems.Add(new OwnedItemData { itemId = 1001, count = 1 });
            if (invalidSave) data.ownedItems.Add(new OwnedItemData { itemId = 1001, count = 1 });
            data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = Upgrade.Id, level = 1 });
            Check(Save.WriteSaveData(data), "検証用セーブを作れない");
            Inventory = new Inventory(Save);
            Tutorial = new TutorialController(Progress, Clock);
            DayStart = new DayStartController(Progress, Clock);
            DayStart.Initialize();
            Effects = new ConsumableEffects(Progress, Inventory);
            Upgrades = new UpgradeService(Inventory, new[] { Upgrade });
            _quotaView = Object.Instantiate(AssetDatabase.LoadAssetAtPath<QuotaView>("Assets/_Project/Prefab/Canvas/QuotaCanvas.prefab"));
            typeof(QuotaView).GetMethod("Awake", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).Invoke(_quotaView, null);
            Quotas = new[] { CreateQuota(1), CreateQuota(2) };
            var exchange = new ExchangePoint.ExchangePointService(Inventory,
                AssetDatabase.LoadAssetAtPath<_Project.Scripts.Data.Item.ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset"));
            Quota = new QuotaPresenter(Tutorial, _quotaView, new QuotaService(), Quotas, Progress, exchange);
            Quota.Initialize();
            Retry = new TutorialRetryController(Progress, Tutorial, DayStart, Inventory, Effects, Placements,
                () => UniTask.FromResult(true));
            Retry.Initialize();
        }

        /// <summary>初朝の確認から、最初の夜釣りへ出発する段階まで進める</summary>
        public void StartNight()
        {
            DayStart.TryStartDay(DayStart.MorningId);
            Tutorial.NotifyRadioInteracted();
            Progress.RecordFishCaught(1001);
            Tutorial.NotifyFishCaught();
            Tutorial.NotifyReturnedToCollection();
            Tutorial.NotifyRadioInteracted();
            Tutorial.NotifyExchangeCompleted();
            Tutorial.NotifyRadioInteracted();
        }

        /// <summary>必要数だけを持つ、保存しないノルマ設定を作る</summary>
        private static QuotaData CreateQuota(int count)
        {
            var quota = ScriptableObject.CreateInstance<QuotaData>();
            var serialized = new SerializedObject(quota);
            serialized.FindProperty("_quotaAmount").intValue = count;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return quota;
        }

        /// <summary>自分が作成した一時ファイルとオブジェクト・購読だけを解放する</summary>
        public void Dispose()
        {
            Retry.Dispose();
            Quota.Dispose();
            DayStart.Dispose();
            Tutorial.Dispose();
            Placements.Dispose();
            Progress.Dispose();
            Object.DestroyImmediate(_quotaView.gameObject);
            foreach (var quota in Quotas) Object.DestroyImmediate(quota);
            File.Delete(_savePath);
        }
    }
}
