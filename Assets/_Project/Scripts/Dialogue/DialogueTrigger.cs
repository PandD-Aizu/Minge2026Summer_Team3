using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.InteractableObject;
using Controller;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;
using VContainer;
using GameOver;

namespace Dialogue
{
    /// <summary>接近中のインタラクトから条件付き会話または通常会話を呼び出す</summary>
    public sealed class DialogueTrigger : MonoBehaviour
    {
        [Serializable]
        private sealed class RadioDialogueEntry
        {
            [SerializeField] private TutorialStep _requiredTutorialStep = TutorialStep.None;
            [SerializeField] private StoryFlag _requiredStoryFlag = StoryFlag.None;
            [SerializeField] private DialogueData _dialogue;
            [SerializeField] private bool _advanceTutorialOnComplete;
            [SerializeField] private StoryFlag _storyFlagOnComplete = StoryFlag.None;

            public TutorialStep? RequiredTutorialStep => _requiredTutorialStep == TutorialStep.None
                ? null : _requiredTutorialStep;
            public StoryFlag? RequiredStoryFlag => _requiredStoryFlag == StoryFlag.None
                ? null : _requiredStoryFlag;
            public DialogueData Dialogue => _dialogue;
            public bool AdvanceTutorialOnComplete => _advanceTutorialOnComplete;
            public StoryFlag? StoryFlagOnComplete => _storyFlagOnComplete == StoryFlag.None
                ? null : _storyFlagOnComplete;

            /// <summary>実行時に追加するラジオ会話イベントを作る</summary>
            /// <param name="requiredStep">会話の再生条件にする段階</param>
            /// <param name="dialogue">条件達成後に再生する会話</param>
            /// <param name="advanceTutorialOnComplete">会話完了時にラジオ接触の段階遷移を行う場合はtrue</param>
            /// <example>AppendTutorialEventから呼ぶ</example>
            public RadioDialogueEntry(TutorialStep requiredStep, DialogueData dialogue,
                bool advanceTutorialOnComplete)
            {
                _requiredTutorialStep = requiredStep;
                _requiredStoryFlag = StoryFlag.None;
                _dialogue = dialogue;
                _advanceTutorialOnComplete = advanceTutorialOnComplete;
                _storyFlagOnComplete = StoryFlag.None;
            }
        }

        [SerializeField, Tooltip("条件を満たしたときに優先して再生する会話。上から順に確認")]
        private RadioDialogueEntry[] _eventDialogues = Array.Empty<RadioDialogueEntry>();
        [SerializeField, Tooltip("再生できるイベント会話がないときにランダム再生する会話")]
        private DialogueData[] _randomDialogues = Array.Empty<DialogueData>();
        [SerializeField] private InteractableConnector _connector;
        [SerializeField, Tooltip("朝の時計を開始するラジオの場合だけ有効")]
        private bool _startsMorningClock;
        [SerializeField, Tooltip("通常の朝に繰り返し再生するラジオ会話")]
        private DialogueData _morningDialogue;
        [SerializeField, HideInInspector] private DialogueData _dialogue;
        [SerializeField, HideInInspector] private bool _playOnce;

        [SerializeField, Tooltip("この対象との会話中に使うカメラ 未設定なら切り替えない")]
        private CameraZoom _conversationCamera;

        [Header("会話開始時のプレイヤー位置調整")]
        [SerializeField, Tooltip("会話時にプレイヤーが立つ位置と向き")]
        private Transform _talkPosition;

        [SerializeField, Tooltip("位置調整するプレイヤー")]
        private PlayerMovement _playerMovement;

        private GameOverView _fade;

        private GameplayDialogueController _controller;
        private TutorialController _tutorialController;
        private IDisposable _subscription;
        private CancellationTokenSource _playCancellation;
        private readonly HashSet<int> _completedEventIndices = new();
        private readonly HashSet<int> _skippedRandomIndices = new();
        private int _lastRandomIndex = -1;
        private bool _legacyCompleted;
        private TutorialGuideController _tutorialGuideController;
        private DayStartController _dayStart;
        private Quota.QuotaPresenter _quota;
        private _Project.Scripts.Core.GameProgress _progress;

        /// <summary>チュートリアル段階に対応するラジオ会話を一度だけ追加する</summary>
        /// <param name="requiredStep">会話の再生条件にする段階</param>
        /// <param name="dialogue">条件達成後に再生する会話</param>
        /// <param name="advanceTutorialOnComplete">会話完了時に段階を進める場合はtrue</param>
        /// <example>GameplayDialogueLifetimeScopeの構築時に報告と再出発の会話を登録する</example>
        public void AppendTutorialEvent(TutorialStep requiredStep, DialogueData dialogue,
            bool advanceTutorialOnComplete)
        {
            if (dialogue == null) return;

            if (_eventDialogues != null)
            {
                foreach (var entry in _eventDialogues)
                {
                    if (entry != null && entry.RequiredTutorialStep == requiredStep
                        && entry.Dialogue == dialogue)
                        return;
                }
            }

            var entries = _eventDialogues ?? Array.Empty<RadioDialogueEntry>();
            Array.Resize(ref entries, entries.Length + 1);
            entries[entries.Length - 1] = new RadioDialogueEntry(requiredStep, dialogue,
                advanceTutorialOnComplete);
            _eventDialogues = entries;
        }

        /// <summary>未消化のイベントまたは朝のラジオ確認があり、会話を再生していないかを返す</summary>
        public bool HasAvailableEvent => isActiveAndEnabled && _playCancellation == null
            && (FindAvailableEventIndex() >= 0 || (_startsMorningClock && _dayStart?.NeedsMorningRadio == true));

        /// <summary>会話開始と接近演出で共通のイベント条件を評価する</summary>
        /// <returns>最初の再生可能なイベント番号、候補がなければ-1</returns>
        private int FindAvailableEventIndex()
        {
            if (_tutorialController == null) return -1;
            for (int i = 0; i < _eventDialogues.Length; i++)
            {
                var entry = _eventDialogues[i];
                if (entry == null || entry.Dialogue == null || _completedEventIndices.Contains(i)) continue;
                if (_tutorialController.CanPlayRadioDialogue(entry.RequiredTutorialStep, entry.RequiredStoryFlag))
                    return i;
            }
            return -1;
        }

        /// <summary>会話再生、チュートリアル判定、入力を接続する</summary>
        /// <param name="controller">会話と操作制限を担当するController</param>
        /// <param name="tutorialController">イベント条件とチュートリアル進行を担当するController</param>
        /// <param name="input">このシーンの主人公入力</param>
        /// <param name="resolver">任意の操作案内を取得する、このシーンの依存解決先</param>
        /// <example>GameplayDialogueLifetimeScopeのTriggersに登録する</example>
        [Inject]
        public void Construct(GameplayDialogueController controller, TutorialController tutorialController, PlayerInputReader input, IObjectResolver resolver)
        {
            _controller = controller;
            _tutorialController = tutorialController;
            // 操作案内を配置しない通常シーンでは未登録を許容する
            resolver.TryResolve(out _tutorialGuideController);
            resolver.TryResolve(out _dayStart);
            resolver.TryResolve(out _quota);
            resolver.TryResolve(out _progress);

            _subscription?.Dispose();

            _subscription = input.OnInteractPressed
                .Where(_ => isActiveAndEnabled &&
                            _connector != null &&
                            _connector.IsPlayerNearby &&
                            input.CanStartGameplayAction)
                .Subscribe(_ => PlayAsync().Forget());

            resolver.TryResolve(out _fade);
        }

        /// <summary>イベント会話、通常会話、旧形式の会話の順に再生候補を探す</summary>
        /// <returns>会話の終了または開始拒否まで待つUniTask</returns>
        /// <example>接近中のインタラクト入力から呼ぶ</example>
        private async UniTask PlayAsync()
        {
            if (_playCancellation != null) return;

            var cancellation = new CancellationTokenSource();
            _playCancellation = cancellation;
            try
            {
                // 4週目初日の朝は専用の案内を先に再生する
                var finalIntro = _quota?.CurrentQuota.Value?.FirstDayRadio;
                if (_startsMorningClock && _dayStart?.NeedsMorningRadio == true
                    && _progress != null && _progress.CurrentDay.CurrentValue == 22 && finalIntro != null)
                {
                    await PlayDialogueAsync(finalIntro, cancellation.Token);
                    return;
                }
                if (await TryPlayEventDialogue(cancellation.Token)) return;

                // セーブ済みの会話履歴にかかわらず、毎朝の確認は繰り返せる
                if (_startsMorningClock && _dayStart?.NeedsMorningRadio == true && _morningDialogue != null)
                {
                    await PlayDialogueAsync(_morningDialogue, cancellation.Token);
                    return;
                }

                if (_randomDialogues.Length > 0)
                {
                    await PlayRandomDialogue(cancellation.Token);
                    return;
                }

                if (_dialogue == null || (_playOnce && _legacyCompleted)) return;

                var result = await PlayDialogueAsync(_dialogue, cancellation.Token);
                if (result == DialogueResult.Completed) _legacyCompleted = true;
            }
            finally
            {
                _playCancellation = null;
                cancellation.Dispose();
            }
        }

        /// <summary>条件に合う最初のイベント会話を再生し、終了後の進行を通知する</summary>
        /// <param name="cancellationToken">対象の無効化に伴う中断トークン</param>
        /// <returns>イベント会話を選んだ場合はtrue</returns>
        /// <example>ラジオに話しかけたときにPlayAsyncから呼ぶ</example>
        private async UniTask<bool> TryPlayEventDialogue(CancellationToken cancellationToken)
        {
            int i = FindAvailableEventIndex();
            if (i >= 0)
            {
                var entry = _eventDialogues[i];

                var result = await PlayDialogueAsync(entry.Dialogue, cancellationToken);
                if (result == DialogueResult.Completed || result == DialogueResult.Skipped)
                {
                    _completedEventIndices.Add(i);
                    _tutorialController.NotifyRadioDialogueCompleted(entry.AdvanceTutorialOnComplete,
                        entry.StoryFlagOnComplete);
                }

                return true;
            }

            return false;
        }

        /// <summary>直前と同じ会話を避けて通常会話をランダム再生する</summary>
        /// <param name="cancellationToken">対象の無効化に伴う中断トークン</param>
        /// <returns>選んだ会話の終了まで待つUniTask</returns>
        /// <example>条件に合うイベント会話がない場合に呼ぶ</example>
        private async UniTask PlayRandomDialogue(CancellationToken cancellationToken)
        {
            var candidates = new List<int>();
            for (var i = 0; i < _randomDialogues.Length; i++)
            {
                if (_randomDialogues[i] == null || _skippedRandomIndices.Contains(i)) continue;
                candidates.Add(i);
            }

            if (candidates.Count == 0) return;

            if (candidates.Count > 1) candidates.Remove(_lastRandomIndex);

            var selectedIndex = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            _lastRandomIndex = selectedIndex;
            var result = await PlayDialogueAsync(_randomDialogues[selectedIndex], cancellationToken);
            if (result == DialogueResult.Skipped) _skippedRandomIndices.Add(selectedIndex);
        }

        /// <summary>選んだ会話の開始と終了にカメラ切り替えを接続する</summary>
        /// <param name="data">再生する会話データ</param>
        /// <param name="cancellationToken">対象の無効化に伴う中断トークン</param>
        /// <returns>会話の終了結果</returns>
        /// <example>イベント会話とランダム会話の両方から呼ぶ</example>

        private async UniTask<DialogueResult> PlayDialogueAsync(
            DialogueData data,
            CancellationToken cancellationToken)
        {
            var zoomStarted = false;
            var fadeStarted = false;
            int morningId = _dayStart?.MorningId ?? 0;
            var playbackResult = DialogueResult.Rejected;

            try
            {
                playbackResult = await _controller.PlayAsync(
                    data,
                    cancellationToken,

                    // 会話が実際に始まったときの処理
                    onStarted: () =>
                    {
                        // 初回ラジオ会話が始まったら操作案内を終了
                        if (_tutorialController.CurrentStep == TutorialStep.TalkToRadioFirst)
                        {
                            _tutorialGuideController?.EndGuide();
                        }
                    },

                    // 会話開始前の演出
                    beforeStarted: async token =>
                    {
                        // 画面を暗転
                        if (_fade != null)
                        {
                            fadeStarted = true;
                            await _fade.FadeToBlackAsync(token);
                        }

                        token.ThrowIfCancellationRequested();

                        // プレイヤーの位置と向きを調整
                        if (_talkPosition != null && _playerMovement != null)
                        {
                            // プレイヤーを指定位置に移動
                            _playerMovement.TeleportTo(_talkPosition);

                            // 立ち絵を後ろ向きに変更
                            _playerMovement.FaceBack();
                        }
                        else
                        {
                            Debug.LogWarning(
                                "ラジオのTalkPositionまたはPlayerMovementが未設定です");
                        }

                        token.ThrowIfCancellationRequested();

                        // カメラ切り替え
                        if (_conversationCamera != null &&
                            _conversationCamera.isActiveAndEnabled)
                        {
                            _conversationCamera.SetZoom(true);
                            zoomStarted = true;
                        }

                        // 画面を明るく戻す
                        if (_fade != null)
                        {
                            await _fade.FadeToWhiteAsync(token);
                        }
                    }
                );
            }
            finally
            {
                // カメラを通常状態に戻す
                if (zoomStarted && _conversationCamera != null)
                {
                    _conversationCamera.SetZoom(false);
                }

                // 中断時も暗転状態を残さない
                if (fadeStarted && _fade != null)
                {
                    _fade.ClearImmediately();
                }
            }

            if (_startsMorningClock && playbackResult is DialogueResult.Completed or DialogueResult.Skipped)
                _dayStart?.TryStartDay(morningId);
            return playbackResult;
        }


        /// <summary>対象が無効になったら、その対象が開始した会話を中断する</summary>
        /// <example>イベント対象を非表示にした場合にUnityが呼ぶ</example>
        private void OnDisable() => _playCancellation?.Cancel();

        /// <summary>破棄時に入力の購読を解放する</summary>
        /// <example>シーンのアンロード時にUnityが呼ぶ</example>
        private void OnDestroy() => _subscription?.Dispose();
    }
}
