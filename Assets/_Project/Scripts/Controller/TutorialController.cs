using System;
using _Project.Scripts.Core;
using SaveSettings;
using R3;

namespace Controller
{
    /// <summary>チュートリアル中に起きた出来事を受け取り、現在の段階を進める</summary>
    public class TutorialController : IDisposable
    {
        private readonly GameProgress _gameProgress;
        private readonly ClockController _clockController;
        private readonly Subject<TutorialStep> _stepChanged = new();
        private IDisposable _clockPause;
        private int _nightFishingQuotaProgress;
        private int _nightFishingQuotaTarget;

        public TutorialStep CurrentStep { get; private set; } = TutorialStep.TalkToRadioFirst;
        public Observable<TutorialStep> OnStepChanged => _stepChanged;
        public bool IsCompleted => CurrentStep == TutorialStep.Completed;
        public bool IsFirstRadioPending => CurrentStep == TutorialStep.TalkToRadioFirst;
        public bool IsFirstFishingPending => !_gameProgress.HasStoryFlag(StoryFlag.FirstFishingCompleted);
        public bool IsFirstCollectionAccessed { get; private set; }
        public RuleData SelectedFirstNightRule { get; private set; }

        /// <summary>現在のチュートリアル段階と初回ノルマを保存形式へ写す</summary>
        /// <returns>後から同じ案内段階へ戻せるデータ</returns>
        /// <example>GameSaveCoordinatorが朝やポーズで保存する</example>
        public TutorialSaveData CapturePersistentData() => new()
        {
            step = (int)CurrentStep,
            firstCollectionAccessed = IsFirstCollectionAccessed,
            nightFishingQuotaProgress = _nightFishingQuotaProgress,
            nightFishingQuotaTarget = _nightFishingQuotaTarget
        };

        /// <summary>保存済みの案内段階とノルマ進捗を検証して復元する</summary>
        /// <param name="data">CapturePersistentDataで作成した値</param>
        /// <param name="notify">既存の表示へ段階変更を通知する場合はtrue</param>
        /// <param name="error">無効な値があれば理由</param>
        /// <returns>復元できた場合はtrue</returns>
        /// <example>新規RootではnotifyをfalseにしてPresenterの初期化前に呼ぶ</example>
        public bool TryRestorePersistentData(TutorialSaveData data, bool notify, out string error)
        {
            error = "保存されたチュートリアルデータが無効";
            if (!IsValidPersistentData(data)) return false;

            var previous = CurrentStep;
            CurrentStep = (TutorialStep)data.step;
            // 旧セーブではラジオ後の段階から夜歩行の解放状態を復元する
            if (CurrentStep is TutorialStep.GoNightFishing or TutorialStep.SeeUpperBeing
                or TutorialStep.RetreatFromFirstNightEncounter or TutorialStep.FirstNightEncounterReturned
                or TutorialStep.ChooseFirstNightRule or TutorialStep.TalkToRadioAfterFirstNightPreparation
                or TutorialStep.CatchNightFish or TutorialStep.ReturnFromNightFishing
                or TutorialStep.TalkToRadioAfterNightFishing or TutorialStep.Completed)
                _gameProgress.SetStoryFlag(StoryFlag.NightWalkingUnlocked);
            IsFirstCollectionAccessed = data.firstCollectionAccessed;
            _nightFishingQuotaProgress = data.nightFishingQuotaProgress;
            _nightFishingQuotaTarget = data.nightFishingQuotaTarget;
            SelectedFirstNightRule = null;
            UpdateClockPause();
            if (notify && previous != CurrentStep) _stepChanged.OnNext(CurrentStep);
            error = null;
            return true;
        }

        /// <summary>保存された段階と初回ノルマが復元可能か、副作用なしで検査する</summary>
        /// <param name="data">検査するチュートリアル状態</param>
        /// <returns>値が有効ならtrue</returns>
        /// <example>ゲーム状態全体を変更する前に呼ぶ</example>
        public static bool IsValidPersistentData(TutorialSaveData data)
        {
            return data != null && Enum.IsDefined(typeof(TutorialStep), data.step)
                && data.nightFishingQuotaProgress >= 0 && data.nightFishingQuotaTarget >= 0
                && (data.nightFishingQuotaProgress <= data.nightFishingQuotaTarget
                    || data.nightFishingQuotaTarget == 0);
        }

        /// <summary>新規開始用にチュートリアル段階と初回状態を戻す</summary>
        /// <example>タイトルで新しいゲームを確定したときに呼ぶ</example>
        public void ResetForNewGame()
        {
            CurrentStep = TutorialStep.TalkToRadioFirst;
            IsFirstCollectionAccessed = false;
            SelectedFirstNightRule = null;
            _nightFishingQuotaProgress = 0;
            _nightFishingQuotaTarget = 0;
            UpdateClockPause();
            _stepChanged.OnNext(CurrentStep);
        }

        /// <summary>現在のチュートリアル段階で釣りを開始できるかを返す</summary>
        /// <returns>釣りを開始できる段階ならtrue</returns>
        /// <example>FishingSpotと釣りPresenterで入力制限に使う</example>
        public bool CanStartFishing => IsCompleted
            || CurrentStep == TutorialStep.CatchDayFish
            || CurrentStep == TutorialStep.CatchNightFish;

        /// <summary>初回夜はキャストだけ許可し、着水後は遭遇へ進める</summary>
        public bool CanCast => CanStartFishing || IsFirstNightCastPending;

        /// <summary>通常の釣りの代わりに初回遭遇へつなぐキャストを待っているか</summary>
        public bool IsFirstNightCastPending => CurrentStep == TutorialStep.SeeUpperBeing;

        /// <summary>初回夜の遭遇が通常の追跡と捕獲に優先する区間か</summary>
        public bool ControlsFirstNightEncounter => IsFirstNightCastPending
            || CurrentStep == TutorialStep.RetreatFromFirstNightEncounter;

        /// <summary>保存点の集荷所案内状態を戻し、夜釣りの出発と練習ノルマをやり直す</summary>
        /// <param name="collectionAccessed">保存点で集荷所へアクセス済みだったか</param>
        /// <example>進行データの復元後、釣り場を読み込む前に呼ぶ</example>
        public void RestoreNightFishing(bool collectionAccessed)
        {
            IsFirstCollectionAccessed = collectionAccessed;
            CurrentStep = TutorialStep.GoNightFishing;
            UpdateClockPause();
            // 読み込みの再試行でも練習ノルマを発行し直すため、同じ段階でも通知する
            _stepChanged.OnNext(CurrentStep);
        }

        /// <summary>初回釣果後に集荷所へアクセスしたことを記録し、帰還ナビを終了する</summary>
        /// <example>集荷所の操作入力を受け取ったときに呼ぶ</example>
        public void NotifyCollectionAccessed()
        {
            // 初回の魚を釣る前の操作では帰還案内を終了しない
            if (IsFirstFishingPending) return;

            IsFirstCollectionAccessed = true;
        }

        /// <summary>時間帯などのゲーム進行データを受け取る</summary>
        /// <param name="gameProgress">日数や時間帯を保持する進行データ</param>
        /// <param name="clockController">チュートリアル中の時計を停止する共有Controller</param>
        /// <example>GameLifetimeScopeでSingleton登録して生成する</example>
        public TutorialController(GameProgress gameProgress, ClockController clockController)
        {
            _gameProgress = gameProgress;
            _clockController = clockController;
            UpdateClockPause();
        }

        /// <summary>ラジオに話しかけたことを通知し、該当する段階なら次へ進める</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>ラジオ用のTriggerが会話完了後に呼ぶ</example>
        public bool NotifyRadioInteracted()
        {
            if (TryAdvance(TutorialStep.TalkToRadioFirst, TutorialStep.CatchDayFish)) return true;
            if (TryAdvance(TutorialStep.TalkToRadioBeforeFirstExchange, TutorialStep.ExchangeFirstFish)) return true;
            if (CurrentStep == TutorialStep.TalkToRadioAfterFirstExchange)
            {
                _gameProgress.SetStoryFlag(StoryFlag.NightWalkingUnlocked);
                return TryAdvance(TutorialStep.TalkToRadioAfterFirstExchange, TutorialStep.GoNightFishing);
            }
            if (TryAdvance(TutorialStep.FirstNightEncounterReturned, TutorialStep.GoNightFishing)) return true;
            if (TryAdvance(TutorialStep.TalkToRadioAfterFirstNightPreparation, TutorialStep.GoNightFishing)) return true;
            return TryAdvance(TutorialStep.TalkToRadioAfterNightFishing, TutorialStep.Completed);
        }

        /// <summary>初回の夜に選んだ掟を保存し、準備後の再出発段階へ進める</summary>
        /// <param name="rule">今夜に選ぶ掟</param>
        /// <returns>掟を保存して段階を進めた場合はtrue</returns>
        /// <example>夜の掟選択画面で決定したときに呼ぶ</example>
        public bool SelectFirstNightRule(RuleData rule)
        {
            if (CurrentStep != TutorialStep.ChooseFirstNightRule) return false;
            if (rule == null || rule.ruleType != RuleType.TutorialNarrative) return false;

            SelectedFirstNightRule = rule;
            SetStep(TutorialStep.TalkToRadioAfterFirstNightPreparation);
            return true;
        }

        /// <summary>ラジオ会話の条件を現在のチュートリアル段階と達成済みフラグで確認する</summary>
        /// <param name="requiredStep">条件にするチュートリアル段階。指定しない場合は段階を確認しない</param>
        /// <param name="requiredFlag">条件にする達成済みフラグ。指定しない場合はフラグを確認しない</param>
        /// <returns>指定された全条件を満たす場合はtrue</returns>
        /// <example>ラジオ会話候補を選ぶ前に呼ぶ</example>
        public bool CanPlayRadioDialogue(TutorialStep? requiredStep, StoryFlag? requiredFlag)
        {
            if (requiredStep.HasValue && CurrentStep != requiredStep.Value) return false;
            if (requiredFlag.HasValue && !_gameProgress.HasStoryFlag(requiredFlag.Value)) return false;

            return true;
        }

        /// <summary>初回交換前のラジオ案内が終わるまで交換画面を開かせない</summary>
        /// <returns>交換画面を開いてよい段階ならtrue</returns>
        /// <example>ExchangePointPresenterが集荷所への入力時に確認する</example>
        public bool CanOpenExchangePoint()
        {
            return CurrentStep != TutorialStep.TalkToRadioBeforeFirstExchange;
        }

        /// <summary>ラジオ会話の終了を受け取り、設定された事実フラグと進行を反映する</summary>
        /// <param name="advanceTutorial">会話後にラジオ接触による段階遷移を行う場合はtrue</param>
        /// <param name="completedFlag">会話終了でONにするフラグ。変更しない場合はnull</param>
        /// <returns>フラグまたはチュートリアル段階を更新した場合はtrue</returns>
        /// <example>指定会話が正常終了した直後に呼ぶ</example>
        public bool NotifyRadioDialogueCompleted(bool advanceTutorial, StoryFlag? completedFlag)
        {
            var changed = false;

            if (completedFlag.HasValue && !_gameProgress.HasStoryFlag(completedFlag.Value))
            {
                _gameProgress.SetStoryFlag(completedFlag.Value);
                changed = true;
            }

            if (advanceTutorial && NotifyRadioInteracted()) changed = true;

            return changed;
        }

        /// <summary>釣り場への到着を通知し、夜釣りの出発段階から進行する</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>FishingStage開始時のPresenterやSensorから呼ぶ</example>
        public bool NotifyEnteredFishingStage()
        {
            var nextStep = _gameProgress.HasStoryFlag(StoryFlag.FirstNightEncounterReturned)
                ? TutorialStep.CatchNightFish
                : TutorialStep.SeeUpperBeing;
            return TryAdvance(TutorialStep.GoNightFishing, nextStep);
        }

#if UNITY_EDITOR
        /// <summary>Play中の進行を初回夜のキャスト直前に合わせる</summary>
        /// <example>確認ボタンでFishingStageを開き直した直後に呼ぶ</example>
        public void PrepareFirstNightFishingPreview()
        {
            IsFirstCollectionAccessed = true;
            SelectedFirstNightRule = null;
            SetStep(TutorialStep.SeeUpperBeing);
            _gameProgress.PrepareFirstNightFishingPreview();
        }
#endif

        /// <summary>初回夜の着水を受けて上位存在との遭遇と撤退の段階へ進める</summary>
        /// <returns>初回遭遇中で段階を進めた場合はtrue</returns>
        /// <example>初回夜の浮きが着水した直後に呼ぶ</example>
        public bool NotifyFirstNightEncounter()
        {
            return TryAdvance(TutorialStep.SeeUpperBeing, TutorialStep.RetreatFromFirstNightEncounter);
        }

        /// <summary>帰還の読み込みに失敗したときだけ投げ直せる段階へ戻す</summary>
        /// <example>CampStageへの帰還が完了しなかった場合に呼ぶ</example>
        public void RetryFirstNightEncounter()
        {
            TryAdvance(TutorialStep.RetreatFromFirstNightEncounter, TutorialStep.SeeUpperBeing);
        }

        private const int FirstCatchReturnHour = 17;

        /// <summary>初回昼の釣果と一緒に、結果演出後の帰還状態を保存用コピーに反映する</summary>
        /// <param name="data">今回の釣果を含む進行のコピー</param>
        /// <example>竿で獲得した魚の保存直前に呼ぶ</example>
        internal void PrepareFirstCatchSave(GameplaySaveData data)
        {
            if (CurrentStep != TutorialStep.CatchDayFish) return;
            data.tutorial.step = (int)TutorialStep.ReturnToCollectionAtNight;
            data.progress.gameSeconds += _gameProgress.SecondsUntilHour(FirstCatchReturnHour);
            if (!data.progress.storyFlags.Contains((int)StoryFlag.FirstFishingCompleted))
                data.progress.storyFlags.Add((int)StoryFlag.FirstFishingCompleted);
        }

        /// <summary>釣果を通知し、初回昼だけ一匹目で帰還案内へ進める</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>ミニゲーム成功後に呼ぶ</example>
        public bool NotifyFishCaught()
        {
            if (CurrentStep == TutorialStep.CatchDayFish)
            {
                _gameProgress.SetStoryFlag(StoryFlag.FirstFishingCompleted);
                // 帰還までを夕方とし、キャンプ到着時に夜へ進める
                _gameProgress.AdvanceGameTimeHours(FirstCatchReturnHour);
                SetStep(TutorialStep.ReturnToCollectionAtNight);
                return true;
            }

            if (CurrentStep == TutorialStep.CatchNightFish)
            {
                // 夜の釣果はノルマ表示へ反映し、釣り終了はキャンプへの手動帰還で決める
                return false;
            }

            return false;
        }

        /// <summary>発行中の初回夜ノルマの進捗を釣りの案内状態へ反映する</summary>
        /// <param name="caught">ノルマに加算された現在の釣果数</param>
        /// <param name="required">夜ノルマの目標数　0なら未発行として完了扱いにしない</param>
        /// <example>QuotaPresenterが発行時と進捗更新時に呼ぶ</example>
        public void SetNightFishingQuotaProgress(int caught, int required)
        {
            _nightFishingQuotaTarget = Math.Max(0, required);
            _nightFishingQuotaProgress = _nightFishingQuotaTarget > 0
                ? Math.Min(_nightFishingQuotaTarget, Math.Max(0, caught))
                : 0;
        }

        /// <summary>集荷所への帰還を通知し、初回撤退は同じ夜を保ち、釣果帰還は時間を進める</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>CampStageへ戻ったときのPresenterやSensorから呼ぶ</example>
        public bool NotifyReturnedToCollection()
        {
            if (CurrentStep == TutorialStep.RetreatFromFirstNightEncounter)
            {
                _gameProgress.SetStoryFlag(StoryFlag.FirstNightEncounterReturned);
                SetStep(TutorialStep.FirstNightEncounterReturned);
                return true;
            }

            if (CurrentStep == TutorialStep.ReturnToCollectionAtNight)
            {
                _gameProgress.AdvanceGameTimeHours(19);
                SetStep(TutorialStep.TalkToRadioBeforeFirstExchange);
                return true;
            }

            if (CurrentStep == TutorialStep.CatchNightFish)
            {
                // 達成後の帰還だけを夜釣り完了とし、未達なら同じ夜へ戻れるよう状態を保つ
                if (_nightFishingQuotaTarget <= 0 || _nightFishingQuotaProgress < _nightFishingQuotaTarget)
                    return false;

                _gameProgress.SetStoryFlag(StoryFlag.FirstNightFishingCompleted);
                // 期限の朝に帰還した場合は同じ朝のまま報告へ進める
                if (_gameProgress.GameHours.CurrentValue < 7 || _gameProgress.GameHours.CurrentValue >= 19)
                    _gameProgress.AdvanceGameTimeHours(4);
                SetStep(TutorialStep.TalkToRadioAfterNightFishing);
                return true;
            }

            if (CurrentStep != TutorialStep.ReturnFromNightFishing) return false;

            // 最後のラジオ会話を翌4時に行い、時計・日付・明け方の見た目を一致させる
            _gameProgress.AdvanceGameTimeHours(4);
            SetStep(TutorialStep.TalkToRadioAfterNightFishing);
            return true;
        }

        /// <summary>初回の魚の取引と同時に保存する次の案内段階を設定する</summary>
        /// <param name="data">確定前の進行スナップショット</param>
        /// <example>魚の売却や直接交換の保存時に呼ぶ</example>
        internal void PrepareFirstExchangeSave(GameplaySaveData data)
        {
            if (CurrentStep != TutorialStep.ExchangeFirstFish) return;
            data.tutorial.step = (int)TutorialStep.TalkToRadioAfterFirstExchange;
            if (!data.progress.storyFlags.Contains((int)StoryFlag.FirstExchangeCompleted))
                data.progress.storyFlags.Add((int)StoryFlag.FirstExchangeCompleted);
        }

        /// <summary>交換が完了したことを通知し、夜釣りへ進める</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>交換成功後に呼ぶ</example>
        public bool NotifyExchangeCompleted()
        {
            if (CurrentStep != TutorialStep.ExchangeFirstFish) return false;

            _gameProgress.SetStoryFlag(StoryFlag.FirstExchangeCompleted);
            SetStep(TutorialStep.TalkToRadioAfterFirstExchange);
            return true;
        }

        /// <summary>上位存在を見たことを通知し、夜の釣り段階へ進める</summary>
        /// <returns>チュートリアルが進んだ場合はtrue</returns>
        /// <example>上位存在のAreaSensorや演出完了後に呼ぶ</example>
        public bool NotifyUpperBeingSeen()
        {
            return TryAdvance(TutorialStep.SeeUpperBeing, TutorialStep.CatchNightFish);
        }

        /// <summary>現在の段階が一致した場合だけ次の段階へ進める</summary>
        /// <param name="expected">進行前に期待する段階</param>
        /// <param name="next">進行後の段階</param>
        /// <returns>段階を進めた場合はtrue</returns>
        /// <example>TryAdvance(TutorialStep.CatchDayFish, TutorialStep.ReturnToCollectionAtNight)</example>
        private bool TryAdvance(TutorialStep expected, TutorialStep next)
        {
            if (CurrentStep != expected) return false;

            SetStep(next);
            return true;
        }

        /// <summary>段階を更新し、変更があれば通知する</summary>
        /// <param name="next">次の段階</param>
        /// <example>チュートリアル進行時に呼ぶ</example>
        private void SetStep(TutorialStep next)
        {
            if (CurrentStep == next) return;

            CurrentStep = next;
            // 完了通知を受け取る側が、本編の朝と1週目・1日目を参照できるよう先に更新する
            if (next == TutorialStep.Completed)
                _gameProgress.BeginMainGame();

            UpdateClockPause();
            _stepChanged.OnNext(next);
        }

        /// <summary>最初のラジオ確認前だけ時計を止め、以後の毎朝の開始はDayStartControllerへ委ねる</summary>
        /// <example>初期化時とSetStepから呼び、他の会話や画面の停止要求は維持する</example>
        private void UpdateClockPause()
        {
            // 会話そのものの停止や毎朝のラジオ待ちは、それぞれの所有者が管理する
            if (CurrentStep != TutorialStep.TalkToRadioFirst)
            {
                _clockPause?.Dispose();
                _clockPause = null;
            }
            else
            {
                _clockPause ??= _clockController.Pause();
            }
        }

        /// <summary>Root破棄時にチュートリアルが所有する停止要求と段階通知を解放する</summary>
        /// <example>GameLifetimeScopeの破棄時、検証ではusingで呼ぶ</example>
        public void Dispose()
        {
            _clockPause?.Dispose();
            _clockPause = null;
            _stepChanged.Dispose();
        }
    }
}
