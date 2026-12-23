using System;
using Cysharp.Threading.Tasks;
using Quota;
using SaveSettings;
using SceneLoadServices;
using VContainer;

namespace Controller
{
    /// <summary>本編ノルマ失敗後に週初めの保存状態からキャンプを再開する</summary>
    public sealed class WeeklyRetryController
    {
        private readonly GameSaveCoordinator _save;
        private readonly QuotaPresenter _quota;
        private readonly Func<UniTask<bool>> _loadCamp;
        private bool _restarting;

        public string LastError { get; private set; }

        /// <summary>保存復元、ノルマ表示、実際のCampStage読込を接続する</summary>
        /// <param name="save">週開始の保存状態を管理するサービス</param>
        /// <param name="quota">復元した週の表示と判定を更新するPresenter</param>
        /// <param name="sceneLoader">CampStageへのAddressables読込</param>
        /// <param name="campScene">週初めへ戻るCampStageのSceneReference</param>
        /// <example>GameLifetimeScopeでEntryPoint登録する</example>
        [Inject]
        public WeeklyRetryController(GameSaveCoordinator save, QuotaPresenter quota,
            SceneLoadService sceneLoader, SceneReference campScene)
            : this(save, quota, () => sceneLoader.LoadSceneAsync(campScene)) { }

        /// <summary>検証では実Sceneをロードせず復元完了状態を確認する</summary>
        /// <param name="save">一時セーブへ接続したサービス</param>
        /// <param name="quota">検証用ノルマPresenter</param>
        /// <param name="loadCamp">再開先を模擬する処理</param>
        /// <example>Editor検証で成功・失敗したシーン読込を差し替える</example>
        public WeeklyRetryController(GameSaveCoordinator save, QuotaPresenter quota, Func<UniTask<bool>> loadCamp)
        {
            _save = save;
            _quota = quota;
            _loadCamp = loadCamp;
        }

        /// <summary>週開始の状態を復元し、ノルマを表示してCampStageを読み直す</summary>
        /// <returns>状態復元とシーン読込の両方に成功した場合はtrue</returns>
        /// <example>本編のGAME OVER確認後に呼ぶ</example>
        public async UniTask<bool> RestartAsync()
        {
            if (_restarting) return false;
            _restarting = true;
            try
            {
                if (!_save.TryRestoreWeekStart(out var error))
                {
                    LastError = error;
                    return false;
                }
                if (!_quota.RestoreQuotaFromSave())
                {
                    LastError = "週初めのノルマ表示を復元できない";
                    return false;
                }
                if (!await _loadCamp())
                {
                    LastError = "CampStageを読み込めない";
                    return false;
                }
                LastError = null;
                return true;
            }
            catch (Exception exception)
            {
                LastError = exception.Message;
                return false;
            }
            finally { _restarting = false; }
        }
    }
}
