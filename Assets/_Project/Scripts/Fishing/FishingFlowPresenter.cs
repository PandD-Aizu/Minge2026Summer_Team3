
using System;
using System.Threading;
using _Project.Scripts.Data.Fish;
using Controller;
using Cysharp.Threading.Tasks;
using FMODServices;
using FMODSettings;
using Fishing;
using Input;
using MiniGame;
using R3;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Quota;
using SaveSettings;
using Upgrades;
using _Project.Scripts.Data;

namespace _Project.Scripts.Fishing
{
    public enum FishingState
    {
        Idle,
        Casting,
        Waiting,
        Biting,
        Playing,
        Result
    }

    public sealed class FishingFlowPresenter : IDisposable
    {
        private readonly PlayerInputReader _reader;
        private readonly PlayerInputAction _input;
        private readonly InputModeService _mode;
        private readonly FishingBiteController _bite;
        private readonly MiniGameFlowPresenter _games;
        private readonly MiniGameResultPresenter _results;
        private readonly TutorialController _tutorial;
        private readonly FMODSEService _se;
        private readonly FishingCastView _cast;
        private readonly FirstNightEncounterSequence _firstNightEncounter;
        private readonly UpgradeService _upgrades;
        private readonly GameSaveCoordinator _save;
        private readonly QuotaPresenter _quota;
        private readonly ClockController _clock;
        private readonly EconomyAssets _assets;

        private GameObject _notice;
        private CancellationTokenSource _session;
        private bool _disposed;

        public FishingState State { get; private set; }
        public bool IsFishing => _session != null;

        public FishingFlowPresenter(
            PlayerInputReader reader,
            PlayerInputAction input,
            InputModeService mode,
            FishingBiteController bite,
            MiniGameFlowPresenter games,
            MiniGameResultPresenter results,
            TutorialController tutorial,
            FMODSEService se,
            FirstNightEncounterSequence firstNightEncounter,
            UpgradeService upgrades,
            GameSaveCoordinator save,
            QuotaPresenter quota,
            ClockController clock,
            EconomyAssets assets)
        {
            _reader = reader;
            _input = input;
            _mode = mode;
            _bite = bite;
            _games = games;
            _results = results;
            _tutorial = tutorial;
            _se = se;
            _cast = reader.GetComponent<FishingCastView>();
            _firstNightEncounter = firstNightEncounter;
            _upgrades = upgrades;
            _save = save;
            _quota = quota;
            _clock = clock;
            _assets = assets;
        }

        /// <summary>通常の釣りを開始する</summary>
        public void StartFishing(
            FishDefinition fish,
            FishingSpot spot,
            FishingTargetProvider targets = null)
        {
            StartFishingInternal(fish, spot, targets, false);
        }

        /// <summary>デバッグ用に食いつきを確定させて釣りを開始する</summary>
        public void StartFishingForDebug(
            FishDefinition fish,
            FishingSpot spot)
        {
            Debug.Log("デバッグ釣り：開始要求");
            StartFishingInternal(fish, spot, null, true);
        }

        private void StartFishingInternal(
            FishDefinition fish,
            FishingSpot spot,
            FishingTargetProvider targets,
            bool forceHooked)
        {
            if (_disposed)
            {
                Debug.LogWarning("釣り開始失敗：Presenterが破棄されています");
                return;
            }

            if (IsFishing)
            {
                Debug.LogWarning("釣り開始失敗：すでに釣り中です");
                return;
            }

            if (!_reader.CanStartGameplayAction)
            {
                Debug.LogWarning("釣り開始失敗：CanStartGameplayActionがfalseです");
                return;
            }

            // 通常の釣りではチュートリアルの許可を確認する。
            // デバッグ釣りではこの条件をスキップする。
            if (!forceHooked && !_tutorial.CanCast)
            {
                Debug.LogWarning("釣り開始失敗：Tutorial.CanCastがfalseです");
                return;
            }

            if (fish == null)
            {
                Debug.LogWarning("釣り開始失敗：FishDefinitionが未設定です");
                return;
            }

            if (spot == null)
            {
                Debug.LogWarning("釣り開始失敗：FishingSpotが未設定です");
                return;
            }

            if (_cast == null || !_cast.IsConfigured)
            {
                Debug.LogError("釣り道具の参照を設定してください");
                return;
            }

            // 特殊釣り場の確認
            if (spot.TargetProvider != null &&
                spot.TargetProvider.IsSpecialSpot)
            {
                if (!_quota.IsActiveSpecialQuota(fish))
                {
                    Debug.LogWarning("釣り開始失敗：特殊クォータが有効ではありません");
                    return;
                }

                if (!_upgrades.LargeFishingGearEnabled)
                {
                    Debug.LogWarning("釣り開始失敗：大型用釣り具がありません");
                    ShowGearNotice();
                    return;
                }

                if (!_games.CanPlay(spot.TargetProvider.SpecialFirstGame) ||
                    !_games.CanPlay(spot.TargetProvider.SpecialSecondGame))
                {
                    Debug.LogError("大型アカエイの専用ゲーム設定が無効です");
                    return;
                }
            }

            // 釣り場を確保
            var reservation = forceHooked
    ? spot.TryReserveForDebug()
    : spot.TryReserve();

            if (reservation == null)
            {
                Debug.LogWarning("釣り開始失敗：FishingSpotの予約に失敗しました");
                return;
            }

            Debug.Log("釣り開始：FishingSpotの予約成功");

            // 釣り回数の開始
            if (!_quota.TryBeginFishing())
            {
                Debug.LogWarning("釣り開始失敗：TryBeginFishingに失敗しました");
                reservation.Dispose();
                return;
            }

            Debug.Log("釣り開始：釣り回数の開始成功");

            // セッション生成
            _session = CancellationTokenSource.CreateLinkedTokenSource(
                _reader.GetCancellationTokenOnDestroy(),
                spot.GetCancellationTokenOnDestroy());

            Debug.Log("釣り開始：RunWithQuotaAsyncを実行します");

            RunWithQuotaAsync(
                fish,
                spot,
                reservation,
                _session,
                targets,
                forceHooked).Forget();
        }

        /// <summary>釣り終了後にクォータを解放する</summary>
        private async UniTask RunWithQuotaAsync(
            FishDefinition fish,
            FishingSpot spot,
            IDisposable reservation,
            CancellationTokenSource session,
            FishingTargetProvider targets,
            bool forceHooked)
        {
            try
            {
                await RunAsync(
                    fish,
                    spot,
                    reservation,
                    session,
                    targets,
                    forceHooked);
            }
            finally
            {
                _quota.EndFishing();
            }
        }

        /// <summary>キャストから結果までの釣り処理</summary>
        private async UniTask RunAsync(
            FishDefinition fish,
            FishingSpot spot,
            IDisposable reservation,
            CancellationTokenSource session,
            FishingTargetProvider targets,
            bool forceHooked)
        {
            var token = session.Token;

            var specialTargets = spot.TargetProvider;
            bool special = specialTargets != null &&
                           specialTargets.IsSpecialSpot;

            using var clockPause = special ? _clock.Pause() : null;

            bool fishAdded = false;
            bool wasPlayerEnabled = _input.Player.enabled;
            bool firstNightCast = _tutorial.IsFirstNightCastPending;

            var movement = _reader.BlockMovement();

            using var monitor = Observable.EveryUpdate().Subscribe(_ =>
            {
                if (_reader == null ||
                    !_reader.isActiveAndEnabled ||
                    _reader.IsGameplayInputBlocked ||
                    spot == null ||
                    !spot.isActiveAndEnabled ||
                    _cast == null ||
                    !_cast.isActiveAndEnabled ||
                    (Time.timeScale > 0 &&
                     _input.MiniGame.Cancel.WasPressedThisFrame()))
                {
                    Debug.Log("釣り処理：中断条件を検知しました");
                    session.Cancel();
                }
            });

            try
            {
                Debug.Log("釣り処理：RunAsync開始");

                _mode.SwitchToMiniGame();

                State = FishingState.Casting;
                Debug.Log("釣り処理：Casting開始");

                var castPosition = spot.CastPosition;

                // デバッグ時は初回夜イベントをスキップ
                using var encounterShot =
                    !forceHooked && firstNightCast
                        ? _firstNightEncounter.BeginCast(castPosition)
                        : null;

                _se.PlayOneShot(
                    FMODEventPath.SE_FISH_ROD_SWING.Reference);

                _cast.BeginCast(castPosition);

                Debug.Log("釣り処理：キャスト開始");

                await UniTask.WaitUntil(
                    () => _cast.HasLanded,
                    cancellationToken: token);

                Debug.Log("釣り処理：キャスト着水");

                // 通常プレイ時の初回夜イベント
                if (encounterShot != null)
                {
                    monitor.Dispose();

                    await _firstNightEncounter.PlayAfterLandingAsync(
                        encounterShot,
                        token);

                    return;
                }

                State = FishingState.Waiting;

                bool hooked;

                if (forceHooked)
                {
                    State = FishingState.Biting;
                    hooked = true;

                    Debug.Log("釣り処理：デバッグ強制ヒット");
                }
                else
                {
                    Debug.Log("釣り処理：食いつき待機開始");

                    hooked = await _bite.PlayAsync(
                        _cast,
                        spot,
                        () => State = FishingState.Biting,
                        token);
                }

                token.ThrowIfCancellationRequested();

                if (!hooked)
                {
                    Debug.Log("釣り処理：魚が食いつきませんでした");
                }

                MiniGameResult result = MiniGameResult.Miss;

                if (hooked)
                {
                    State = FishingState.Playing;

                    Debug.Log("釣り処理：ミニゲーム開始");

                    if (special)
                    {
                        result = await _games.PlayConfiguredAsync(
                            specialTargets.SpecialFirstGame,
                            fish,
                            token);

                        token.ThrowIfCancellationRequested();

                        if (result == MiniGameResult.Good ||
                            result == MiniGameResult.Great)
                        {
                            result = await _games.PlayConfiguredAsync(
                                specialTargets.SpecialSecondGame,
                                fish,
                                token);
                        }
                    }
                    else
                    {
                        result = await _games.PlayAsync(fish, token);
                    }

                    Debug.Log($"釣り処理：ミニゲーム終了 結果={result}");
                }

                token.ThrowIfCancellationRequested();

                State = FishingState.Result;

                // 特殊釣り場の結果処理
                if (special &&
                    (result == MiniGameResult.Good ||
                     result == MiniGameResult.Great))
                {
                    await _cast.PlayRetrieveAsync(
                        fish.ItemImage,
                        token);

                    token.ThrowIfCancellationRequested();

                    fishAdded = _save.TrySaveFinalCatch(fish);

                    if (fishAdded)
                    {
                        _quota.CompleteSpecialQuota(fish);
                    }
                }
                else
                {
                    // 通常の釣果・結果処理
                    fishAdded = await _results.PlayResultAsync(
                        result,
                        fish,
                        token,
                        (count, extras, retrieveToken) =>
                            _cast.PlayRetrieveAsync(
                                result == MiniGameResult.Miss
                                    ? null
                                    : fish.ItemImage,
                                retrieveToken,
                                extras,
                                count),
                        targets,
                        _tutorial.CurrentStep == TutorialStep.CatchDayFish);
                }

                Debug.Log($"釣り処理：結果処理終了 fishAdded={fishAdded}");
            }
            catch (OperationCanceledException)
            {
                Debug.Log("釣り処理：キャンセルされました");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                monitor.Dispose();

                if (_cast != null)
                {
                    _cast.Hide();
                }

                reservation.Dispose();
                movement.Dispose();

                _input.MiniGame.Disable();

                if (!_disposed &&
                    wasPlayerEnabled &&
                    _reader != null &&
                    _reader.isActiveAndEnabled &&
                    !_reader.IsGameplayInputBlocked)
                {
                    _mode.SwitchToPlayer();
                }

                _session = null;
                session.Dispose();

                State = FishingState.Idle;

                Debug.Log("釣り処理：終了・後始末完了");
            }

            if (fishAdded)
            {
                _tutorial.NotifyFishCaught();
            }
        }

        /// <summary>シーン終了時に釣りを中断する</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            _session?.Cancel();

            if (_notice != null)
            {
                UnityEngine.Object.Destroy(_notice);
            }
        }

        /// <summary>大型用釣り具が必要なことを表示する</summary>
        private void ShowGearNotice()
        {
            if (_notice != null)
            {
                UnityEngine.Object.Destroy(_notice);
            }

            _notice = new GameObject(
                "Large fishing gear notice",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler));

            var canvas = _notice.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;

            var scaler = _notice.GetComponent<CanvasScaler>();
            scaler.uiScaleMode =
                CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution =
                new Vector2(1920, 1080);

            var label = new GameObject(
                "Message",
                typeof(RectTransform))
                .AddComponent<TextMeshProUGUI>();

            label.transform.SetParent(_notice.transform, false);

            if (_assets.Font != null)
            {
                label.font = _assets.Font;
            }

            label.text = "大物用釣り具が必要";
            label.fontSize = 36;
            label.color = Color.white;
            label.outlineWidth = 0.25f;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;

            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0.25f, 0.15f);
            rect.anchorMax = new Vector2(0.75f, 0.23f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            UnityEngine.Object.Destroy(_notice, 2.5f);
        }
    }
}
