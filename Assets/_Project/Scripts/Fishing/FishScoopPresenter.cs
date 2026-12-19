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
        private float _cooldownRemaining;
        private int _displayedCooldownSeconds = -1;
        private float _noticeUntil;
        private bool _disposed;

        /// <summary>釣り場の入力、購入状態、保存と表示設定を受け取る</summary>
        public FishScoopPresenter(PlayerInputReader player, FishingFlowPresenter fishing, UpgradeService upgrades,
            TutorialController tutorial, ClockController clock, GameSaveCoordinator save, EconomyAssets assets)
        {
            _player = player; _fishing = fishing; _upgrades = upgrades; _tutorial = tutorial;
            _clock = clock; _save = save; _assets = assets;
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
            FishScoopRules.CanStart(_upgrades.FishScoopEnabled, _player.IsGrounded,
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
                if (spot == null || spot.gameObject.scene != _player.gameObject.scene || !spot.CanInteractShadow) continue;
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
                    spot.TargetProvider.FishDefinition == fish &&
                    _session.TryCommit(() => _save.TrySaveSingleCatch(fish.ItemId, true)))
                {
                    _cooldownRemaining = CooldownSeconds;
                    spot.ConsumeScoop(reservation);
                    SetLabel($"{fish.ItemName} ×1");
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
            bool visible = _tutorial.IsCompleted && _upgrades.FishScoopEnabled &&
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
                _cooldownText.text = ready ? "使用可能 [K]" : $"残り {seconds}秒";
                _cooldownFill.color = ready ? new Color(0.35f, 0.85f, 0.72f) : new Color(0.35f, 0.67f, 0.8f);
            }
            _cooldownFill.rectTransform.anchorMax = new Vector2(
                1f - Mathf.Clamp01(_cooldownRemaining / CooldownSeconds), 1f);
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

            var panel = CreateUiRect("Panel", _cooldownUi.transform);
            panel.anchorMin = panel.anchorMax = new Vector2(1f, 0.5f);
            panel.pivot = new Vector2(1f, 0.5f);
            panel.anchoredPosition = new Vector2(-16f, 0f);
            panel.sizeDelta = new Vector2(180f, 94f);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color(0.08f, 0.15f, 0.19f, 0.86f);
            background.raycastTarget = false;

            var title = CreateUiRect("Title", panel);
            title.anchorMin = new Vector2(0f, 0.57f);
            title.anchorMax = new Vector2(1f, 1f);
            title.offsetMin = title.offsetMax = Vector2.zero;
            SetCooldownTextStyle(title.gameObject.AddComponent<TextMeshProUGUI>(), "魚すくい網", 21);

            var status = CreateUiRect("Status", panel);
            status.anchorMin = new Vector2(0f, 0.24f);
            status.anchorMax = new Vector2(1f, 0.60f);
            status.offsetMin = status.offsetMax = Vector2.zero;
            _cooldownText = status.gameObject.AddComponent<TextMeshProUGUI>();
            SetCooldownTextStyle(_cooldownText, "", 19);

            var track = CreateUiRect("Track", panel);
            track.anchorMin = new Vector2(0f, 0f);
            track.anchorMax = new Vector2(1f, 0.18f);
            track.offsetMin = new Vector2(12f, 7f);
            track.offsetMax = new Vector2(-12f, 0f);
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.color = new Color(0.22f, 0.30f, 0.34f);
            trackImage.raycastTarget = false;
            var fill = CreateUiRect("Fill", track);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            _cooldownFill = fill.gameObject.AddComponent<Image>();
            _cooldownFill.raycastTarget = false;
        }

        /// <summary>指定した親に表示用の矩形を作って返す</summary>
        private static RectTransform CreateUiRect(string name, Transform parent)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            return (RectTransform)obj.transform;
        }

        /// <summary>網の状態表示に既存フォントと文字の配置を適用する</summary>
        private void SetCooldownTextStyle(TextMeshProUGUI text, string content, float size)
        {
            if (_assets.Font != null) text.font = _assets.Font;
            text.text = content;
            text.fontSize = size;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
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
