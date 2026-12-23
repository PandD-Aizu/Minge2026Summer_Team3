using System;
using _Project.Scripts.Core;
using VContainer.Unity;
using Controller;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using _Project.Scripts.Data.Fish;
using SaveSettings;

namespace Quota
{
    /// <summary>期限到達時点のノルマ判定を表示用に固定した結果</summary>
    public readonly struct QuotaResult
    {
        public string Goal { get; }
        public int Current { get; }
        public int Target { get; }
        public bool Succeeded => Current >= Target;
        public bool IsFinalWeek { get; }
        public int Week { get; }
        public bool Transformed { get; }

        /// <summary>判定時点の目標と数量を保持する</summary>
        /// <param name="goal">達成目標の説明</param>
        /// <param name="current">期限時点の達成数</param>
        /// <param name="target">目標数量</param>
        /// <param name="isFinalWeek">本編4週目の期限判定ならtrue　練習や途中週はfalse</param>
        /// <example>期限判定から結果UIへ通知する</example>
        public QuotaResult(string goal, int current, int target, bool isFinalWeek = false, int week = -1, bool transformed = false)
        {
            Transformed = transformed;
            Goal = goal;
            Current = current;
            Target = target;
            IsFinalWeek = isFinalWeek;
            Week = week;
        }
    }

    public class QuotaPresenter : IInitializable, IDisposable
    {
        private readonly TutorialController _tutorialController;
        private readonly QuotaView _quotaView;
        private readonly QuotaService _quotaService;
        private readonly QuotaData[] _quotaData;
        private readonly GameProgress _gameProgress;
        private readonly ExchangePoint.ExchangePointService _exchangePoint;
        private readonly GameSaveCoordinator _gameSave;
        private readonly WeeklyRuleService _rules;

        private ReactiveProperty<QuotaData> _currentQuota = new(null);
        public ReactiveProperty<QuotaData> CurrentQuota => _currentQuota;

        private double _deadlineSeconds;
        public double DeadlineSeconds => _deadlineSeconds;

        /// <summary>発行中の最終ノルマが指定魚を待っているか返す</summary>
        /// <param name="fish">専用スポットの魚</param>
        /// <returns>期限前で未達成ならtrue</returns>
        public bool IsActiveSpecialQuota(FishDefinition fish)
            => fish != null && _issuedWeek == 4 && !_isJudged && _currentQuota.Value != null
                && _currentQuota.Value.Type == QuotaData.QuotaType.CatchSpecialFish
                && _currentQuota.Value.FishDefinition == fish && _quotaService.Progress < _currentQuota.Value.QuotaAmount
                && _gameProgress.GameSeconds.CurrentValue < _deadlineSeconds;

        /// <summary>専用魚の保存成功後に最終結果を一度だけ通知する</summary>
        /// <param name="fish">保存済みの専用魚</param>
        public void CompleteSpecialQuota(FishDefinition fish)
        {
            if (_isJudged || _issuedWeek != 4 || _currentQuota.Value == null
                || _currentQuota.Value.FishDefinition != fish || _quotaService.Progress < _currentQuota.Value.QuotaAmount) return;
            _isJudged = true;
            _isGameOver = false;
            _awaitingResult = true;
            _rules?.EndWeek();
            _quotaView.Hide();
            _results.OnNext(new QuotaResult(_currentQuota.Value.QuotaExplain,
                _quotaService.Progress, _currentQuota.Value.QuotaAmount, true, 4));
        }
        private bool _isJudged;
        private bool _fishingInProgress;
        private bool _deadlinePending;
        public bool CanStartFishing => !_deadlinePending && !_isJudged && _rules?.NeedsSelection != true;

        /// <summary>開始した釣りを期限判定の待機対象にする</summary>
        /// <returns>開始できた場合はtrue</returns>
        public bool TryBeginFishing()
        {
            if (!CanStartFishing || _fishingInProgress) return false;
            _fishingInProgress = true;
            if (_rules != null) _rules.FishingInProgress = true;
            return true;
        }

        /// <summary>釣りの確定と後始末のあと、保留した期限判定を実行する</summary>
        public void EndFishing()
        {
            _fishingInProgress = false;
            if (_rules != null) _rules.FishingInProgress = false;
            if (!_deadlinePending) return;
            _deadlinePending = false;
            CheckMorningDeadline(_gameProgress.GameSeconds.CurrentValue);
        }
        private bool _isGameOver;
        private bool _awaitingResult;
        private int _issuedWeek;
        private readonly Subject<QuotaResult> _results = new();
        public Observable<QuotaResult> Results => _results;

        private IDisposable _tutorialSubscription;
        private IDisposable _gameTimeSubscription;
        private IDisposable _fishCaughtSubscription;
        private IDisposable _quotaProgressSubscription;



        /// <summary>ノルマの表示と進捗と朝の判定に使う依存を受け取る</summary>
        /// <param name="tutorialController">初回進行の通知元</param>
        /// <param name="quotaView">ノルマの表示先</param>
        /// <param name="quotaService">釣果による進捗の保持先</param>
        /// <param name="quotaData">0番が練習用、1番以降が本編の週番号に対応する設定</param>
        /// <param name="gameProgress">累積時間と釣果の通知元</param>
        /// <param name="exchangePoint">売却成功時の収入の通知元</param>
        /// <example>RootのEntryPointとして生成する</example>
        public QuotaPresenter(TutorialController tutorialController, QuotaView quotaView, QuotaService quotaService,
            QuotaData[] quotaData, GameProgress gameProgress, ExchangePoint.ExchangePointService exchangePoint,
            GameSaveCoordinator gameSave = null, WeeklyRuleService rules = null)
        {
            _tutorialController = tutorialController;
            _quotaView = quotaView;
            _quotaData = quotaData;
            _quotaService = quotaService;
            _gameProgress = gameProgress;
            _exchangePoint = exchangePoint;
            _gameSave = gameSave;
            _rules = rules;
        }

        /// <summary>チュートリアル段階と時計と釣果を購読し、朝の期限を監視する</summary>
        /// <example>VContainerのEntryPoint初期化時に呼ばれる</example>
        public void Initialize()
        {
            // チュートリアルの夜が来たことの通知を購読
            _tutorialSubscription = _tutorialController.OnStepChanged
                .Subscribe(OnTutorialStepChanged);

            // 0時の週変更では進捗を消さず、朝7時の期限まで保持する
            _gameTimeSubscription = _gameProgress.GameSeconds.Subscribe(CheckMorningDeadline);
            // ノルマの進捗の更新
            _quotaProgressSubscription = _quotaService.OnProgressChanged.Subscribe(AdvanceProgress);

            // 魚を釣ったとき
            _fishCaughtSubscription = _gameProgress.OnFishCaught.Subscribe(CheckQuotaFishCaught);
            _exchangePoint.MoneyEarned += CheckQuotaMoneyEarned;
            if (_gameSave != null) _gameSave.SessionReset += ResetForNewGame;
            if (_rules != null) _rules.Transformation += OnTransformation;
            if (!RestoreQuotaFromSave()) OnTutorialStepChanged(_tutorialController.CurrentStep);
        }

        /// <summary>怪物化した場合はノルマの残り時間に関係なく週初めへ戻す</summary>
        /// <example>捕食が確定し、所持品画面が閉じた後に呼ぶ</example>
        private void OnTransformation()
        {
            if (_isJudged || _issuedWeek <= 0) return;
            _isJudged = _isGameOver = _awaitingResult = true;
            _quotaView.Hide();
            _results.OnNext(new QuotaResult("怪物化", 0, 1, week: _issuedWeek, transformed: true));
        }

        /// <summary>保存済みノルマを二度目の発表なしで画面へ戻す</summary>
        /// <returns>週、期限、進捗の復元に成功した場合はtrue</returns>
        /// <example>起動時、または週初めへの復元後に呼ぶ</example>
        public bool RestoreQuotaFromSave()
        {
            if (_gameSave == null
                || !_gameSave.TryGetRestoredQuota(out int week, out int progress, out float deadline)
                || week < 0 || week >= _quotaData.Length || _quotaData[week] == null)
                return false;

            _isGameOver = false;
            _awaitingResult = false;
            _isJudged = false;
            _issuedWeek = week;
            _deadlineSeconds = deadline;
            _currentQuota.Value = _quotaData[week];
            _quotaService.StartQuota(_currentQuota.Value);
            if (!_quotaService.TryRestoreProgress(_currentQuota.Value, progress)) return false;
            _quotaView.SetProgress(progress, _currentQuota.Value.QuotaAmount);
            _quotaView.Present(_currentQuota.Value.QuotaExplain,
                week == 0 ? "明日の朝まで" : "一週間後の朝まで", false);
            // タイトルでは結果を開かず、朝のラジオで時計が停止していても拠点ロード時に判定する
            SceneManager.sceneLoaded -= OnResumeSceneLoaded;
            _deadlinePending = _gameProgress.GameSeconds.CurrentValue >= deadline;
            if (_deadlinePending)
            {
                SceneManager.sceneLoaded += OnResumeSceneLoaded;
            }
            return true;
        }

        /// <summary>再開先が読み込まれたら最後の釣果を含めて判定する</summary>
        /// <param name="scene">ロードしたシーン</param><param name="mode">ロード方式</param>
        /// <example>タイトルから続きの拠点を開いたときに呼ばれる</example>
        private void OnResumeSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "CampStage" && scene.name != "FishingStage") return;
            CheckMorningDeadline(_gameProgress.GameSeconds.CurrentValue);
        }

        /// <summary>会話履歴を残したまま新規開始のノルマを初期化する</summary>
        /// <example>GameSaveCoordinator.SessionResetから呼ばれる</example>
        private void ResetForNewGame()
        {
            SceneManager.sceneLoaded -= OnResumeSceneLoaded;
            _currentQuota.Value = null;
            _quotaService.StartQuota(null);
            _quotaView.Hide();
            _issuedWeek = -1;
            _deadlineSeconds = 0;
            _deadlinePending = false;
            _isGameOver = false;
            _awaitingResult = false;
            _isJudged = false;
        }

        /// <summary>発行中かつ判定前のノルマへ、売却に成功した収入を渡す</summary>
        /// <param name="amount">保存済みの売上金額</param>
        /// <example>共有の交換所サービスの売却成功通知から呼ばれる</example>
        private void CheckQuotaMoneyEarned(int amount)
        {
            if (_currentQuota.Value == null || _isJudged) return;
            _quotaService.RecordMoneyEarned(amount);
        }

        /// <summary>発行済みで判定前のノルマに釣果を加算する</summary>
        /// <param name="fishId">釣り上げた魚のItemId</param>
        /// <example>OnFishCaughtの購読から呼ぶ</example>
        private void CheckQuotaFishCaught(int fishId)
        {
            if (_currentQuota.Value == null || _isJudged) return;
            // 達成後の魚も所持品へ渡しつつ、練習ノルマの保存値は目標数に保つ
            if (_issuedWeek == 0 && _quotaService.Progress >= _currentQuota.Value.QuotaAmount) return;

            int previous = _quotaService.Progress;
            _quotaService.CheckCanApplyQuotaProgress(fishId, 1);
            if (_quotaService.Progress > previous)
                _quotaView.BounceProgress();
        }


        /// <summary>期限の朝7時を迎えたときだけ判定を固定し、結果UIへ一度通知する</summary>
        /// <param name="seconds">更新後の累積ゲーム秒数</param>
        /// <example>焚火で期限をまたいだ場合も同じ処理で判定する</example>
        private void CheckMorningDeadline(float seconds)
        {
            if (_currentQuota.Value == null || _isJudged || seconds < _deadlineSeconds) return;

            // 期限に進行中の釣りだけを完了させ、その釣果を判定に含める
            if (_fishingInProgress)
            {
                _deadlinePending = true;
                return;
            }

            // 通知が続いても判定を繰り返さず、この時点の進捗で結果を固定する
            SceneManager.sceneLoaded -= OnResumeSceneLoaded;
            _deadlinePending = false;
            _isJudged = true;
            if (_issuedWeek > 0) _rules?.EndWeek();
            _isGameOver = _quotaService.Progress < _currentQuota.Value.QuotaAmount;
            Debug.Log(_isGameOver
                ? $"[Quota] GameOver: ノルマ未達成 ({_quotaService.Progress}/{_currentQuota.Value.QuotaAmount})"
                : $"[Quota] 継続可能: ノルマ達成 ({_quotaService.Progress}/{_currentQuota.Value.QuotaAmount})");

            // 次のノルマへ置き換える前に、期限時点の結果を読めるようにする
            _awaitingResult = true;
            _quotaView.Hide();
            _results.OnNext(new QuotaResult(_currentQuota.Value.QuotaExplain,
                _quotaService.Progress, _currentQuota.Value.QuotaAmount,
                _tutorialController.IsCompleted && _issuedWeek == 4, _issuedWeek));
        }

        /// <summary>結果を確認した後、達成していれば次の本編ノルマを発行する</summary>
        /// <example>結果UIを閉じて入力所有権を返した後に呼ぶ</example>
        public void AcknowledgeResult()
        {
            if (!_awaitingResult) return;
            _awaitingResult = false;

            // 最終週の成功後は5週目を発行せず、契約を終える
            if (!_isGameOver && _issuedWeek == 4)
            {
                _currentQuota.Value = null;
                _quotaView.Hide();
                _gameSave?.UpdateQuotaState(-1, 0, false);
                return;
            }

            if (!_isGameOver) ShowOrdinalQuota(_gameProgress.CurrentWeek.CurrentValue);
        }



        private void OnTutorialStepChanged(TutorialStep step)
        {
            if (step == TutorialStep.GoNightFishing)
            {
                // 最初の夜釣りへ出る時に告知し、遭遇後の再出発では同じ期限と進捗を残す
                if (_gameProgress.IsRetryReturnPending || _currentQuota.Value == null || _issuedWeek != 0)
                    ShowTutorialNightQuota();
            }
            else if (step == TutorialStep.Completed && !_isGameOver && !_awaitingResult)
            {
                ShowOrdinalQuota(_gameProgress.CurrentWeek.CurrentValue);
            }
        }

        /// <summary>チュートリアル用設定の目標と初期進捗を表示する</summary>
        /// <example>夜釣りへ出発する段階で呼ぶ</example>
        private void ShowTutorialNightQuota()
        {
            // 夜に発行した練習ノルマの期限は、翌暦日の朝7時
            IssueQuota(0, 1, "明日の朝まで", !_gameProgress.IsRetryReturnPending);
            if (_gameSave != null && !_gameSave.CaptureTutorialStart())
                Debug.LogError("初回夜釣りの再挑戦地点を保存できない");
        }



        private void ShowOrdinalQuota(int currentWeek)
        {
            // チュートリアル中はノルマを変更しない
            if (!_tutorialController.IsCompleted) return;

            // 本編の未設定週では表示を閉じ、配列外アクセスを防ぐ
            if (currentWeek < 1 || currentWeek >= _quotaData.Length || _quotaData[currentWeek] == null)
            {
                _currentQuota.Value = null;
                _quotaView.Hide();
                _gameSave?.UpdateQuotaState(-1, 0, false);
                return;
            }

            IssueQuota(currentWeek, 7, "一週間後の朝まで");
        }

        /// <summary>進捗と判定を初期化し、中央発表または右上表示で目標を発行する</summary>
        /// <param name="week">設定配列の番号　0は練習、1以降は本編の週</param>
        /// <param name="day">何暦日後の朝7時を期限にするか</param>
        /// <param name="explanation">画面へ表示する期限の説明</param>
        /// <param name="announce">再挑戦の帰還会話を優先する場合はfalse</param>
        /// <example>再挑戦ではIssueQuota(0, 1, "明日の朝まで", false)を使う</example>
        private void IssueQuota(int week, int day, string explanation, bool announce = true)
        {
            if(week < 0F || week >= _quotaData.Length|| _quotaData[week] == null) return;
            // 再挑戦では前回の未達成と確認待ちを持ち越さない
            _isGameOver = false;
            _awaitingResult = false;
            _issuedWeek = week;
            _currentQuota.Value = _quotaData[week];
            SetMorningDeadline(day); // 何日後が期日か
            _quotaService.StartQuota(_currentQuota.Value);
            _quotaView.SetProgress(0,_currentQuota.Value.QuotaAmount);
            _quotaView.Present($"{_currentQuota.Value.QuotaExplain}", $"{explanation}", announce);
            _isJudged = false;
            _gameSave?.UpdateQuotaState(week, _deadlineSeconds, true);
            if (week > 0 && _gameSave != null && !_gameSave.CaptureWeekStart())
                Debug.LogError($"{week}週目の再挑戦点を保存できない");
        }

        /// <summary>現在の暦日を基準に、指定日数後の朝7時を期限に設定する</summary>
        /// <param name="daysLater">練習ノルマは1、本編の週ノルマは7</param>
        /// <example>本編開始の朝にSetMorningDeadline(7)を呼ぶ</example>
        private void SetMorningDeadline(int daysLater)
        {
            const double secondsPerDay = 24d * 3600d;
            double currentDay = Math.Floor(_gameProgress.GameSeconds.CurrentValue / secondsPerDay);
            double morning = currentDay * secondsPerDay + 7d * 3600d;
            if (_issuedWeek == 0 && _gameProgress.GameSeconds.CurrentValue < morning)
                _deadlineSeconds = morning;
            else
                _deadlineSeconds = (currentDay + daysLater) * secondsPerDay + 7d * 3600d;
            _deadlinePending = false;
            _isJudged = false;
        }



        /// <summary>発行済みノルマの進捗を表示へ反映する</summary>
        /// <param name="progress">現在の達成数</param>
        /// <example>OnProgressChangedの購読から呼ぶ</example>
        private void AdvanceProgress(int progress)
        {
            if (_currentQuota.Value == null) return;

            if (_issuedWeek == 0)
                _tutorialController.SetNightFishingQuotaProgress(progress, _currentQuota.Value.QuotaAmount);

            _quotaView.SetProgress(progress, _currentQuota.Value.QuotaAmount);
            _gameSave?.UpdateQuotaState(_issuedWeek, _deadlineSeconds, true);
        }



        /// <summary>Rootの破棄時にチュートリアルと時計と進捗と釣果の購読を解除する</summary>
        /// <example>VContainerがコンテナを破棄するときに呼ぶ</example>
        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnResumeSceneLoaded;
            _tutorialSubscription?.Dispose();
            _gameTimeSubscription?.Dispose();
            _quotaProgressSubscription?.Dispose();
            _results.Dispose();
            _fishCaughtSubscription?.Dispose();
            _exchangePoint.MoneyEarned -= CheckQuotaMoneyEarned;
            if (_gameSave != null) _gameSave.SessionReset -= ResetForNewGame;
            if (_rules != null)
            {
                _rules.FishingInProgress = false;
                _rules.Transformation -= OnTransformation;
            }
        }

    }
}
