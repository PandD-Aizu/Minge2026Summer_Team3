
using Cysharp.Threading.Tasks;
using FMODServices;
using FMODSettings;
using Input;
using PauseMenu;
using R3;
using SaveSettings;
using SceneLoadServices;
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VContainer.Unity;

namespace Presentation
{
    /// <summary>
    /// ポーズメニュー、音量調節、操作説明、タイトル帰還を管理する
    /// </summary>
    public sealed class PauseMenuPresenter :
        IInitializable, ITickable, IDisposable
    {
        private readonly PauseMenuView _view;
        private readonly PlayerInputReader _playerInput;
        private readonly PlayerInputAction _actions;
        private readonly MenuInputService _menuInput;
        private readonly SceneLoadService _sceneLoader;

        // FMOD音量関連
        private readonly FMODVCAService _vcaService;
        private readonly FMODAudioInitializer _initializer;
        private readonly SaveService _saveService;
        private readonly GameSaveCoordinator _gameSave;

        private readonly CompositeDisposable _subscriptions = new();

        private IDisposable _inputBlock;

        private float _timeScaleBeforePause;

        private const float VolumeStep = 0.05f;

        private bool _isOpen;
        private bool _isLoading;
        private bool _isDisposed;
        private bool _isInitialized;
        private bool _audioReady;

        /// <summary>
        /// ポーズ画面と各種サービスを受け取る
        /// </summary>
        public PauseMenuPresenter(
            PauseMenuView view,
            PlayerInputReader playerInput,
            PlayerInputAction actions,
            MenuInputService menuInput,
            SceneLoadService sceneLoader,
            FMODVCAService vcaService,
            FMODAudioInitializer initializer,
            SaveService saveService,
            GameSaveCoordinator gameSave = null)
        {
            _view = view;
            _playerInput = playerInput;
            _actions = actions;
            _menuInput = menuInput;
            _sceneLoader = sceneLoader;

            _vcaService = vcaService;
            _initializer = initializer;
            _saveService = saveService;
            _gameSave = gameSave;
        }

        /// <summary>
        /// Escと各種ボタンのイベントを購読する
        /// </summary>
        public void Initialize()
        {
            if (_isDisposed || _isInitialized) return;

            if (_view == null || !_view.IsConfigured)
            {
                Debug.LogError(
                    "PauseMenuViewのInspector設定が不足しています",
                    _view);
                return;
            }

            _isInitialized = true;
            _view.Hide();

            // Escによるポーズ画面の開閉
            _actions.Player.Cancel
                .OnPerformedAsObservable()
                .Subscribe(_ => OnCancelPressed())
                .AddTo(_subscriptions);

            // Jによる選択中ボタンの決定
            _actions.Player.Interact
                .OnPerformedAsObservable()
                .Subscribe(_ => ConfirmSelectedButton())
                .AddTo(_subscriptions);

            // 音量を上げる
            _view.OnAudioUpClicked
                .Subscribe(_ => ChangeMasterVolume(VolumeStep))
                .AddTo(_subscriptions);

            // 音量を下げる
            _view.OnAudioDownClicked
                .Subscribe(_ => ChangeMasterVolume(-VolumeStep))
                .AddTo(_subscriptions);

            // ポーズ中に進行、ノルマ、所持品を一つの保存時点へ記録する
            _view.OnSaveClicked
                .Subscribe(_ => SaveGame())
                .AddTo(_subscriptions);

            // 操作説明を開く
            _view.OnGuideOpenClicked
                .Subscribe(_ => _view.ShowGuide())
                .AddTo(_subscriptions);

            // 操作説明から戻る
            _view.OnGuideBackClicked
                .Subscribe(_ => _view.Show())
                .AddTo(_subscriptions);

            // タイトル帰還確認画面を開く
            _view.OnTitleOpenClicked
                .Subscribe(_ => _view.ShowTitleConfirmation())
                .AddTo(_subscriptions);

            // タイトル帰還をキャンセル
            _view.OnTitleCancelClicked
                .Subscribe(_ => _view.Show())
                .AddTo(_subscriptions);

            // タイトル帰還を確定
            _view.OnTitleConfirmClicked
                .Subscribe(_ => ReturnToTitleAsync().Forget())
                .AddTo(_subscriptions);
        }

        /// <summary>
        /// FMODの初期化完了を確認する
        /// </summary>
        public void Tick()
        {
            // 設定不足で初期化を中断した場合は、未接続のViewを更新しない
            if (_isDisposed || !_isInitialized || _audioReady || !_initializer.IsReady)
                return;

            _audioReady = true;

            _view.SetAudioInteractable(true);

            if (_isOpen)
            {
                _view.SetAudioValue(
                    _vcaService.GetMasterVolume());
            }
        }

        /// <summary>
        /// Escでポーズ画面を開閉する
        /// </summary>
        private void OnCancelPressed()
        {
            if (_isDisposed || _isLoading)
                return;

            // 既に開いていれば閉じる
            if (_isOpen)
            {
                Close();
                return;
            }

            // ほかのメニューを閉じた直後は開かない
            if (_menuInput.WasReleasedThisFrame ||
                _sceneLoader.IsLoading ||
                !_playerInput.CanStartGameplayAction)
                return;

            Open();
        }

        /// <summary>
        /// ポーズ画面を開き、ゲーム内時間とプレイヤー操作を停止する
        /// </summary>
        /// <summary>メニュー入力を確保し、プレイヤー操作とゲーム内時間を止める</summary>
        private void Open()
        {
            // ほかのメニューが開いている場合は開かない
            if (!_menuInput.TryAcquire(this))
                return;

            // 現在の時間速度を保存
            _timeScaleBeforePause = Time.timeScale;

            // プレイヤー操作を停止
            _inputBlock = _playerInput.BlockGameplayInput();

            // ゲーム内時間を停止
            Time.timeScale = 0f;

            // ポーズ状態にする
            _isOpen = true;

            // ポーズメニューを表示
            _view.Show();

            // 音量設定を初期化
            if (_audioReady)
            {
                _view.SetAudioValue(_vcaService.GetMasterVolume());
                _view.SetAudioInteractable(true);
            }
            else
            {
                _view.SetAudioInteractable(false);
            }
        }

        /// <summary>
        /// マスター音量を変更する
        /// </summary>
        private void ChangeMasterVolume(float delta)
        {
            if (!_isOpen || _isLoading || !_audioReady)
                return;

            float currentVolume =
                _vcaService.GetMasterVolume();

            float newVolume = Mathf.Clamp01(
                currentVolume + delta);

            if (Mathf.Approximately(currentVolume, newVolume))
                return;

            // FMODへ反映
            _vcaService.SetMasterVolume(newVolume);

            // UI表示を更新
            _view.SetAudioValue(newVolume);

            // セーブデータへ保存
            SaveAudioSettings();
        }

        /// <summary>現在のゲーム状態を保存し、同じボタンへ結果を表示する</summary>
        /// <example>ポーズ画面の保存ボタンから呼ばれる</example>
        private void SaveGame()
        {
            if (!_isOpen || _isLoading || _gameSave == null) return;
            _view.SetSaveResult(_gameSave.SaveManual());
        }

        /// <summary>
        /// 現在の4種類の音量設定を保存する
        /// </summary>
        private void SaveAudioSettings()
        {
            var data =
                _saveService.LoadSaveData() ?? new GameData();

            data.useDefaultAudioSettings = false;

            data.audioSettings = new AudioSettingsData
            {
                masterVolume = _vcaService.GetMasterVolume(),
                bgmVolume = _vcaService.GetBgmVolume(),
                seVolume = _vcaService.GetSeVolume(),
                environmentVolume =
                    _vcaService.GetEnvironmentVolume()
            };

            _saveService.WriteSaveData(data);
        }

        /// <summary>
        /// Jキーで現在選択中のボタンを決定する
        /// </summary>
        private void ConfirmSelectedButton()
        {
            if (!_isOpen || _isLoading ||
                EventSystem.current == null)
                return;

            var selected =
                EventSystem.current.currentSelectedGameObject;

            if (selected == null ||
                !selected.TryGetComponent<Button>(out var button) ||
                !button.IsActive() ||
                !button.IsInteractable())
                return;

            button.onClick.Invoke();
        }

        /// <summary>
        /// タイトルシーンへ遷移する
        /// </summary>
        private async UniTask ReturnToTitleAsync()
        {
            if (!_isOpen || _isLoading || _isDisposed)
                return;

            if (_view.TitleScene == null ||
                !_view.TitleScene.IsAssigned)
            {
                Debug.LogError(
                    "PauseMenuViewのTitle Sceneを設定してください",
                    _view);
                return;
            }

            _isLoading = true;

            _view.SetInteractable(false);

            bool loaded = false;

            try
            {
                loaded = await _sceneLoader.LoadSceneAsync(
                    _view.TitleScene);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                // 読み込み失敗時はポーズメニューへ戻す
                if (!loaded && !_isDisposed && _view != null)
                {
                    Time.timeScale = 0f;

                    _isLoading = false;

                    _view.SetInteractable(true);

                    _view.Show();
                }
            }
        }

        /// <summary>
        /// ポーズ画面を閉じてゲームへ戻る
        /// </summary>
        private void Close()
        {
            if (!_isOpen ||
                (_isLoading && !_isDisposed))
                return;

            if (_view != null)
                _view.Hide();

            Time.timeScale = _timeScaleBeforePause;

            _inputBlock?.Dispose();
            _inputBlock = null;

            _menuInput.Release(this);

            _isOpen = false;
        }

        /// <summary>
        /// 購読と入力停止を解放する
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;

            _subscriptions.Dispose();

            Close();
        }
    }
}
