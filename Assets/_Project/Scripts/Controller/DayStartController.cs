using System;
using _Project.Scripts.Core;
using R3;
using VContainer.Unity;

namespace Controller
{
    /// <summary>朝7時ごとにラジオ確認を待ち、その日の確認が終わるまで自然進行を止める</summary>
    public sealed class DayStartController : IInitializable, IDisposable
    {
        private readonly GameProgress _progress;
        private readonly ClockController _clock;
        private readonly CompositeDisposable _subscriptions = new();
        private IDisposable _morningPause;
        private int _startedMorning = int.MinValue;
        private bool _disposed;
        public event Action<int> MorningConfirmed;

        public int MorningId => (int)Math.Floor((_progress.GameSeconds.CurrentValue - 7d * 3600d) / 86400d);
        public bool NeedsMorningRadio => _startedMorning != MorningId;

        /// <summary>保存点で確認済みだった朝の番号を返す</summary>
        /// <returns>未確認の初期状態はint.MinValue</returns>
        /// <example>夜釣りの保存点へ記録する</example>
        public int CaptureConfirmedMorning() => _startedMorning;

        /// <summary>時計を戻した後、ラジオの確認状態と自分の停止要求を復元する</summary>
        /// <param name="morningId">保存点で確認済みだった朝の番号</param>
        /// <example>GameProgressの復元後に呼ぶ</example>
        public void RestoreConfirmedMorning(int morningId)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DayStartController));
            _startedMorning = morningId;
            UpdatePause();
        }

        /// <summary>シーン間で共有する進行と時計停止の管理先を受け取る</summary>
        /// <param name="progress">朝の到来を判定する累積ゲーム秒数</param>
        /// <param name="clock">ラジオ待ちの停止要求の登録先</param>
        /// <example>RootのEntryPointとしてSingleton登録する</example>
        public DayStartController(GameProgress progress, ClockController clock)
        {
            _progress = progress;
            _clock = clock;
        }

        /// <summary>初期の朝と日付をまたぐ時間更新を監視する</summary>
        /// <example>ゲーム開始時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            _progress.GameSeconds
                .Subscribe(_ => UpdatePause())
                .AddTo(_subscriptions);
        }

        /// <summary>新しい朝には自分の停止を保持し、確認済みの朝は解除する</summary>
        /// <example>焚火や自然進行で翌朝へ到達した場合にも呼ばれる</example>
        private void UpdatePause()
        {
            if (_disposed) return;
            if (NeedsMorningRadio)
            {
                _morningPause ??= _clock.Pause();
            }
            else
            {
                _morningPause?.Dispose();
                _morningPause = null;
            }
        }

        /// <summary>会話を始めた朝と現在の朝が一致するときだけラジオ確認を完了する</summary>
        /// <param name="morningId">会話開始時のMorningId</param>
        /// <returns>未確認だった現在の朝を確認済みにした場合はtrue</returns>
        /// <example>ラジオ会話の正常終了後にTryStartDay(startedMorning)を呼ぶ</example>
        public bool TryStartDay(int morningId)
        {
            if (_disposed || morningId != MorningId || !NeedsMorningRadio) return false;
            _startedMorning = morningId;
            UpdatePause();
            MorningConfirmed?.Invoke(morningId);
            return true;
        }

        /// <summary>監視と自分の時計停止だけを終了する</summary>
        /// <example>Rootの破棄時や検証終了時に呼ぶ</example>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _subscriptions.Dispose();
            _morningPause?.Dispose();
            _morningPause = null;
        }
    }
}
