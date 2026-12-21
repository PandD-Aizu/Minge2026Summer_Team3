using System;
using _Project.Scripts.Data;
using _Project.Scripts.Fishing;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VContainer.Unity;

/// <summary>釣り場全体の入力をまとめ、通常魚と赤ゑいが重なるときに相手を選ぶ</summary>
public sealed class FishingInteractPresenter : IDisposable, IInitializable
{
    private readonly PlayerInputReader _reader;
    private readonly FishingFlowPresenter _flow;
    private readonly EconomyAssets _assets;
    private readonly CompositeDisposable _subscriptions = new();
    private FishingSpot[] _spots = Array.Empty<FishingSpot>();
    private FishingSpot _special, _normal;
    private IDisposable _movement;
    private GameObject _canvas;
    private TextMeshProUGUI _label;
    private bool _selecting, _chooseSpecial, _navigationHeld;
    private float _nextCheck;
    private Vector3 _lastPosition;
    private bool _lastOffer, _lastGrounded, _hasCheck, _showHint;

    /// <summary>共有入力、釣りの開始元、表示フォントを受け取る</summary>
    public FishingInteractPresenter(PlayerInputReader reader, FishingFlowPresenter flow, EconomyAssets assets)
    {
        _reader = reader;
        _flow = flow;
        _assets = assets;
    }

    /// <summary>シーンの釣り場を収集して入力と案内を購読する</summary>
    public void Initialize()
    {
        _spots = UnityEngine.Object.FindObjectsByType<FishingSpot>(FindObjectsSortMode.None);
        foreach (var spot in _spots)
            if (spot.gameObject.scene == _reader.gameObject.scene && spot.TargetProvider != null && spot.TargetProvider.IsSpecialSpot)
                _special = spot;

        _reader.OnInteractPressed.Subscribe(_ => Interact()).AddTo(_subscriptions);
        _reader.OnCancelPressed.Subscribe(_ => CloseSelection()).AddTo(_subscriptions);
        Observable.EveryUpdate().Subscribe(_ => Tick()).AddTo(_subscriptions);
    }

    /// <summary>近くの水面の受付と選択操作を更新する</summary>
    private void Tick()
    {
        if (_selecting)
        {
            if (_reader == null || !_reader.isActiveAndEnabled || _reader.IsGameplayInputBlocked || _reader.IsMenuOpen)
            {
                CloseSelection();
                return;
            }
            float axis = _reader.NavigationInput.y;
            if (Mathf.Abs(axis) < 0.3f) _navigationHeld = false;
            if (!_navigationHeld && Mathf.Abs(axis) > 0.6f)
            {
                _navigationHeld = true;
                _chooseSpecial = !_chooseSpecial;
                ShowSelection();
            }
            return;
        }

        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + 0.25f;
        bool offer = _reader != null && _reader.CanStartGameplayAction && _special != null && _special.CanOfferLargeRay;
        bool grounded = _reader != null && _reader.IsGrounded;
        Vector3 position = _reader != null ? _reader.transform.position : Vector3.zero;
        if (!_hasCheck || offer != _lastOffer || grounded != _lastGrounded || (position - _lastPosition).sqrMagnitude > 0.16f)
        {
            _hasCheck = true;
            _lastOffer = offer;
            _lastGrounded = grounded;
            _lastPosition = position;
            _showHint = offer && grounded && _special.TryGetLargeRayCast(_reader, out _);
        }
        if (_showHint) Show("[J] アカエイを釣る", false);
        else Hide();
    }

    /// <summary>入力時に候補を確認し、重なった場合だけ選択を開く</summary>
    private void Interact()
    {
        if (_selecting)
        {
            var selected = _chooseSpecial ? _special : _normal;
            CloseSelection();
            Start(selected);
            return;
        }
        if (!_reader.CanStartGameplayAction || _flow.IsFishing) return;
        _normal = FindNormal();
        bool special = _special != null && _special.TryGetLargeRayCast(_reader, out _);
        if (_normal != null && special)
        {
            _selecting = true;
            _chooseSpecial = false;
            _navigationHeld = true;
            _movement = _reader.BlockMovement();
            ShowSelection();
            return;
        }
        Start(special ? _special : _normal);
    }

    /// <summary>接近可能な通常魚のうち最も近い一体を返す</summary>
    private FishingSpot FindNormal()
    {
        FishingSpot nearest = null;
        float best = float.PositiveInfinity;
        foreach (var spot in _spots)
        {
            if (spot == null || spot.gameObject.scene != _reader.gameObject.scene || !spot.CanInteractShadow
                || spot.TargetProvider == null || spot.TargetProvider.IsSpecialSpot
                || spot.TargetProvider.FishDefinition == null) continue;
            float distance = (spot.CastPosition - _reader.transform.position).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = spot;
        }
        return nearest;
    }

    /// <summary>選んだ一体の現在の魚種を取得し、共通の釣り処理へ渡す</summary>
    private void Start(FishingSpot spot)
    {
        if (spot == null || !_reader.CanStartGameplayAction) return;
        if (spot != _special && !spot.CanInteractShadow) return;
        var fish = spot.TargetProvider.GetFishForCatch();
        if (fish != null) _flow.StartFishing(fish, spot, spot.TargetProvider);
    }

    /// <summary>通常魚と赤ゑいの選択肢を表示する</summary>
    private void ShowSelection()
    {
        string normal = _chooseSpecial ? "   通常魚" : "▶ 通常魚";
        string special = _chooseSpecial ? "▶ アカエイ" : "   アカエイ";
        Show(normal + "\n" + special + "\n[上下] 選択   [J] 決定   [Esc] 戻る", true);
    }

    /// <summary>選択を閉じ、自分が取得した歩行制限を解放する</summary>
    private void CloseSelection()
    {
        if (!_selecting) return;
        _selecting = false;
        _movement?.Dispose();
        _movement = null;
        Hide();
        _nextCheck = 0f;
    }

    /// <summary>必要なときだけ画面下部に案内を生成する</summary>
    private void Show(string message, bool selection)
    {
        if (_canvas == null)
        {
            _canvas = new GameObject("Fishing target guide", typeof(Canvas), typeof(CanvasScaler));
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_canvas.transform, false);
            var image = panel.GetComponent<Image>();
            image.color = new Color(0.04f, 0.09f, 0.13f, 0.82f);
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.15f);
            rect.sizeDelta = new Vector2(540, 144);
            var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            text.transform.SetParent(panel.transform, false);
            _label = text.GetComponent<TextMeshProUGUI>();
            _label.font = _assets.Font;
            _label.fontSize = 26;
            _label.color = Color.white;
            _label.alignment = TextAlignmentOptions.Center;
            _label.raycastTarget = false;
            _label.rectTransform.anchorMin = Vector2.zero;
            _label.rectTransform.anchorMax = Vector2.one;
            _label.rectTransform.offsetMin = _label.rectTransform.offsetMax = Vector2.zero;
        }
        _canvas.SetActive(true);
        _label.text = message;
        _label.rectTransform.parent.GetComponent<RectTransform>().sizeDelta =
            selection ? new Vector2(540, 144) : new Vector2(420, 54);
    }

    /// <summary>案内を非表示にする</summary>
    private void Hide() { if (_canvas != null) _canvas.SetActive(false); }

    /// <summary>シーン終了時に購読と表示を解放する</summary>
    public void Dispose()
    {
        CloseSelection();
        _subscriptions.Dispose();
        if (_canvas != null) UnityEngine.Object.Destroy(_canvas);
    }
}
