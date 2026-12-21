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
    public enum FishingState { Idle, Casting, Waiting, Biting, Playing, Result }

    /// <summary>一回の釣りに必要な対象魚、入力、道具、結果処理の寿命をまとめて所有する</summary>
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

        /// <summary>釣りシーンの共通サービスを受け取る</summary>
        /// <param name="reader">移動と外部イベントの操作制限</param>
        /// <param name="input">共有入力</param>
        /// <param name="mode">入力マップ切替</param>
        /// <param name="bite">共通の食いつき</param>
        /// <param name="games">個別ゲームの抽選と実行</param>
        /// <param name="results">魚の獲得と結果表示</param>
        /// <param name="tutorial">初回釣果の進行</param>
        /// <param name="se">キャスト音</param>
        /// <param name="firstNightEncounter">初回夜だけ着水から帰還までを進める演出</param>
        /// <example>FishingSceneLifetimeScopeから生成する</example>
        public FishingFlowPresenter(PlayerInputReader reader, PlayerInputAction input, InputModeService mode,
            FishingBiteController bite, MiniGameFlowPresenter games, MiniGameResultPresenter results,
            TutorialController tutorial, FMODSEService se, FirstNightEncounterSequence firstNightEncounter,
            UpgradeService upgrades, GameSaveCoordinator save, QuotaPresenter quota, ClockController clock, EconomyAssets assets)
        {
            _reader = reader; _input = input; _mode = mode; _bite = bite;
            _games = games; _results = results; _tutorial = tutorial; _se = se;
            _cast = reader.GetComponent<FishingCastView>();
            _firstNightEncounter = firstNightEncounter;
            _upgrades = upgrades; _save = save; _quota = quota; _clock = clock; _assets = assets;
        }

        /// <summary>魚影を確保し、操作可能なチュートリアル段階で一回の釣りを開始する</summary>
        /// <param name="fish">キャスト時に確定した魚</param>
        /// <param name="spot">確保する釣り場</param>
        /// <example>インタラクト時にStartFishing(fish, spot)を呼ぶ</example>
        public void StartFishing(FishDefinition fish, FishingSpot spot, FishingTargetProvider targets = null)
        {
            if (_disposed || IsFishing || !_reader.CanStartGameplayAction || !_tutorial.CanCast
                || fish == null || spot == null) return;
            if (_cast == null || !_cast.IsConfigured)
            { Debug.LogError("釣り道具の参照を設定してください"); return; }
            if (spot.TargetProvider != null && spot.TargetProvider.IsSpecialSpot)
            {
                if (!_quota.IsActiveSpecialQuota(fish)) return;
                if (!_upgrades.LargeFishingGearEnabled)
                {
                    ShowGearNotice();
                    return;
                }
                var sequence = spot.TargetProvider.SpecialGames;
                if (sequence == null || sequence.Count != 4)
                {
                    Debug.LogError("大型アカエイの専用ゲーム設定が無効");
                    return;
                }
                var types = new[] { _Project.Scripts.Data.Enum.MiniGameType.Rotation,
                    _Project.Scripts.Data.Enum.MiniGameType.Gauge, _Project.Scripts.Data.Enum.MiniGameType.TidalRoute,
                    _Project.Scripts.Data.Enum.MiniGameType.Ripple };
                for (int i = 0; i < sequence.Count; i++)
                    if (!_games.CanPlay(sequence[i]) || sequence[i].GameType != types[i])
                    {
                        Debug.LogError("大型アカエイの専用ゲーム設定が無効");
                        return;
                    }
            }
            Vector3 castPosition = spot.CastPosition;
            var reservation = spot.TargetProvider != null && spot.TargetProvider.IsSpecialSpot
                ? spot.TryReserveLargeRay(_reader, out castPosition) : spot.TryReserve();
            if (reservation == null) return;
            if (!_quota.TryBeginFishing())
            {
                reservation.Dispose();
                return;
            }
            _session = CancellationTokenSource.CreateLinkedTokenSource(_reader.GetCancellationTokenOnDestroy(), spot.GetCancellationTokenOnDestroy());
            RunWithQuotaAsync(fish, spot, reservation, _session, targets, castPosition).Forget();
        }

        /// <summary>釣果と操作の復元が終わってから期限判定へ制御を渡す</summary>
        private async UniTask RunWithQuotaAsync(FishDefinition fish, FishingSpot spot, IDisposable reservation,
            CancellationTokenSource session, FishingTargetProvider targets, Vector3 castPosition)
        {
            try { await RunAsync(fish, spot, reservation, session, targets, castPosition); }
            finally { _quota.EndFishing(); }
        }

        /// <summary>キャストから結果まで進め、すべての終了経路で確保したリソースを解放する</summary>
        /// <param name="fish">対象魚</param>
        /// <param name="spot">対象スポット</param>
        /// <param name="reservation">魚影の確保解除</param>
        /// <param name="session">この実行が所有する中断元</param>
        /// <returns>釣りと後始末の完了までの待機</returns>
        /// <example>StartFishingから一度だけ実行する</example>
        private async UniTask RunAsync(FishDefinition fish, FishingSpot spot, IDisposable reservation, CancellationTokenSource session, FishingTargetProvider targets, Vector3 castPosition)
        {
            var token = session.Token;
            var specialTargets = spot.TargetProvider;
            bool special = specialTargets != null && specialTargets.IsSpecialSpot;
            using var clockPause = special ? _clock.Pause() : null;
            bool fishAdded = false;
            AkaEiCatchPresentation presentation = null;
            bool wasPlayerEnabled = _input.Player.enabled;
            bool firstNightCast = _tutorial.IsFirstNightCastPending;
            var movement = _reader.BlockMovement();
            // Escは中断、会話や捕獲による操作占有も釣りを終了させる
            using var monitor = Observable.EveryUpdate().Subscribe(_ =>
            {
                if (_reader == null || !_reader.isActiveAndEnabled || _reader.IsGameplayInputBlocked ||
                    spot == null || !spot.isActiveAndEnabled || _cast == null || !_cast.isActiveAndEnabled ||
                    (Time.timeScale > 0 && _input.MiniGame.Cancel.WasPressedThisFrame())) session.Cancel();
            });
            try
            {
                _mode.SwitchToMiniGame();
                State = FishingState.Casting;
                using var encounterShot = firstNightCast ? _firstNightEncounter.BeginCast(castPosition) : null;
                _se.PlayOneShot(FMODEventPath.SE_FISH_ROD_SWING.Reference);
                _cast.BeginCast(castPosition);
                await UniTask.WaitUntil(() => _cast.HasLanded, cancellationToken: token);

                if (encounterShot != null)
                {
                    // 着水後はEscと通常釣りを終え、初回の襲撃と帰還へ操作を引き渡す
                    monitor.Dispose();
                    await _firstNightEncounter.PlayAfterLandingAsync(encounterShot, token);
                    return;
                }

                State = FishingState.Waiting;
                bool hooked = await _bite.PlayAsync(_cast, spot, () => State = FishingState.Biting, token);
                token.ThrowIfCancellationRequested();
                MiniGameResult result = MiniGameResult.Miss;
                if (hooked)
                {
                    State = FishingState.Playing;
                    if (special)
                    {
                        var sequence = specialTargets.SpecialGames;
                        for (int i = 0; i < sequence.Count; i++)
                        {
                            result = await _games.PlaySpecialAsync(sequence[i], fish, i >= 2, token);
                            token.ThrowIfCancellationRequested();
                            if (result != MiniGameResult.Good && result != MiniGameResult.Great) break;
                        }
                    }
                    else result = await _games.PlayAsync(fish, token);
                }

                token.ThrowIfCancellationRequested();
                State = FishingState.Result;
                if (special && (result == MiniGameResult.Good || result == MiniGameResult.Great))
                {
                    spot.HideLargeRayForPresentation();
                    presentation = await AkaEiCatchPresentation.PlayAsync(_cast, _cast.WaterPosition, spot.LargeRayWidth, token);
                    token.ThrowIfCancellationRequested();
                    fishAdded = _save.TrySaveFinalCatch(fish);
                    if (fishAdded)
                    {
                        presentation.HoldUntilBlack();
                        _quota.CompleteSpecialQuota(fish);
                        presentation = null;
                    }
                    return;
                }
                // ゲームのUIはPlayAsyncのfinallyで閉じられている Escだけは結果中も受け付ける
                fishAdded = await _results.PlayResultAsync(result, fish, token,
                    (count, extras, retrieveToken) => _cast.PlayRetrieveAsync(result == MiniGameResult.Miss ? null : fish.ItemImage, retrieveToken, extras, count),
                    targets,
                    _tutorial.CurrentStep == TutorialStep.CatchDayFish);
            }
            catch (OperationCanceledException) { }
            catch (Exception exception) { Debug.LogException(exception); }
            finally
            {
                monitor.Dispose();
                presentation?.Dispose();
                if (!fishAdded || !special) { if (_cast != null) _cast.Hide(); }
                reservation.Dispose();
                movement.Dispose();
                _input.MiniGame.Disable();
                if (!_disposed && wasPlayerEnabled && _reader != null && _reader.isActiveAndEnabled && !_reader.IsGameplayInputBlocked)
                    _mode.SwitchToPlayer();
                _session = null;
                session.Dispose();
                State = FishingState.Idle;
            }

            // 獲得後に結果演出を中断しても、所持品と進行状態を一致させる
            if (fishAdded) _tutorial.NotifyFishCaught();
        }

        /// <summary>シーンの寿命が終わったら進行中の釣りを中断する</summary>
        /// <example>VContainerがシーン終了時に呼ぶ</example>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _session?.Cancel();
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
        }

        /// <summary>専用釣り具が必要なことを短く表示する</summary>
        private void ShowGearNotice()
        {
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
            _notice = new GameObject("Large fishing gear notice", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = _notice.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = _notice.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            var label = new GameObject("Message", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(_notice.transform, false);
            if (_assets.Font != null) label.font = _assets.Font;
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
