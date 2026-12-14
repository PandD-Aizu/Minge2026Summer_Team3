using _Project.Scripts.Core;
using Controller;
using Cysharp.Threading.Tasks;
using GameOver;
using LifetimeScopes;
using SceneLoadServices;
using UnityEditor;
using UnityEngine;
using VContainer;
using VContainer.Unity;

[CustomEditor(typeof(FishingSceneLifetimeScope))]
public class FishingSceneLifetimeScopeEditor : UnityEditor.Editor
{
    private const string FishingStagePath = "Assets/_Project/Scenes/FishingStage.unity";

    /// <summary>通常の設定とPlay中の時間帯・初回夜の確認操作を表示する</summary>
    /// <example>FishingStageのLifetimeScopeをInspectorで選択する</example>
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("時間帯・初回夜の動作確認", EditorStyles.boldLabel);

        var scope = (LifetimeScope)target;
        bool available = Application.isPlaying && scope.Container != null &&
                         scope.Container.TryResolve<GameProgress>(out _);

        using (new EditorGUI.DisabledScope(!available))
        {
            if (GUILayout.Button("朝7:00まで進める")) SetTimeOfDay(scope, TimeOfDay.Day);
            if (GUILayout.Button("夕方17:00まで進める")) SetTimeOfDay(scope, TimeOfDay.Evening);
            if (GUILayout.Button("明け方4:00まで進める")) SetTimeOfDay(scope, TimeOfDay.Dawn);
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("時間帯の切り替えはPlay中のみ有効", MessageType.Info);
        else
            EditorGUILayout.HelpBox("時計も指定時刻まで進む 過ぎた時刻は翌日、同時刻は変更なし", MessageType.Info);

        var canJump = available && scope.Container.TryResolve<TutorialController>(out var tutorial)
            && tutorial.CurrentStep != TutorialStep.RetreatFromFirstNightEncounter
            && scope.Container.TryResolve<SceneLoadService>(out var scenes) && !scenes.IsLoading;

        using (new EditorGUI.DisabledScope(!canJump))
        {
            if (GUILayout.Button("初回の夜釣り直前へ（遭遇確認）"))
                JumpToFirstNightFishingAsync(scope).Forget();
        }

        EditorGUILayout.HelpBox("Play中に釣り場まで移動する 魚影の操作表示が出たらGameビューでJキーを押す", MessageType.Info);

        if (target is FishingSceneLifetimeScope fishingScope)
            DrawEncounterPatternComparison(fishingScope);
    }

    /// <summary>釣り場を読み込み直し、初回のキャストができる岸辺に主人公を配置する</summary>
    /// <param name="scope">確認ボタンを持つCampStageまたはFishingStageのScope</param>
    /// <returns>シーンの読み込みとキャスト前の準備が終わるまでの待機</returns>
    /// <example>Play中に「初回の夜釣り直前へ」を押すと呼ばれる</example>
    private static async UniTask JumpToFirstNightFishingAsync(LifetimeScope scope)
    {
        var scenes = scope.Container.Resolve<SceneLoadService>();
        var sceneGuid = AssetDatabase.AssetPathToGUID(FishingStagePath);
        if (!await scenes.LoadSceneAsync(sceneGuid) || !Application.isPlaying) return;

        var fishingScope = FindAnyObjectByType<FishingSceneLifetimeScope>();
        if (fishingScope == null || fishingScope.Container == null)
        {
            Debug.LogWarning("初回夜の確認に必要なFishingStageのLifetimeScopeが見つかりません");
            return;
        }

        // 到着前の進行は読み込み失敗時にも使えるよう、新しい釣り場で切り替える
        fishingScope.Container.Resolve<TutorialController>().PrepareFirstNightFishingPreview();
        if (fishingScope.Container.TryResolve<GameOverView>(out var screen))
            screen.ClearImmediately();

        using var settings = new SerializedObject(fishingScope);
        var approach = settings.FindProperty("_firstFishApproach").objectReferenceValue as Transform;
        var player = fishingScope.Container.Resolve<PlayerInputReader>();
        if (approach != null && player.TryGetComponent<PlayerMovement>(out var movement))
            movement.TeleportTo(approach);
        else
            Debug.LogWarning("初回夜の確認位置に移動できないため、釣り場の入口から開始します", fishingScope);

        Selection.activeGameObject = fishingScope.gameObject;
    }

    /// <summary>初回遭遇の5パターンを個別にプレビューできるInspectorを表示する</summary>
    /// <param name="scope">遭遇カメラを登録している釣り場Scope</param>
    /// <example>FishingStageのLifetimeScopeをInspectorで選択する</example>
    private static void DrawEncounterPatternComparison(FishingSceneLifetimeScope scope)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("VisionEnemy 初回遭遇の比較", EditorStyles.boldLabel);

        FirstNightEncounterPresentation presentation = null;
        var available = Application.isPlaying && scope.Container != null &&
                        scope.Container.TryResolve(out presentation);
        var canPreview = available && !presentation.IsPlaying;
        using (new EditorGUI.DisabledScope(!canPreview))
        {
            DrawPatternPreview(scope, FirstNightEncounterPattern.SuddenShock,
                "1  突然の恐怖", "敵カメラへ即時カットし、Impulseで画面を揺らして短く驚かせる");
            DrawPatternPreview(scope, FirstNightEncounterPattern.UneasyPresence,
                "2  なんとなく不気味", "プレイヤー視点を残した後、広い画角からゆっくり敵へ視線を移す");
            DrawPatternPreview(scope, FirstNightEncounterPattern.BlinkAndDoubt,
                "3  見間違い", "敵を一瞬だけ見せて戻し、少し間を置いてもう一度見せる");
            DrawPatternPreview(scope, FirstNightEncounterPattern.FalseCalm,
                "4  安心しかけて再注視", "敵を見せた後に通常視点へ戻し、安心しかけたところで再び映す");
            DrawPatternPreview(scope, FirstNightEncounterPattern.DistantWatcher,
                "5  遠くから見られている", "長い静止の後、広い画角で敵と周囲の距離感を見せる");
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("プレビューはPlay中に有効", MessageType.Info);
        else if (!available)
            EditorGUILayout.HelpBox("遭遇演出のカメラ参照が解決できないためプレビューを停止中", MessageType.Warning);
        else if (presentation.IsPlaying)
            EditorGUILayout.HelpBox("演出再生中は次のプレビューを開始できない", MessageType.Info);
    }

    /// <summary>演出名、狙い、再生ボタンを一つの比較カードに表示する</summary>
    /// <param name="scope">遭遇カメラを登録している釣り場Scope</param>
    /// <param name="pattern">ボタンを押したときに再生するパターン</param>
    /// <param name="title">カードの見出し</param>
    /// <param name="description">演出のタイミングと狙い</param>
    /// <example>5つの候補を同じInspectorから試す</example>
    private static void DrawPatternPreview(FishingSceneLifetimeScope scope,
        FirstNightEncounterPattern pattern, string title, string description)
    {
        EditorGUILayout.BeginVertical("box");
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        EditorGUILayout.LabelField(description, EditorStyles.wordWrappedMiniLabel);

        if (GUILayout.Button("この演出をプレビュー"))
            PreviewEncounterPattern(scope, pattern);

        EditorGUILayout.EndVertical();
    }

    /// <summary>現在の釣り場で指定パターンだけを再生する</summary>
    /// <param name="scope">遭遇カメラを登録している釣り場Scope</param>
    /// <param name="pattern">再生する恐怖演出</param>
    /// <example>比較カードのプレビューボタンから呼ぶ</example>
    private static void PreviewEncounterPattern(FishingSceneLifetimeScope scope,
        FirstNightEncounterPattern pattern)
    {
        if (scope.Container == null ||
            !scope.Container.TryResolve<FirstNightEncounterPresentation>(out var presentation)) return;

        presentation.PlayAsync(pattern, scope.destroyCancellationToken, false).Forget();
    }

    /// <summary>共有の時計を指定時間帯の開始時刻まで進め、表示と敵の時間帯を一致させる</summary>
    /// <param name="scope">FishingStageのLifetimeScope</param>
    /// <param name="timeOfDay">切り替え先の時間帯</param>
    /// <example>Inspectorの朝・夕方・明け方ボタンから呼ぶ</example>
    private static void SetTimeOfDay(LifetimeScope scope, TimeOfDay timeOfDay)
    {
        if (!scope.Container.TryResolve<GameProgress>(out var progress)) return;

        progress.AdvanceToTimeOfDay(timeOfDay);
    }
}

/// <summary>キャンプでも釣り場と同じ確認ボタンを表示する</summary>
[CustomEditor(typeof(CampStageLifetimeScope))]
public sealed class CampStageLifetimeScopeEditor : FishingSceneLifetimeScopeEditor
{
}
