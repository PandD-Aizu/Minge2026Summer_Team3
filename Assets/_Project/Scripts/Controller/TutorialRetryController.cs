using System;
using _Project.Scripts.Core;
using Cysharp.Threading.Tasks;
using InventoryData;
using R3;
using SceneLoadServices;
using VContainer;
using VContainer.Unity;

namespace Controller
{
    /// <summary>最初の夜釣り出発時を保存し、ノルマ失敗後に同じ状態から再開する</summary>
    public sealed class TutorialRetryController : IInitializable, IDisposable
    {
        private readonly GameProgress _progress;
        private readonly TutorialController _tutorial;
        private readonly DayStartController _dayStart;
        private readonly Inventory _inventory;
        private readonly ConsumableEffects _effects;
        private readonly StagePlacements _placements;
        private readonly FishLampService _fishLamp;
        private readonly SaveSettings.GameSaveCoordinator _save;
        private System.Collections.Generic.List<SaveSettings.FishLampSaveData> _fishLampSnapshot;
        private readonly Func<UniTask<bool>> _loadCamp;
        private IDisposable _subscription;
        private GameProgress.Snapshot _progressSnapshot;
        private Inventory.Snapshot _inventorySnapshot;
        private ConsumableEffects.Snapshot _effectsSnapshot;
        private StagePlacements.Snapshot _placementsSnapshot;
        private int _confirmedMorning;
        private bool _collectionAccessed;
        private bool _restoring;
        private bool _restarting;
        private bool _disposed;
        public bool HasCheckpoint => _save?.HasTutorialCheckpoint ?? (_progressSnapshot != null);
        public string LastError { get; private set; }

        /// <summary>共有状態と実際のキャンプ読み込みを接続する</summary>
        /// <param name="progress">時計と進行フラグ</param>
        /// <param name="tutorial">夜釣り開始の通知元</param>
        /// <param name="dayStart">毎朝のラジオ確認</param>
        /// <param name="inventory">所持品・所持金・強化と保存先</param>
        /// <param name="effects">消耗品の残り効果</param>
        /// <param name="placements">シーン間で保持する設置物</param>
        /// <param name="sceneLoader">Addressablesのシーン読み込み</param>
        /// <param name="campScene">GUIDを使うキャンプのシーン参照</param>
        /// <param name="fishLamp">集魚灯の設置状態</param>
        /// <param name="save">初回夜の出発記録を管理する保存サービス</param>
        /// <example>RootのEntryPointとして一度だけ登録する</example>
        [Inject]
        public TutorialRetryController(GameProgress progress, TutorialController tutorial, DayStartController dayStart,
            Inventory inventory, ConsumableEffects effects, StagePlacements placements, SceneLoadService sceneLoader,
            SceneReference campScene, FishLampService fishLamp, SaveSettings.GameSaveCoordinator save = null)
            : this(progress, tutorial, dayStart, inventory, effects, placements,
                () => sceneLoader.LoadSceneAsync(campScene), fishLamp, save) { }

        /// <summary>検証ではシーン読み込みだけを差し替え、実セーブを使わず復元を確認する</summary>
        /// <param name="progress">検証用の時計と進行</param>
        /// <param name="tutorial">検証用のチュートリアル</param>
        /// <param name="dayStart">検証用のラジオ確認</param>
        /// <param name="inventory">検証用の所持品と保存先</param>
        /// <param name="effects">検証用の消耗品効果</param>
        /// <param name="placements">検証用の設置物</param>
        /// <param name="loadCamp">復元後の状態を参照して読み込み結果を返す処理</param>
        /// <param name="fishLamp">集魚灯の設置状態</param>
        /// <param name="save">進行の保存サービス、省略時はメモリの保存点を使う</param>
        /// <example>テストでは() => UniTask.FromResult(true)を渡す</example>
        public TutorialRetryController(GameProgress progress, TutorialController tutorial, DayStartController dayStart,
            Inventory inventory, ConsumableEffects effects, StagePlacements placements, Func<UniTask<bool>> loadCamp,
            FishLampService fishLamp = null, SaveSettings.GameSaveCoordinator save = null)
        {
            _progress = progress;
            _tutorial = tutorial;
            _dayStart = dayStart;
            _inventory = inventory;
            _effects = effects;
            _placements = placements;
            _fishLamp = fishLamp;
            _save = save;
            _loadCamp = loadCamp;
        }

        /// <summary>最初の夜釣り出発を監視し、すでに該当段階なら現在を保存する</summary>
        /// <example>Root生成時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            _subscription = _tutorial.OnStepChanged.Subscribe(CaptureNightFishing);
            CaptureNightFishing(_tutorial.CurrentStep);
        }

        /// <summary>最初の夜釣り出発時だけ、後の取引から独立した保存点を作る</summary>
        /// <param name="step">更新後のチュートリアル段階</param>
        /// <example>再挑戦で同じ段階へ戻っても保存点を上書きしない</example>
        private void CaptureNightFishing(TutorialStep step)
        {
            if (_disposed || _restoring) return;
            if (step == TutorialStep.TalkToRadioFirst)
            {
                // タイトルから新規開始したときに以前の出発記録を持ち越さない
                _progressSnapshot = null;
                _inventorySnapshot = null;
                _placementsSnapshot = null;
                _fishLampSnapshot = null;
                return;
            }
            if (step != TutorialStep.GoNightFishing) return;

            // シーン内の設置物だけはPrefab参照を含むため同一起動中のみ保持する
            _placementsSnapshot ??= _placements.CreateSnapshot();
            if (_save != null || HasCheckpoint) return;
            _progressSnapshot = _progress.CreateSnapshot();
            _inventorySnapshot = _inventory.CreateSnapshot();
            _effectsSnapshot = _effects.CreateSnapshot();
            _fishLampSnapshot = _fishLamp?.CaptureAll();
            _confirmedMorning = _dayStart.CaptureConfirmedMorning();
            _collectionAccessed = _tutorial.IsFirstCollectionAccessed;
        }

        /// <summary>保存成功後に進行を巻き戻し、練習ノルマを発行し直す</summary>
        /// <param name="error">保存点がない場合や保存失敗の理由</param>
        /// <returns>保存点への復元を完了した場合はtrue</returns>
        /// <example>GAME OVERの表示中、シーン再読み込みより先に呼ぶ</example>
        public bool TryRestoreCheckpoint(out string error)
        {
            error = "夜釣りの保存点を復元できない";
            if (_disposed || _restoring || !HasCheckpoint) return false;
            _restoring = true;
            try
            {
                // 保存が失敗した場合は、時計や段階も変更しない
                if (_save != null)
                {
                    if (!_save.TryRestoreTutorialStart(out error)) return false;
                    _placements.RestoreSnapshot(_placementsSnapshot ?? new StagePlacements.Snapshot());
                    _progress.MarkRetryReturn();
                    _tutorial.RestoreNightFishing(_tutorial.IsFirstCollectionAccessed);
                    return true;
                }

                if (!_inventory.TryRestoreSnapshot(_inventorySnapshot, out error)) return false;
                _progress.RestoreSnapshot(_progressSnapshot);
                _dayStart.RestoreConfirmedMorning(_confirmedMorning);
                _effects.RestoreSnapshot(_effectsSnapshot);
                _placements.RestoreSnapshot(_placementsSnapshot);
                _fishLamp?.RestoreAll(_fishLampSnapshot);
                // ノルマの再発表で帰還Dialogueの入力を塞がないよう、段階通知より先に予約する
                _progress.MarkRetryReturn();
                _tutorial.RestoreNightFishing(_collectionAccessed);
                return true;
            }
            finally { _restoring = false; }
        }

        /// <summary>二重起動を拒否し、保存点の状態でキャンプを読み込んで再開する</summary>
        /// <returns>復元とシーン読み込みの両方が成功した場合はtrue</returns>
        /// <example>GAME OVERの表示時間が終わった後に呼ぶ</example>
        public async UniTask<bool> RestartAsync()
        {
            if (_disposed || _restarting) return false;
            _restarting = true;
            try
            {
                if (!TryRestoreCheckpoint(out var error)) { LastError = error; return false; }
                if (!await _loadCamp())
                {
                    _progress.ClearRetryReturn();
                    LastError = "キャンプを読み込めない";
                    return false;
                }
                LastError = null;
                return true;
            }
            finally { _restarting = false; }
        }

        /// <summary>Root破棄時に進行の監視を終了する</summary>
        /// <example>検証用Fixtureの終了時にも呼ぶ</example>
        public void Dispose()
        {
            _disposed = true;
            _subscription?.Dispose();
        }
    }
}
