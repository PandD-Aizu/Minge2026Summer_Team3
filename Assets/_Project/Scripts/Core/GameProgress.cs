using System;
using System.Collections.Generic;
using SaveSettings;
using R3;

namespace _Project.Scripts.Core
{
    public class GameProgress : IDisposable
    {
        // 共有時計に接続した本編の掟をシーン内の各処理から参照する
        public WeeklyRuleService Rules { get; internal set; }
        /// <summary>時計・本編開始日・進行フラグ・最後の釣果と帰還予約を保持する</summary>
        public sealed class Snapshot
        {
            internal readonly float Seconds;
            internal readonly int? MainStartDay;
            internal readonly StoryFlag[] Flags;
            internal readonly int? LastFish;
            internal readonly bool CaptureReturnPending;
            internal readonly int[] Discovered;

            /// <summary>進行の値とコピー済みフラグを保存点として保持する</summary>
            internal Snapshot(float seconds, int? mainStartDay, StoryFlag[] flags, int? lastFish, bool captureReturnPending, int[] discovered = null)
            {
                Seconds = seconds;
                MainStartDay = mainStartDay;
                Flags = flags;
                LastFish = lastFish;
                CaptureReturnPending = captureReturnPending;
                Discovered = discovered ?? Array.Empty<int>();
            }
        }

        private const float SecondsPerHour = 3600f;
        private const float SecondsPerDay = 24f * SecondsPerHour;

        public TimeOfDay CurrentTimeOfDay => GetTimeOfDay((int)(_gameSeconds.Value % SecondsPerDay / SecondsPerHour));
        private readonly ReactiveProperty<float> _gameSeconds = new(7f * SecondsPerHour);
        private readonly ReactiveProperty<int?> _mainGameStartDay = new(null);
        private readonly ReadOnlyReactiveProperty<int> _gameHours;
        private readonly ReadOnlyReactiveProperty<int> _currentDay;
        private readonly ReadOnlyReactiveProperty<int> _currentWeek;
        public ReadOnlyReactiveProperty<float> GameSeconds => _gameSeconds;
        public ReadOnlyReactiveProperty<int> GameHours => _gameHours;
        public ReadOnlyReactiveProperty<int> CurrentDay => _currentDay;
        public ReadOnlyReactiveProperty<int> CurrentWeek => _currentWeek;


        private readonly HashSet<int> _discovered = new();

        /// <summary>主人公が竿か網で獲得した魚種か返す</summary>
        public bool IsFishDiscovered(int id) => _discovered.Contains(id);

        /// <summary>主人公の獲得が確定する保存処理内で魚種を記録する</summary>
        public void DiscoverFish(int id) { if (id > 0) _discovered.Add(id); }

        private bool _isDisposed;
        public int? LastCaughtFishId { get; private set; }
        private readonly Subject<int> _fishCaught = new();
        public Observable<int> OnFishCaught => _fishCaught;

        /// <summary>チュートリアルの0週目・0日目7時から始まる時計と、本編の日付・週の購読を作成する</summary>
        /// <example>GameLifetimeScopeでSingleton登録して生成する</example>
        public GameProgress()
        {
            _gameHours = _gameSeconds
                .Select(seconds => (int)(seconds % SecondsPerDay / SecondsPerHour))
                .ToReadOnlyReactiveProperty();
            _currentDay = _gameSeconds
                .CombineLatest(_mainGameStartDay, (seconds, startDay) =>
                    startDay.HasValue ? (int)(seconds / (double)SecondsPerDay) - startDay.Value + 1 : 0)
                .ToReadOnlyReactiveProperty();
            _currentWeek = _currentDay
                .Select(day => day == 0 ? 0 : (day - 1) / 7 + 1)
                .ToReadOnlyReactiveProperty();
        }

        /// <summary>次に到来する朝7時を本編1週目・1日目として開始する すでに開始済みなら何もしない</summary>
        /// <exception cref="ObjectDisposedException">破棄後に呼び出した場合</exception>
        /// <example>チュートリアル最後のラジオ会話が完了したときにBeginMainGameを呼ぶ</example>
        public void BeginMainGame()
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(GameProgress));
            if (_mainGameStartDay.Value.HasValue) return;

            // 累積時間を保持して朝へ進め、その暦日を本編の日数計算の基準にする
            AdvanceGameTimeHours(7);
            _mainGameStartDay.Value = (int)(_gameSeconds.Value / (double)SecondsPerDay);
        }

        /// <summary>最後に釣り成功した魚を全釣り場で共有する 戻り値はなし</summary>
        /// <param name="fishId">インベントリへ追加した魚のItemId</param>
        /// <example>魚の追加に成功した直後にRecordFishCaught(fish.ItemId)を呼ぶ</example>
        public void RecordFishCaught(int fishId)
        {
            LastCaughtFishId = fishId;
            _fishCaught.OnNext(fishId);
        }

        private readonly Subject<TimeOfDay> _timeOfDayChanged = new();
        public Observable<TimeOfDay> TimeOfDayChanged => _timeOfDayChanged;

        private readonly HashSet<StoryFlag> storyFlags = new();
        /// <summary>未設定を除いた達成済みストーリーフラグの数</summary>
        public int CompletedFlagCount => storyFlags.Count - (storyFlags.Contains(StoryFlag.None) ? 1 : 0);
        private bool _captureReturnPending;
        /// <summary>捕獲演出の開始を購読者へ通知する</summary>
        public event System.Action CaptureStarted;

        /// <summary>捕獲演出の開始を進行中の補助処理へ通知する</summary>
        /// <example>GameOverPresenterが捕獲状態へ切り替えたときに呼ぶ</example>
        public void NotifyCaptureStarted() => CaptureStarted?.Invoke();
        private bool _retryReturnPending;
        public bool IsRetryReturnPending => _retryReturnPending;

        /// <summary>夜釣りへ戻す進行状態をコピーする</summary>
        /// <returns>後のフラグ追加に影響されない保存点</returns>
        /// <example>初回のGoNightFishingで一度だけ呼ぶ</example>
        public Snapshot CreateSnapshot()
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(GameProgress));
            var flags = new StoryFlag[storyFlags.Count];
            storyFlags.CopyTo(flags);
            var discovered = new int[_discovered.Count];
            _discovered.CopyTo(discovered);
            return new Snapshot(_gameSeconds.Value, _mainGameStartDay.Value, flags,
                LastCaughtFishId, _captureReturnPending, discovered);
        }

        /// <summary>時計、本編開始日、事実フラグ、最後の釣果を保存形式へ写す</summary>
        /// <returns>ロード後も使える進行データ</returns>
        /// <example>朝の自動保存やポーズ中の手動保存から呼ぶ</example>
        public GameProgressSaveData CapturePersistentData()
        {
            var data = new GameProgressSaveData
            {
                gameSeconds = _gameSeconds.Value,
                hasMainStartDay = _mainGameStartDay.Value.HasValue,
                mainStartDay = _mainGameStartDay.Value.GetValueOrDefault(),
                lastCaughtFishId = LastCaughtFishId.GetValueOrDefault(-1),
                captureReturnPending = _captureReturnPending
            };
            foreach (var flag in storyFlags) data.storyFlags.Add((int)flag);
            data.discoveredFishIds.AddRange(_discovered);
            return data;
        }

        /// <summary>保存済み時計と本編進行を検証してから一括復元する</summary>
        /// <param name="data">CapturePersistentDataで作成した値</param>
        /// <param name="error">無効な値があれば理由</param>
        /// <returns>復元できた場合はtrue</returns>
        /// <example>続きから開始するときに呼ぶ</example>
        public bool TryRestorePersistentData(GameProgressSaveData data, out string error)
        {
            error = "保存された進行データが無効";
            if (!IsValidPersistentData(data)) return false;

            var flags = new HashSet<StoryFlag>();
            foreach (int value in data.storyFlags)
            {
                if (!Enum.IsDefined(typeof(StoryFlag), value) || value == (int)StoryFlag.None
                    || !flags.Add((StoryFlag)value))
                    return false;
            }

            RestoreSnapshot(new Snapshot(data.gameSeconds,
                data.hasMainStartDay ? data.mainStartDay : (int?)null,
                new List<StoryFlag>(flags).ToArray(),
                data.lastCaughtFishId >= 0 ? data.lastCaughtFishId : (int?)null,
                data.captureReturnPending, data.discoveredFishIds?.ToArray()));
            error = null;
            return true;
        }

        /// <summary>進行保存の数値とフラグが復元可能か、副作用なしで検査する</summary>
        /// <param name="data">検査する進行状態</param>
        /// <returns>値が有効ならtrue</returns>
        /// <example>複数状態を反映する前の事前検証で呼ぶ</example>
        public static bool IsValidPersistentData(GameProgressSaveData data)
        {
            if (data == null || float.IsNaN(data.gameSeconds) || float.IsInfinity(data.gameSeconds)
                || data.gameSeconds < 0f || data.gameSeconds > ((double)int.MaxValue - 1) * SecondsPerDay
                || data.storyFlags == null || data.lastCaughtFishId < -1)
                return false;
            if (data.hasMainStartDay && (data.mainStartDay < 0
                || data.mainStartDay > Math.Floor(data.gameSeconds / SecondsPerDay)))
                return false;

            if (data.discoveredFishIds != null)
            {
                var ids = new HashSet<int>();
                foreach (int id in data.discoveredFishIds) if (id <= 0 || !ids.Add(id)) return false;
            }
            var flags = new HashSet<StoryFlag>();
            foreach (int value in data.storyFlags)
                if (!Enum.IsDefined(typeof(StoryFlag), value) || value == (int)StoryFlag.None
                    || !flags.Add((StoryFlag)value))
                    return false;
            return true;
        }

        /// <summary>新しいゲームの時計と本編フラグを初期状態へ戻す</summary>
        /// <example>タイトルから新規開始するときに呼ぶ</example>
        public void ResetForNewGame()
        {
            RestoreSnapshot(new Snapshot(7f * SecondsPerHour, null,
                Array.Empty<StoryFlag>(), null, false));
        }

        /// <summary>再挑戦の保存点へ時計と進行を戻し、照明などへ時間帯を通知する</summary>
        /// <param name="snapshot">CreateSnapshotで取得した保存点</param>
        /// <example>通常の時間加算と区別して、再挑戦時だけ呼ぶ</example>
        public void RestoreSnapshot(Snapshot snapshot)
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(GameProgress));
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            TimeOfDay previous = CurrentTimeOfDay;

            // 判定先が復元後のフラグと本編開始日を読める順序で更新する
            storyFlags.Clear();
            foreach (var flag in snapshot.Flags) storyFlags.Add(flag);
            LastCaughtFishId = snapshot.LastFish;
            _discovered.Clear();
            foreach (int id in snapshot.Discovered) _discovered.Add(id);
            _captureReturnPending = snapshot.CaptureReturnPending;
            _retryReturnPending = false;
            _mainGameStartDay.Value = snapshot.MainStartDay;
            _gameSeconds.Value = snapshot.Seconds;
            if (previous != CurrentTimeOfDay) _timeOfDayChanged.OnNext(CurrentTimeOfDay);
        }


        /// <summary>有限かつ非負のゲーム内経過秒数だけ進め、日時更新後に変更先の時間帯を通知する</summary>
        /// <param name="seconds">追加するゲーム内秒数 0は何もせず、負数・非有限値・日付のint上限超過は拒否する</param>
        /// <exception cref="ArgumentOutOfRangeException">秒数または更新後の累積時間が有効範囲外の場合</exception>
        /// <exception cref="ObjectDisposedException">破棄後に呼び出した場合</exception>
        /// <example>AdvanceGameTimeSeconds(2f * 3600f)でゲーム内の2時間を早送りする</example>
        public void AdvanceGameTimeSeconds(float seconds)
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(GameProgress));

            // 失敗時は時計と派生した日付を一切変更しない
            float targetSeconds = _gameSeconds.Value + seconds;
            if (seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)
                || float.IsInfinity(targetSeconds)
                || targetSeconds > ((double)int.MaxValue - 1) * SecondsPerDay)
            {
                throw new ArgumentOutOfRangeException(nameof(seconds), "有効な日付範囲内の有限かつ非負の秒数を指定する");
            }
            if (seconds == 0f) return;

            TimeOfDay previousTimeOfDay = CurrentTimeOfDay;
            _gameSeconds.Value = targetSeconds;

            // 日付・週を含む派生値の更新が終わってから、照明や敵へ最終的な時間帯を通知する
            if (previousTimeOfDay != CurrentTimeOfDay)
                _timeOfDayChanged.OnNext(CurrentTimeOfDay);
        }

        /// <summary>指定した時刻の次の到来まで進める 同時刻なら変更しない</summary>
        /// <param name="hours">到達先のゲーム内時刻 0から23の整数</param>
        /// <exception cref="ArgumentOutOfRangeException">時刻が0から23の範囲外の場合</exception>
        /// <example>8時からAdvanceGameTimeHours(12)で当日12時、19時からなら翌12時へ進む</example>
        public void AdvanceGameTimeHours(int hours)
        {
            AdvanceGameTimeHours(hours, false);
        }

        /// <summary>指定時刻まで進め、nextDayがtrueなら必ず翌日の指定時刻を選ぶ</summary>
        /// <param name="hours">到達先のゲーム内時刻 0から23の整数</param>
        /// <param name="nextDay">trueは翌日、falseは現在以降で最初の指定時刻</param>
        /// <exception cref="ArgumentOutOfRangeException">時刻または更新後の日付が有効範囲外の場合</exception>
        /// <example>7時にAdvanceGameTimeHours(7, true)を呼ぶと翌日7時へ進む</example>
        public void AdvanceGameTimeHours(int hours, bool nextDay)
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(GameProgress));
            AdvanceGameTimeSeconds(SecondsUntilHour(hours, nextDay));
        }

        /// <summary>時計を動かさずに指定時刻までの経過秒数を計算する</summary>
        /// <param name="hours">目標の時、0から23</param>
        /// <param name="nextDay">現在時刻に関係なく翌日を指定する場合true</param>
        /// <returns>指定時刻までのゲーム内秒数</returns>
        /// <example>初回釣果の保存時にSecondsUntilHour(17)を使う</example>
        internal float SecondsUntilHour(int hours, bool nextDay = false)
        {
            if (hours < 0 || hours > 23) throw new ArgumentOutOfRangeException(nameof(hours));

            // 同じ時間帯でも時刻を比較し、必要なら日付をまたいで前進する
            double currentSeconds = _gameSeconds.Value;
            double dayStart = Math.Floor(currentSeconds / SecondsPerDay) * SecondsPerDay;
            double targetSeconds = dayStart + hours * SecondsPerHour;
            if (nextDay || targetSeconds < currentSeconds) targetSeconds += SecondsPerDay;
            return (float)(targetSeconds - currentSeconds);
        }

        /// <summary>指定したゲーム内の経過時間だけ時計を早送りする</summary>
        /// <param name="gameHours">追加するゲーム内時間 小数も指定可能で、有限かつ非負であること</param>
        /// <exception cref="ArgumentOutOfRangeException">経過時間または更新後の日付が有効範囲外の場合</exception>
        /// <example>AdvanceGameTimeByHours(1.5f)で現在から1時間30分進める</example>
        public void AdvanceGameTimeByHours(float gameHours)
        {
            if (gameHours < 0f || float.IsNaN(gameHours) || float.IsInfinity(gameHours))
                throw new ArgumentOutOfRangeException(nameof(gameHours));

            AdvanceGameTimeSeconds(gameHours * SecondsPerHour);
        }

        /// <summary>指定時間帯の開始時刻まで時計を進める 過ぎていれば翌日を選ぶ</summary>
        /// <param name="timeOfDay">昼7時・夕方17時・夜19時・明け方4時の切り替え先</param>
        /// <exception cref="ArgumentOutOfRangeException">未定義の時間帯の場合</exception>
        /// <example>確認用ボタンからAdvanceToTimeOfDay(TimeOfDay.Night)を呼ぶ</example>
        public void AdvanceToTimeOfDay(TimeOfDay timeOfDay)
        {
            int hour = timeOfDay switch
            {
                TimeOfDay.Day => 7,
                TimeOfDay.Evening => 17,
                TimeOfDay.Night => 19,
                TimeOfDay.Dawn => 4,
                _ => throw new ArgumentOutOfRangeException(nameof(timeOfDay))
            };
            AdvanceGameTimeHours(hour);
        }

        /// <summary>捕獲から戻った後に再生する会話を予約する</summary>
        /// <example>FishingStageからCampStageへ移動する直前に呼ぶ</example>
        public void MarkCaptureReturn() => _captureReturnPending = true;

        /// <summary>捕獲からの帰還を一度だけ取り出す</summary>
        /// <returns>未処理の帰還があればtrue</returns>
        /// <example>CampStageの開始会話を選ぶときに呼ぶ</example>
        public bool ConsumeCaptureReturn()
        {
            if (!_captureReturnPending) return false;
            _captureReturnPending = false;
            return true;
        }

        /// <summary>シーン移動に失敗した場合の帰還予約を取り消す</summary>
        /// <example>CampStageを読み込めなかった場合に呼ぶ</example>
        public void ClearCaptureReturn() => _captureReturnPending = false;

        /// <summary>ノルマ失敗からキャンプへ戻った主人公の台詞を一度だけ予約する</summary>
        /// <example>状態復元後、CampStageを読み込む前に呼ぶ</example>
        public void MarkRetryReturn() => _retryReturnPending = true;

        /// <summary>再挑戦の帰還会話を一度だけ取り出す</summary>
        /// <returns>未処理の再挑戦帰還があればtrue</returns>
        /// <example>CampStageの開始会話を選ぶときに呼ぶ</example>
        public bool ConsumeRetryReturn()
        {
            if (!_retryReturnPending) return false;
            _retryReturnPending = false;
            return true;
        }

        /// <summary>キャンプ読み込み失敗時の帰還予約を取り消す</summary>
        /// <example>再読み込みに失敗したときに呼ぶ</example>
        public void ClearRetryReturn() => _retryReturnPending = false;

        /// <summary>時計を次の昼7時まで進め、変更があれば時間帯を通知する</summary>
        /// <example>StartDay()で昼の開始時刻へ進める 同じ7時なら変更しない</example>
        public void StartDay() => AdvanceToTimeOfDay(TimeOfDay.Day);

        /// <summary>時計を次の夕方17時まで進め、変更があればBGMと照明へ通知する</summary>
        /// <example>最初の昼釣りが完了したときにStartEvening()を呼ぶ</example>
        public void StartEvening() => AdvanceToTimeOfDay(TimeOfDay.Evening);

        /// <summary>時計を次の夜19時まで進め、変更があれば時間帯を通知する</summary>
        /// <example>StartNight()で次の夜の開始時刻へ進める</example>
        public void StartNight() => AdvanceToTimeOfDay(TimeOfDay.Night);

        /// <summary>時計を次の明け方4時まで進め、変更があれば照明や敵へ通知する</summary>
        /// <example>夜釣りから帰還したときにStartDawn()を呼ぶ</example>
        public void StartDawn() => AdvanceToTimeOfDay(TimeOfDay.Dawn);

        /// <summary>
        /// フラグを達成したらHashSetにStoryFlagを入れる
        /// </summary>
        /// <param name="storyFlag"></param>
        public void SetStoryFlag(StoryFlag storyFlag)
        {
            storyFlags.Add(storyFlag);
        }

        public bool HasStoryFlag(StoryFlag storyFlag)
        {
            return storyFlags.Contains(storyFlag);
        }

#if UNITY_EDITOR
        /// <summary>初回の昼釣りと交換を済ませ、初回夜の遭遇と釣果を確認前の状態に戻す</summary>
        /// <example>UnityのInspectorから同じ遭遇を繰り返し確認するときに呼ぶ</example>
        public void PrepareFirstNightFishingPreview()
        {
            SetStoryFlag(StoryFlag.FirstFishingCompleted);
            SetStoryFlag(StoryFlag.FirstExchangeCompleted);
            storyFlags.Remove(StoryFlag.FirstNightEncounterReturned);
            storyFlags.Remove(StoryFlag.FirstNightFishingCompleted);
            storyFlags.Remove(StoryFlag.FirstNightExchangeCompleted);
            ClearCaptureReturn();

            if (CurrentTimeOfDay != TimeOfDay.Night) StartNight();
        }
#endif

        /// <summary>
        /// ゲーム内時刻から、その時刻の時間帯を判定する
        /// </summary>
        /// <param name="hour">0から23のゲーム内時刻</param>
        /// <returns>指定時刻に対応する昼・夕方・夜・明け方</returns>
        /// <example>GetTimeOfDay(19)はTimeOfDay.Nightを返す</example>
        internal static TimeOfDay GetTimeOfDay(int hour)
        {
            if(hour >= 19 || hour < 4) return TimeOfDay.Night;
            if(hour >= 17) return TimeOfDay.Evening;
            if(hour >= 7)  return TimeOfDay.Day;
            return TimeOfDay.Dawn;
        }

        /// <summary>時計と時刻・日付・週の派生購読と時間帯通知を一度だけ解放する</summary>
        /// <example>Root破棄時、または検証のusing終了時に呼ばれる</example>
        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            _timeOfDayChanged.Dispose();
            _fishCaught.Dispose();
            _currentWeek.Dispose();
            _currentDay.Dispose();
            _mainGameStartDay.Dispose();
            _gameHours.Dispose();
            _gameSeconds.Dispose();
        }

    }
}
