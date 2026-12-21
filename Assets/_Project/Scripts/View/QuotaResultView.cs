using System;
using System.Threading;
using Controller;
using Cysharp.Threading.Tasks;
using Dialogue;
using FMODServices;
using FMODUnity;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;

namespace Quota
{
    /// <summary>期限の朝に暗転し、固定したノルマ判定を確認する画面を表示する</summary>
    public sealed class QuotaResultView : MonoBehaviour
    {
        [SerializeField] private GameObject _panel;
        [SerializeField] private UnityEngine.UI.Image _black;
        [SerializeField] private GameObject _resultWindow;
        [SerializeField] private TMP_Text _status;
        [SerializeField] private TMP_Text _details;
        [SerializeField] private UnityEngine.UI.Button _continue;
        [SerializeField] private DialogueUIView _dialogueView;
        [SerializeField] private TMP_Text _dialogueText;
        [SerializeField] private DialogueData _successDialogue;
        [SerializeField] private DialogueData _failureDialogue;
        [SerializeField] private EventReference _endingWhistle;
        [SerializeField, Tooltip("FMODの汽笛が未登録の間に使う仮音源")]
        private AudioClip _endingWhistleFallback;
        [SerializeField] private GameObject _gameOverWindow;
        [SerializeField, Min(0f)] private float _fadeDuration = 0.35f;
        [SerializeField, Min(0f)] private float _retryDelay = 2f;
        private QuotaPresenter _quota;
        private ClockController _clock;
        private Input.MenuInputService _menu;
        private PlayerInputAction _actions;
        private IDisposable _clockPause;
        private QuotaResult _pendingResult;
        private bool _pending;
        private bool _open;
        private bool _ready;
        private bool _waitForKeyRelease;
        private bool _playerWasEnabled;
        private bool _miniGameWasEnabled;
        private float _timeScaleBefore;
        private float _fadeElapsed;
        private int _readyFrame;
        private DialogueService _dialogue;
        private FMODSEService _se;
        private FMODVCAService _volume;
        private DialoguePresenter _dialoguePresenter;
        private CancellationTokenSource _dialogueCancellation;
        private bool _dialogueStarted;
        private bool _glitchActive;
        private bool _gameOver;
        private TutorialRetryController _retry;
        private WeeklyRetryController _weeklyRetry;
        private float _gameOverElapsed;
        private bool _retrying;
        private bool _retryFailed;
        private int _displayVersion;
        private TMP_Text _continueLabel;
        private string _defaultContinueText;
        public bool IsShowingResult => _open && _ready;
        public bool IsShowingGameOver => _open && _gameOver;
        public bool IsShowingEnding => IsShowingResult && _pendingResult.Succeeded && _pendingResult.IsFinalWeek;

        /// <summary>共有の判定通知と、表示中の時計・入力停止を接続する</summary>
        /// <param name="quota">期限の判定通知元</param>
        /// <param name="clock">自然進行の停止要求先</param>
        /// <param name="menu">ほかのメニューとの排他制御</param>
        /// <param name="actions">シーン間で共有する入力マップ</param>
        /// <param name="se">既存のDialogue送りの決定音</param>
        /// <param name="retry">練習ノルマ失敗後の夜釣り開始状態への巻き戻し</param>
        /// <param name="weeklyRetry">本編ノルマ失敗後の週初め状態への巻き戻し</param>
        /// <example>Rootの結果Canvasを生成したときにVContainerが注入する</example>
        [Inject]
        public void Construct(QuotaPresenter quota, ClockController clock,
            Input.MenuInputService menu, PlayerInputAction actions, FMODSEService se, FMODVCAService volume,
            TutorialRetryController retry, WeeklyRetryController weeklyRetry)
        {
            _quota = quota;
            _clock = clock;
            _menu = menu;
            _actions = actions;
            _retry = retry;
            _weeklyRetry = weeklyRetry;
            _se = se;
            _volume = volume;

            // シーン会話と分け、釣り場や時間停止中でも同じDialogueを使う
            _dialogue = new DialogueService();
            _dialoguePresenter = new DialoguePresenter(_dialogueView, _dialogue, se);
            _dialoguePresenter.Initialize();
            _dialogue.CurrentLine.Subscribe(line =>
            {
                if (line != null && !_pendingResult.IsFinalWeek) _dialogueView.SetName("ラジオ");
                _glitchActive = line != null && !_pendingResult.Succeeded
                    && ReferenceEquals(line, _failureDialogue.GetLine(_failureDialogue.Count - 1));
            }).AddTo(this);
            quota.Results.Subscribe(result =>
            {
                _pendingResult = result;
                _pending = true;
                if (isActiveAndEnabled) _clockPause ??= _clock.Pause();
            }).AddTo(this);
        }

        /// <summary>確認ボタンを接続し、初期表示を隠す</summary>
        /// <example>結果Canvasの生成時にUnityが呼ぶ</example>
        private void Awake()
        {
            _continueLabel = _continue.GetComponentInChildren<TMP_Text>(true);
            _defaultContinueText = _continueLabel != null ? _continueLabel.text : string.Empty;
            _continue.onClick.AddListener(Continue);
            _panel.SetActive(false);
            _gameOverWindow.SetActive(false);
        }

        /// <summary>他メニューの終了後に暗転し、確認画面のJ入力を処理する</summary>
        /// <example>焚火で期限を越した場合も、焚火が閉じてから表示する</example>
        private void Update()
        {
            if (!_open)
            {
                if (_pending && _menu != null && _menu.TryAcquire(this)) Open();
                return;
            }

            // GAME OVERを読める時間を置き、停止したまま保存点へ戻す
            if (_gameOver)
            {
                if (_retrying) return;
                _gameOverElapsed += Time.unscaledDeltaTime;
                if ((!_retryFailed && _gameOverElapsed >= _retryDelay)
                    || (_retryFailed && Keyboard.current?.jKey.wasPressedThisFrame == true))
                    RestartNightFishingAsync().Forget();
                return;
            }

            if (!_ready)
            {
                if (_dialogueStarted) return;
                _fadeElapsed += Time.unscaledDeltaTime;
                float alpha = _fadeDuration <= 0f ? 1f : Mathf.Clamp01(_fadeElapsed / _fadeDuration);
                _black.color = new Color(0, 0, 0, alpha);
                if (alpha < 1f) return;

                _Project.Scripts.Fishing.AkaEiCatchPresentation.ReleaseAtBlack();

                _dialogueStarted = true;
                if (_pendingResult.Succeeded && _pendingResult.IsFinalWeek)
                {
                    PlayEndingWhistle();
                    _dialogueCancellation = new CancellationTokenSource();
                    PlayEndingDialogueAsync(_dialogueCancellation.Token).Forget();
                    return;
                }
                _dialogueCancellation = new CancellationTokenSource();
                PlayResultDialogueAsync(_dialogueCancellation.Token).Forget();
                return;
            }

            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (_waitForKeyRelease)
            {
                if (!keyboard.jKey.isPressed) _waitForKeyRelease = false;
                return;
            }
            if (keyboard.jKey.wasPressedThisFrame) Continue();
        }

        /// <summary>暗転後に汽笛を一度再生する</summary>
        private void PlayEndingWhistle()
        {
            if (!_endingWhistle.IsNull)
            {
                _se.PlayOneShot(_endingWhistle);
                return;
            }
            if (_endingWhistleFallback == null) return;
            var source = GetComponent<AudioSource>();
            if (source == null) source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.PlayOneShot(_endingWhistleFallback, _volume.GetMasterVolume() * _volume.GetSeVolume());
        }

        /// <summary>汽笛のあとに主人公の台詞を再生してクリア画面へ進む</summary>
        /// <param name="cancellation">結果画面の中断トークン</param>
        /// <returns>会話とクリア表示の完了までの待機</returns><example>最終週の暗転後に呼ぶ</example>
        private async UniTask PlayEndingDialogueAsync(CancellationToken cancellation)
        {
            try
            {
                await UniTask.Delay(1500, ignoreTimeScale: true, cancellationToken: cancellation);
                var data = _quota.CurrentQuota.Value?.EndingDialogue;
                if (data != null) await _dialogue.PlayAsync(data, cancellation);
                if (!cancellation.IsCancellationRequested && _open) ShowSuccess(true);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }

        /// <summary>暗転後にラジオの確認と判定台詞を読み、達成画面かGAME OVERへ進む</summary>
        /// <param name="cancellation">表示を閉じた場合の会話中断</param>
        /// <returns>会話をすべて読み終えて次の画面へ進むまでの待機</returns>
        /// <example>暗転完了時に一度だけ呼ぶ</example>
        private async UniTask PlayResultDialogueAsync(CancellationToken cancellation)
        {
            try
            {
                var data = _pendingResult.Succeeded ? _successDialogue : _failureDialogue;
                var result = await _dialogue.PlayAsync(data, cancellation);
                if (cancellation.IsCancellationRequested || !_open || result != DialogueResult.Completed) return;

                if (!_pendingResult.Succeeded)
                {
                    _gameOver = true;
                    _gameOverElapsed = 0f;
                    _gameOverWindow.SetActive(true);
                    return;
                }

                // 4週目の達成だけを結末として表示し、探索へ操作を戻さない
                ShowSuccess(_pendingResult.IsFinalWeek);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // 外部非表示やRoot破棄では、次の画面を開かず停止解除へ任せる
            }
        }

        /// <summary>通常達成または最終達成の画面を表示する</summary>
        /// <param name="ending">最終ノルマの達成ならtrue</param>
        private void ShowSuccess(bool ending)
        {
            _status.text = ending ? "ゲームクリア" : "ノルマ達成";
            _status.color = new Color(0.18f, 0.34f, 0.13f);
            _details.text = ending
                ? "4週間のノルマをすべて達成した\nこれにて契約終了\n遊んでくれてありがとう"
                : $"{_pendingResult.Goal}\n{_pendingResult.Current} / {_pendingResult.Target}\n期限の朝7:00を迎えました";
            if (_continueLabel != null && ending) _continueLabel.text = "ゲームを終了";
            _resultWindow.SetActive(true);
            _ready = true;
            _readyFrame = Time.frameCount;
            _waitForKeyRelease = Keyboard.current?.jKey.isPressed ?? false;
            _continue.Select();
        }

        /// <summary>GAME OVERの停止を保持して復元し、キャンプの生成後に帰還会話へ操作を渡す</summary>
        /// <returns>復元と再読み込み、または再試行案内の表示まで待つUniTask</returns>
        /// <example>GAME OVERの表示から2秒後に一度だけ呼ぶ</example>
        private async UniTask RestartNightFishingAsync()
        {
            if (_retrying || !_open) return;
            _retrying = true;
            int displayVersion = _displayVersion;
            bool restarted = false;
            try
            {
                restarted = _pendingResult.Week > 0
                    ? await _weeklyRetry.RestartAsync()
                    : await _retry.RestartAsync();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            if (this == null || !_open || displayVersion != _displayVersion) return;
            _retrying = false;
            if (restarted)
            {
                // 再生成した主人公へ、失敗時のミニゲーム入力を持ち越さない
                _playerWasEnabled = true;
                _miniGameWasEnabled = false;
                _actions.Disable();
                _pending = false;
                Close();
                return;
            }

            // 保存や読み込みに失敗したときはプレイを再開せず、確認で再試行できるようにする
            _retryFailed = true;
            _gameOverWindow.SetActive(false);
            _status.text = "再開できませんでした";
            _status.color = new Color(0.58f, 0.16f, 0.1f);
            _details.text = "もう一度確認してネ";
            _resultWindow.SetActive(true);
            string retryError = _pendingResult.Week > 0 ? _weeklyRetry.LastError : _retry.LastError;
            Debug.LogWarning(retryError ?? "ノルマ失敗後の再開に失敗した");
        }

        /// <summary>失敗時の最後の台詞だけ、停止中も文字ごとの位置・形・色を乱す</summary>
        /// <example>結合文字に依存せず、既存日本語フォントで壊れた表示にする</example>
        private void LateUpdate()
        {
            if (!_glitchActive || !_dialogueText.isActiveAndEnabled) return;
            _dialogueText.ForceMeshUpdate();
            var info = _dialogueText.textInfo;
            float tick = Mathf.Floor(Time.unscaledTime * 14f);
            for (int i = 0; i < info.characterCount; i++)
            {
                var character = info.characterInfo[i];
                if (!character.isVisible) continue;
                var mesh = info.meshInfo[character.materialReferenceIndex];
                float noise = Mathf.Sin(i * 12.9898f + tick * 7.233f);
                var offset = new Vector3(noise * 3f, noise * 8f, 0f);
                for (int corner = 0; corner < 4; corner++)
                {
                    int vertex = character.vertexIndex + corner;
                    mesh.vertices[vertex] += offset;
                    if (i % 3 == 0) mesh.vertices[vertex].x += corner < 2 ? -3f : 3f;
                    mesh.colors32[vertex] = new Color32((byte)(140 + noise * 20), 24, 32, 255);
                }
            }
            _dialogueText.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices | TMP_VertexDataUpdateFlags.Colors32);
        }

        /// <summary>入力マップと通常時間の状態を保存し、停止中でも進む暗転を開始する</summary>
        /// <example>入力所有権を取得できたフレームに呼ぶ</example>
        private void Open()
        {
            _displayVersion++;
            _open = true;
            _ready = false;
            _dialogueStarted = false;
            _gameOver = false;
            _retrying = false;
            _retryFailed = false;
            if (_continueLabel != null) _continueLabel.text = _defaultContinueText;
            _fadeElapsed = 0f;
            _clockPause ??= _clock.Pause();
            _timeScaleBefore = Time.timeScale;
            _playerWasEnabled = _actions.Player.enabled;
            _miniGameWasEnabled = _actions.MiniGame.enabled;
            _actions.Disable();
            Time.timeScale = 0f;
            _black.color = Color.clear;
            _resultWindow.SetActive(false);
            _gameOverWindow.SetActive(false);
            _panel.SetActive(true);
        }

        /// <summary>表示が完成した後の確認操作で閉じ、次のノルマ発行を許可する</summary>
        /// <example>Jキーまたは確認ボタンから呼ぶ</example>
        private void Continue()
        {
            if (_gameOver && _retryFailed && !_retrying)
            {
                RestartNightFishingAsync().Forget();
                return;
            }
            if (!_open || !_ready || Time.frameCount == _readyFrame) return;

            if (IsShowingEnding)
            {
                QuitGame();
                return;
            }

            _pending = false;
            Close();
            _quota.AcknowledgeResult();
        }

        /// <summary>結末の確認後にアプリを終了し、EditorではPlayを止める</summary>
        /// <example>契約終了画面のJキーまたは終了ボタンから呼ぶ</example>
        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>表示前の時間倍率と入力マップを戻し、自分の停止と所有権を解放する</summary>
        /// <example>確認・無効化・破棄時に呼び、未確認の結果は再表示できるよう残す</example>
        private void Close()
        {
            _displayVersion++;
            // 会話の継続が、閉じた画面へ結果を表示しないよう先に中断する
            _dialogueCancellation?.Cancel();
            _dialogueCancellation?.Dispose();
            _dialogueCancellation = null;
            _dialogue?.CancelDialogue();
            _glitchActive = false;
            if (_open)
            {
                _open = false;
                _ready = false;
                _gameOver = false;
                _panel.SetActive(false);
                Time.timeScale = _timeScaleBefore;
                if (_playerWasEnabled) _actions.Player.Enable();
                if (_miniGameWasEnabled) _actions.MiniGame.Enable();
            }
            _clockPause?.Dispose();
            _clockPause = null;
            _menu?.Release(this);
        }

        /// <summary>外部から無効化された場合も操作停止を残さない</summary>
        /// <example>親Canvasを無効化したときにUnityが呼ぶ</example>
        private void OnDisable() => Close();

        /// <summary>ボタン通知と自分の操作停止を破棄時に解放する</summary>
        /// <example>Rootの破棄時にUnityが呼ぶ</example>
        private void OnDestroy()
        {
            if (_continue != null) _continue.onClick.RemoveListener(Continue);
            Close();
            _dialoguePresenter?.Dispose();
            _dialogue?.Dispose();
        }
    }
}
