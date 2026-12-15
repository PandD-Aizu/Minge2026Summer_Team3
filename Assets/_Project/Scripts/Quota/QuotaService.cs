using System;
using R3;

namespace Quota
{
    // ノルマの進捗を管理する
    public class QuotaService
    {
        private readonly Subject<int> _onProgressChanged = new ();
        public Observable<int> OnProgressChanged => _onProgressChanged;
        private int _progress;
        public int Progress => _progress;
        private QuotaData _currentQuota;
        public QuotaData CurrentQuota => _currentQuota;

        /// <summary>今回の達成条件を設定して進捗をゼロに戻す</summary>
        /// <param name="quota">発行する週のノルマ設定</param>
        /// <example>新しいノルマを表示する前にStartQuota(data)を呼ぶ</example>
        public void StartQuota(QuotaData quota)
        {
            _currentQuota = quota;
            ResetProgress();
        }

        /// <summary>保存された目標と進捗を検査して再開する</summary>
        /// <param name="quota">再開する週の設定</param>
        /// <param name="progress">保存された進捗</param>
        /// <returns>目標の範囲内ならtrue</returns>
        /// <example>セーブからの再開時にStartQuota後に呼ぶ</example>
        public bool TryRestoreProgress(QuotaData quota, int progress)
        {
            if (quota == null || progress < 0) return false;
            _currentQuota = quota;
            _progress = progress;
            _onProgressChanged.OnNext(_progress);
            return true;
        }

        /// <summary>魚の数または指定された魚を釣る目標にだけ釣果を加算する</summary>
        /// <param name="fishId">釣り上げた魚のItemId</param>
        /// <param name="amount">釣り上げた匹数</param>
        /// <example>釣果確定時にCheckCanApplyQuotaProgress(fishId, 1)を呼ぶ</example>
        public void CheckCanApplyQuotaProgress(int fishId, int amount)
        {
            if (_currentQuota == null || amount <= 0) return;

            switch (_currentQuota.Type)
            {
                case QuotaData.QuotaType.Tutorial:
                case QuotaData.QuotaType.CatchFish:
                    AddProgress(amount);
                    break;
                case QuotaData.QuotaType.CatchSpecialFish:
                    // 対象が未設定の間は、別の魚で達成させない
                    if (_currentQuota.FishDefinition != null && _currentQuota.FishDefinition.ItemId == fishId)
                        AddProgress(amount);
                    break;
            }
        }

        /// <summary>売却に成功した収入を、その週の金額目標に加算する</summary>
        /// <param name="amount">保存まで成功した売上金額</param>
        /// <example>売却成功通知からRecordMoneyEarned(100)を呼ぶ</example>
        public void RecordMoneyEarned(int amount)
        {
            if (_currentQuota == null || _currentQuota.Type != QuotaData.QuotaType.EarnMoney || amount <= 0) return;
            AddProgress(amount);
        }

        /// <summary>正の進捗を加算し、表示更新を一度だけ通知する</summary>
        /// <param name="amount">加算する匹数または金額</param>
        /// <example>条件に一致した釣果や売上から呼ぶ</example>
        private void AddProgress(int amount)
        {
            // 長期間の累計でもintの上限を越えて未達成へ戻らない
            _progress = (int)Math.Min(int.MaxValue, (long)_progress + amount);
            _onProgressChanged.OnNext(_progress);
        }

        // スライダーの進捗を０にする
        public void ResetProgress()
        {
            _progress = 0;
            _onProgressChanged.OnNext(_progress);
        }

    }
}
