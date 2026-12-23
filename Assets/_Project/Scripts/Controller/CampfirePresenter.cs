using System;
using _Project.Scripts.Core;
using _Project.Scripts.InteractableObject;
using Controller;
using R3;
using VContainer.Unity;

namespace Campfire
{
    /// <summary>焚火の接近・選択・確認と共有時計の早送りを接続する</summary>
    public sealed class CampfirePresenter : IInitializable, ITickable, IDisposable
    {
        private readonly CampfireView _view;
        private readonly InteractableConnector _connector;
        private readonly PlayerInputReader _input;
        private readonly Input.MenuInputService _menu;
        private readonly ClockController _clock;
        private readonly GameProgress _progress;
        private readonly TutorialController _tutorial;
        private readonly CompositeDisposable _subscriptions = new();
        private bool _connectorEnabledByScene;
        private IDisposable _inputBlock;
        private IDisposable _clockPause;
        private int? _pendingHour;
        private bool _committing;
        private bool _disposed;
        public bool IsOpen { get; private set; }

        /// <summary>焚火の画面と接近判定、シーンの入力、Rootの共有時計を受け取る</summary>
        /// <param name="view">休憩先と確認の表示先</param>
        /// <param name="connector">焚火への接近判定</param>
        /// <param name="input">同じシーンのプレイヤー入力</param>
        /// <param name="menu">ほかのメニューとの入力排他制御</param>
        /// <param name="clock">画面表示中の自然進行停止</param>
        /// <param name="progress">実際に早送りする共有ゲーム進行</param>
        /// <param name="tutorial">チュートリアル完了後だけ焚火を有効にする進行状態</param>
        /// <example>CampStageLifetimeScopeのEntryPointとして登録する</example>
        public CampfirePresenter(CampfireView view, InteractableConnector connector,
            PlayerInputReader input, Input.MenuInputService menu, ClockController clock, GameProgress progress,
            TutorialController tutorial)
        {
            _view = view;
            _connector = connector;
            _input = input;
            _menu = menu;
            _clock = clock;
            _progress = progress;
            _tutorial = tutorial;
        }

        /// <summary>Jインタラクト、画面選択、離脱と無効化を購読する</summary>
        /// <example>CampStageの初期化時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            _view.Hide();
            _connectorEnabledByScene = _connector.enabled;
            UpdateInteractionAvailability();
            _subscriptions.Add(_tutorial.OnStepChanged.Subscribe(_ => UpdateInteractionAvailability()));
            _subscriptions.Add(_input.OnInteractPressed.Subscribe(_ => Open()));
            _subscriptions.Add(_view.Clicked.Subscribe(HandleSelection));
            _subscriptions.Add(_view.Disabled.Subscribe(_ => Close()));
            _subscriptions.Add(_connector.OnPlayerNearbyChanged.Subscribe(nearby =>
            {
                if (!nearby) Close();
            }));
        }

        /// <summary>接近中のJ入力で休憩先を開き、背後の操作と自然進行を止める</summary>
        /// <example>PlayerInputReaderのOnInteractPressedから呼ぶ</example>
        private void Open()
        {
            if (_disposed || IsOpen || !_view.isActiveAndEnabled || !_connector.isActiveAndEnabled
                || !_connector.IsPlayerNearby || !_input.CanStartGameplayAction
                || !_tutorial.IsCompleted || _progress.Rules?.NeedsSelection == true || _menu.WasReleasedThisFrame || !_menu.TryAcquire(this)) return;

            IsOpen = true;
            _pendingHour = null;
            _inputBlock = _input.BlockGameplayInput();
            _clockPause = _clock.Pause();
            _view.ShowChoices();
        }

        /// <summary>チュートリアル完了後だけ焚火の接近判定と操作を有効にする</summary>
        /// <example>初期化時とチュートリアル段階の変更時に呼ぶ</example>
        private void UpdateInteractionAvailability()
        {
            bool available = _connectorEnabledByScene && _tutorial.IsCompleted;
            if (!available) Close();
            _connector.enabled = available;
        }

        /// <summary>休憩先の選択、最終確認、取り消しを現在の画面に応じて処理する</summary>
        /// <param name="index">先頭からのボタン番号 2は終了または戻る</param>
        /// <example>最終確認の0番だけが時計を更新する</example>
        private void HandleSelection(int index)
        {
            if (_disposed || !IsOpen || _committing) return;
            if (!_pendingHour.HasValue)
            {
                if (index == 2) Close();
                else if (index is 0 or 1)
                {
                    _pendingHour = GetRestHour(_progress, index == 0 ? 7 : 19);
                    _view.ShowConfirmation(_pendingHour.Value);
                }
                return;
            }

            if (index is 1 or 2)
            {
                _pendingHour = null;
                _view.ShowChoices();
                return;
            }
            if (index != 0) return;

            // 更新通知が別の進行処理を起こしても、連打による二重の早送りを防ぐ
            _committing = true;
            try
            {
                RestUntil(_progress, _pendingHour.Value);
            }
            finally
            {
                Close();
                _committing = false;
            }
        }

        /// <summary>焚火で選んだ時刻へ進み、夜のない日は明け方まで休む</summary>
        /// <param name="progress">睡眠時間を反映する進行状態</param>
        /// <param name="hour">朝なら7、夜なら19</param>
        /// <example>夜まで休む場合はRestUntil(progress, 19)を呼ぶ</example>
        public static void RestUntil(GameProgress progress, int hour)
        {
            if (progress.Rules?.NeedsSelection == true) return;
            hour = GetRestHour(progress, hour);
            float local = progress.GameSeconds.CurrentValue % 86400f;
            if (hour == 19 && local >= 7 * 3600f && local < 19 * 3600f && progress.Rules?.NightSkipped == true)
            {
                // 同じ日の罰が確定済みなら夜の到来を通知せずに進める
                progress.StartDawn();
                return;
            }

            progress.AdvanceGameTimeHours(hour, local == hour * 3600f);

            // 翌日の夜は時刻変更で日次精算した後で初めて罰が確定する
            if (hour == 19 && progress.Rules?.NightSkipped == true) progress.StartDawn();
        }

        /// <summary>夜までの休憩が朝の選択を越える場合は朝7時を返す</summary>
        /// <param name="progress">現在の時刻と週の状態</param><param name="hour">選んだ休憩先</param>
        /// <returns>確認画面と時刻更新で使う休憩先</returns>
        /// <example>本編の夜から次の夜を選ぶと、翌朝で一度止まる</example>
        private static int GetRestHour(GameProgress progress, int hour)
        {
            float local = progress.GameSeconds.CurrentValue % 86400f;
            return hour == 19 && progress.Rules?.HasWeek == true
                && (local < 7 * 3600f || local >= 19 * 3600f) ? 7 : hour;
        }

        /// <summary>外部からパネルや焚火を無効化した場合にも所有権を返す</summary>
        /// <example>開いている間に対象が消えた場合は休憩を取り消す</example>
        public void Tick()
        {
            if (IsOpen && (!_view.IsVisible || !_connector.isActiveAndEnabled)) Close();
        }

        /// <summary>画面を閉じ、自分の入力制限と時計停止だけを解除する</summary>
        /// <example>取り消し・確定・離脱・破棄時に共通で呼ぶ</example>
        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _pendingHour = null;
            if (_view != null) _view.Hide();
            _clockPause?.Dispose();
            _clockPause = null;
            _inputBlock?.Dispose();
            _inputBlock = null;
            _menu.Release(this);
        }

        /// <summary>購読と開いた画面の所有権をシーン終了時に解放する</summary>
        /// <example>CampStageのLifetimeScope破棄時に呼ばれる</example>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _subscriptions.Dispose();
            Close();
        }
    }
}
