using System;
using System.Threading;
using Controller;
using Cysharp.Threading.Tasks;
using FishScoopLogic;
using Fishing;
using R3;
using SaveSettings;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Upgrades;
using VContainer.Unity;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;

namespace _Project.Scripts.Fishing
{
    /// <summary>購入済みの網で岸近くの魚影を一匹ずつすくう</summary>
    public sealed class FishScoopPresenter : IStartable, ITickable, IDisposable
    {
        private const float HandHeight = 1.25f;
        private const float CooldownSeconds = 10f;
        private readonly PlayerInputReader _player;
        private readonly FishingFlowPresenter _fishing;
        private readonly UpgradeService _upgrades;
        private readonly TutorialController _tutorial;
        private readonly ClockController _clock;
        private readonly GameSaveCoordinator _save;
        private readonly EconomyAssets _assets;
        private readonly WeeklyRuleService _rules;
        private float _cooldownDuration = CooldownSeconds;
        private readonly ScoopSession _session = new();
        private FishingSpot[] _spots = Array.Empty<FishingSpot>();
        private IDisposable _input;
        private CancellationTokenSource _operation;
        private GameObject _model;
        private GameObject _ui;
        private TextMeshProUGUI _label;
        private GameObject _cooldownUi;
        private TextMeshProUGUI _cooldownText;
        private Image _cooldownFill;
        private GameObject _coolingFill;
        private float _cooldownRemaining;
        private int _displayedCooldownSeconds = -1;
        private float _noticeUntil;
        private bool _disposed;
        // 仕掛けの漁を初週に選んでも所持金や購入状況に依存せず釣果を得られる
        private bool CanUseScoop => _upgrades.FishScoopEnabled || _rules?.Is(RuleType.NetsOnly) == true;

        /// <summary>釣り場の入力、購入状態、保存と表示設定を受け取る</summary>
        public FishScoopPresenter(PlayerInputReader player, FishingFlowPresenter fishing, UpgradeService upgrades,
            TutorialController tutorial, ClockController clock, GameSaveCoordinator save, EconomyAssets assets,
            WeeklyRuleService rules = null)
        {
            _player = player; _fishing = fishing; _upgrades = upgrades; _tutorial = tutorial;
            _clock = clock; _save = save; _assets = assets;
            _rules = rules;
        }

        /// <summary>シーン内の魚影とK入力を登録する</summary>
        public void Start()
        {
            _spots = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None);
            _input = _player.OnScoopPressed.Subscribe(_ => TryStart());
        }

        /// <summary>操作可能な魚影の案内を更新する</summary>
        public void Tick()
        {
            if (_disposed) return;
            // ポーズや会話で時計が停止している間は待機時間を減らさない
            if (!_clock.IsPaused && _cooldownRemaining > 0f)
                _cooldownRemaining = Mathf.Max(0f, _cooldownRemaining - Time.deltaTime);
            UpdateCooldownUi();
            if (_noticeUntil > Time.unscaledTime) return;
            bool available = CanStart() && FindNearest() != null;
            if (available) SetLabel("[K] 網ですくう");
            else if (_ui != null) _ui.SetActive(false);
        }

        /// <summary>購入、接地、入力と釣りの状態を確認する</summary>
        private bool CanStart() => !_disposed && _cooldownRemaining <= 0f && _tutorial.IsCompleted &&
            FishScoopRules.CanStart(CanUseScoop, _player.IsGrounded,
                _player.CanStartGameplayAction && !_clock.IsPaused, _fishing.IsFishing,
                _operation != null, _player.IsMenuOpen);

        /// <summary>竿と同じ接近条件で最寄りの通常魚を探す</summary>
        /// <returns>接近可能な魚影、候補がなければnull</returns>
        private FishingSpot FindNearest()
        {
            FishingSpot nearest = null;
            float best = float.PositiveInfinity;
            Vector3 origin = _player.transform.position;
            foreach (var spot in _spots)
            {
                // 大型魚など網で予約できない魚影は案内にも抽選にも含めない
                if (spot == null || spot.gameObject.scene != _player.gameObject.scene
                    || !spot.CanInteractShadow || !spot.CanReserveForScoop) continue;
                var provider = spot.TargetProvider;
                if (provider == null || provider.FishDefinition == null) continue;
                Vector3 delta = spot.CastPosition - origin;
                float horizontal = delta.x * delta.x + delta.z * delta.z;
                if (!FishScoopRules.IsBetterTarget(spot.CanInteractShadow, provider.IsCurrentFishAllowed(),
                    provider.FishDefinition.IsAbnormal, horizontal, best)) continue;
                best = horizontal;
                nearest = spot;
            }
            return nearest;
        }

        /// <summary>K押下時に対象を再確認して予約する</summary>
        private void TryStart()
        {
            if (!CanStart()) return;
            var spot = FindNearest();
            if (spot == null) return;
            var fish = spot.TargetProvider.FishDefinition;
            var reservation = spot.TryReserveForScoop();
            if (reservation == null) return;
            if (!_session.TryBegin()) { reservation.Dispose(); return; }
            _rules?.RecordPassiveUse();
            _operation = new CancellationTokenSource();
            SwingAsync(spot, fish, reservation, _operation).Forget();
        }

        /// <summary>網を振り、予約が有効な場合だけ一匹を保存する</summary>
        private async UniTask SwingAsync(FishingSpot spot, FishDefinition fish,
            FishingSpot.ShadowReservation reservation, CancellationTokenSource operation)
        {
            using var movement = _player.BlockMovement();
            try
            {
                _model = FishScoopModel.Create(_assets.FishScoopModel);
                float elapsed = 0f;
                while (elapsed < 0.5f)
                {
                    operation.Token.ThrowIfCancellationRequested();
                    if (_player == null || !_player.isActiveAndEnabled || _player.IsGameplayInputBlocked ||
                        _player.IsMenuOpen || spot == null || !reservation.IsValid) return;
                    if (!_clock.IsPaused) elapsed += Time.deltaTime;
                    Vector3 hand = _player.transform.position + Vector3.up * HandHeight;
                    Vector3 target = spot.CastPosition - hand;
                    Vector3 forward = target;
                    forward.y = 0f;
                    if (forward.sqrMagnitude < 0.001f) forward = _player.transform.forward;
                    float targetPitch = Mathf.Atan2(-target.y, Mathf.Max(0.01f, new Vector2(target.x, target.z).magnitude)) * Mathf.Rad2Deg;
                    float pitch = Mathf.Lerp(-35f, targetPitch, Mathf.Sin(Mathf.Clamp01(elapsed / 0.5f) * Mathf.PI));
                    _model.transform.SetPositionAndRotation(hand, Quaternion.LookRotation(forward) * Quaternion.Euler(pitch, 0, 0));
                    _model.transform.localScale = new Vector3(1f, 1f, target.magnitude / 0.94f);
                    await UniTask.Yield(PlayerLoopTiming.Update, operation.Token);
                }

                if (spot != null && _player.IsGrounded && reservation.IsValid && spot.TargetProvider.IsCurrentFishAllowed() &&
                    spot.TargetProvider.FishDefinition == fish)
                {
                    // 取り逃がした場合も魚影と待ち時間を消費し、同じ魚で再抽選させない
                    bool lost = _rules?.RollPassiveLoss() == true;
                    if (!_session.TryCommit(() => lost || _save.TrySaveSingleCatch(fish.ItemId, true))) return;
                    _cooldownDuration = CooldownSeconds / (_rules?.Is(RuleType.NoRod) == true ? _rules.PassiveMultiplier : 1);
                    _cooldownRemaining = _cooldownDuration;
                    spot.ConsumeScoop(reservation);
                    SetLabel(lost ? "掟の効果で魚が逃げた" : $"{fish.ItemName} ×1");
                    _noticeUntil = Time.unscaledTime + 2f;
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _session.Cancel();
                reservation.Dispose();
                if (_model != null) UnityEngine.Object.Destroy(_model);
                _model = null;
                if (_operation == operation) _operation = null;
                operation.Dispose();
            }
        }

        /// <summary>案内または獲得結果の表示を更新する</summary>
        private void SetLabel(string text)
        {
            if (_ui == null)
            {
                _ui = new GameObject("Fish scoop notice");
                var canvas = _ui.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 21;
                var child = new GameObject("Label", typeof(RectTransform));
                child.transform.SetParent(_ui.transform, false);
                _label = child.AddComponent<TextMeshProUGUI>();
                if (_assets.Font != null) _label.font = _assets.Font;
                _label.fontSize = 24;
                _label.alignment = TextAlignmentOptions.Center;
                _label.raycastTarget = false;
                _label.outlineWidth = 0.2f;
                var rect = _label.rectTransform;
                rect.anchorMin = new Vector2(0.3f, 0.14f);
                rect.anchorMax = new Vector2(0.7f, 0.21f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            _ui.SetActive(true);
            _label.text = text;
        }

        /// <summary>購入済みの網の待機時間を画面右端に表示する</summary>
        private void UpdateCooldownUi()
        {
            bool visible = _tutorial.IsCompleted && CanUseScoop &&
                !_player.IsMenuOpen && !_player.IsGameplayInputBlocked;
            if (!visible)
            {
                if (_cooldownUi != null) _cooldownUi.SetActive(false);
                return;
            }

            if (_cooldownUi == null) CreateCooldownUi();
            _cooldownUi.SetActive(true);
            bool ready = _cooldownRemaining <= 0f;
            int seconds = Mathf.CeilToInt(_cooldownRemaining);
            if (_displayedCooldownSeconds != seconds)
            {
                _displayedCooldownSeconds = seconds;
                _cooldownText.text = ready ? "使用可能" : $"残り {seconds}秒";
                _coolingFill.SetActive(!ready);
            }
            _cooldownFill.rectTransform.anchorMax = new Vector2(
                1f - Mathf.Clamp01(_cooldownRemaining / _cooldownDuration), 1f);
        }

        /// <summary>右端に網の状態、残り秒数、回復ゲージを作成する</summary>
        private void CreateCooldownUi()
        {
            _cooldownUi = new GameObject("Fish scoop cooldown", typeof(RectTransform));
            var canvas = _cooldownUi.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = _cooldownUi.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            // Prefabの配置と背景を保持して状態表示を接続する
            var prefab = Resources.Load<GameObject>("UI/FishScoopCooldown");
            var panel = UnityEngine.Object.Instantiate(prefab, _cooldownUi.transform, false).transform;
            var icon = panel.Find("Net").GetComponent<Image>();
            if (icon.sprite == null) icon.sprite = _assets.FishScoopIcon;
            _cooldownText = panel.Find("Status").GetComponent<TextMeshProUGUI>();
            if (_assets.Font != null) _cooldownText.font = _assets.Font;
            var keyText = panel.Find("Key").GetComponent<TextMeshProUGUI>();
            if (_assets.Font != null) keyText.font = _assets.Font;
            _cooldownFill = panel.Find("Track/Fill").GetComponent<Image>();
            _coolingFill = _cooldownFill.transform.Find("Cooling").gameObject;
        }
        /// <summary>離脱時に入力、予約、モデルと表示を解放する</summary>
        public void Dispose()
        {
            _disposed = true;
            _input?.Dispose();
            _operation?.Cancel();
            if (_ui != null) UnityEngine.Object.Destroy(_ui);
            if (_cooldownUi != null) UnityEngine.Object.Destroy(_cooldownUi);
        }
    }
}
