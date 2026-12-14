using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using Dialogue;
using SaveSettings;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using VContainer;

/// <summary>一時セーブの実CampStageで薪の描画と既存のJ操作を確認する</summary>
public static class CheckCampfire
{
    /// <summary>モデルの接地・材質・接近判定・メニュー開閉を確認し、実ゲーム画面を保存する</summary>
    /// <returns>すべての条件を満たした場合の検証結果</returns>
    /// <example>TutorialRetryChecks.StartPlayValidationの後にrun_scriptで実行する</example>
    public static async Task<string> Run()
    {
        var oldEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
        var oldBackground = InputSystem.settings.backgroundBehavior;
        bool oldRun = Application.runInBackground;
        try
        {
            Application.runInBackground = true;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.EnableDevice(Keyboard.current);
            var root = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameLifetimeScope>();
            var container = root.Container;
            Require(TutorialRetryChecks.PlaySave != null
                && ReferenceEquals(container.Resolve<SaveService>(), TutorialRetryChecks.PlaySave), "検証専用の保存先を確認できない");
            var dialogue = UnityEngine.Object.FindAnyObjectByType<LifetimeScopes.GameplayDialogueLifetimeScope>()
                .Container.Resolve<DialogueService>();
            var player = UnityEngine.Object.FindAnyObjectByType<PlayerInputReader>();
            for (int i = 0; i < 400; i++)
            {
                if (dialogue.IsPlaying) dialogue.Advance();
                if (!dialogue.IsPlaying && !player.IsGameplayInputBlocked) break;
                await UniTask.NextFrame();
            }

            var campfire = UnityEngine.Object.FindObjectsByType<Transform>()
                .Single(t => t.name == "Campfire" && t.gameObject.scene == player.gameObject.scene);
            var visual = campfire.Find("FirewoodVisual");
            Require(visual != null && campfire.Find("CampfireCube") == null, "仮Cubeの差し替えが反映されていない");
            var renderer = visual.GetComponentInChildren<MeshRenderer>();
            var ground = Physics.RaycastAll(campfire.position + Vector3.up * 3, Vector3.down, 6,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderByDescending(h => h.point.y).First();
            Require(renderer.sharedMaterial.shader.name == "Universal Render Pipeline/Lit"
                && Mathf.Abs(renderer.bounds.min.y - ground.point.y) < .02f, "材質または実際の地表への接地に問題がある");
            var connector = campfire.GetComponentInChildren<_Project.Scripts.InteractableObject.InteractableConnector>();
            Require(Mathf.Approximately(connector.GetComponent<SphereCollider>().radius, 2f), "操作範囲が変化した");
            var controller = player.GetComponent<CharacterController>();
            controller.enabled = false;
            player.transform.position = campfire.position + new Vector3(1.35f, .08f, 0);
            controller.enabled = true;
            Physics.SyncTransforms();
            await Frames(60);
            Require(connector.IsPlayerNearby && player.CanStartGameplayAction, "薪へ接近して操作できない");
            string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Artifacts/Campfire");
            Directory.CreateDirectory(directory);
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, "Campfire_InGame.png"));
            await Frames(3);
            var progress = container.Resolve<GameProgress>();
            float seconds = progress.GameSeconds.CurrentValue;
            await Press(Key.J);
            var view = UnityEngine.Object.FindAnyObjectByType<Campfire.CampfireView>();
            Require(view.IsVisible && !player.CanStartGameplayAction, "Jで焚火の休憩メニューを開けない");
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, "Campfire_Interact.png"));
            await Frames(3);
            await Press(Key.Escape);
            Require(!view.IsVisible && player.CanStartGameplayAction && progress.GameSeconds.CurrentValue == seconds
                && container.Resolve<ClockController>().IsPaused, "取消後の操作か朝の時計停止が変化した");
            return "PASS: 実CampStageの薪モデル・URP材質・接地、接近範囲2m維持、Jで休憩先表示、Esc取消、入力復帰、時刻不変、朝の停止維持";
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

    /// <summary>押下と解放を複数フレームに分けて実入力を送る</summary>
    private static async Task Press(Key key)
    {
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
        await Frames(3);
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        await Frames(3);
    }

    /// <summary>指定したフレーム数だけゲームの更新を待つ</summary>
    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await UniTask.NextFrame();
    }

    /// <summary>満たせなかった条件を検証結果へ通知する</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
