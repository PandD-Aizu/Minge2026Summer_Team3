using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Controller;
using Cysharp.Threading.Tasks;
using Dialogue;
using SaveSettings;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using VContainer;

/// <summary>実CampStageの会話表示履歴を一時セーブに保存し、再読み込み後も維持するか確認する</summary>
public static class CheckSaveHistoryInPlay
{
    /// <summary>起動会話の記録、連続追記、同じ保存先でのシーン再開と他項目の保持を確認する</summary>
    /// <returns>Playで確認した保存動作</returns>
    /// <example>TutorialRetryChecks.StartPlayValidationで開始したPlayからrun_scriptで呼ぶ</example>
    public static async Task<string> Run()
    {
        bool oldRun = Application.runInBackground;
        try
        {
            Application.runInBackground = true;
            var root = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameLifetimeScope>().Container;
            var save = root.Resolve<SaveService>();
            Require(TutorialRetryChecks.PlaySave != null && ReferenceEquals(save, TutorialRetryChecks.PlaySave), "一時セーブへ隔離できていない");
            using var pause = root.Resolve<ClockController>().Pause();
            var scope = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameplayDialogueLifetimeScope>();
            var data = (DialogueData)new SerializedObject(scope).FindProperty("_startupDialogue").objectReferenceValue;
            Require(data != null && data.PlayOncePerSave && !string.IsNullOrEmpty(data.SaveId), "起動会話が履歴保存の対象ではない");
            var service = scope.Container.Resolve<DialogueService>();

            // 実際に表示が始まった会話の記録を、保存ファイルから読み直す
            for (int i = 0; i < 240; i++)
            {
                if (service.IsPlaying) service.Advance();
                await UniTask.NextFrame();
                if (!service.IsPlaying && i > 30) break;
            }
            string path = (string)typeof(SaveService).GetField("_savePath", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(save);
            Require(new SaveService(path).HasShownDialogue(data.SaveId), "表示を開始した会話の履歴がファイルへ保存されていない");
            var before = save.LoadSaveData();
            for (int i = 0; i < 50; i++)
            {
                Require(save.MarkDialogueShown("play-history-" + i), "Play中の履歴保存に失敗した");
                await UniTask.NextFrame();
            }
            var reloaded = new SaveService(path).LoadSaveData();
            Require(reloaded.shownDialogueIds.Count == before.shownDialogueIds.Count + 50
                && reloaded.balance == before.balance && reloaded.ownedItems[0].count == before.ownedItems[0].count
                && reloaded.upgradeLevels[0].level == before.upgradeLevels[0].level
                && reloaded.useDefaultAudioSettings == before.useDefaultAudioSettings, "履歴保存で所持品・強化・音量設定が変わった");

            // 同じセーブを使ってCampStageを読み直し、起動会話が再表示されないことを確認する
            Require(await root.Resolve<SceneLoadService>().LoadSceneAsync(AssetDatabase.AssetPathToGUID("Assets/_Project/Scenes/CampStage.unity")),
                "キャンプを再読み込みできない");
            for (int i = 0; i < 30; i++) await UniTask.NextFrame();
            var newScope = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameplayDialogueLifetimeScope>();
            Require(!newScope.Container.Resolve<DialogueService>().IsPlaying && save.HasShownDialogue(data.SaveId),
                "再読み込みで保存済みの会話が再表示された");
            Require(await newScope.Container.Resolve<GameplayDialogueController>().PlayAsync(data) == DialogueResult.Skipped,
                "履歴のある会話をスキップできない");
            string report = "PASS: 一時セーブで実CampStageの起動会話を表示して履歴保存、50件の連続履歴追記、ファイルからの再読込、所持金・魚・強化・既定音量設定の保持、CampStage再読み込み後の会話スキップ\n";
            string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Artifacts", "SaveReplacement");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "PlayValidation.txt"), report);
            return report;
        }
        finally
        {
            Application.runInBackground = oldRun;
            TutorialRetryChecks.FinishPlayValidation();
        }
    }

    /// <summary>満たせなかった保存条件を検証失敗として通知する</summary>
    /// <param name="condition">期待する成立条件</param>
    /// <param name="message">失敗時の説明</param>
    /// <example>Require(saved, "保存できない")</example>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
