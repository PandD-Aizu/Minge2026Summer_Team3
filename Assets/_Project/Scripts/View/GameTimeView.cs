using _Project.Scripts.Core;
using Upgrades;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VContainer;

public class GameTimeView : MonoBehaviour
{
    private GameProgress _gameProgress;
    [SerializeField] private RectTransform _transformClockHand;
    [SerializeField] private TextMeshProUGUI _dayText;
    [SerializeField] private TextMeshProUGUI _weekText;
    [SerializeField] private TextMeshProUGUI _dodgeText;
    private DodgeCooldownService _dodge;
    private UpgradeService _upgrades;
    private int _displayedDodgeSeconds = -1;
    private RectTransform _dodgePanel;
    private DodgeBootIcon _boot;
    private Image _dodgeFill;


    /// <summary>進行データを受け取り、現在時刻と時刻変更を針へ反映する 戻り値なし</summary>
    /// <param name="gameProgress">ゲーム内の経過秒数を保持する進行データ</param>
    /// <example>CampStageLifetimeScopeへの登録で自動的に購読を開始する</example>
    [Inject]
    public void Construct(GameProgress gameProgress)
    {
        _gameProgress = gameProgress;

        _gameProgress.GameSeconds
            .Subscribe(ChangeClockHand)
            .AddTo(this);
        _gameProgress.CurrentDay
            .Subscribe(UpdateDayText)
            .AddTo(this);
        _gameProgress.CurrentWeek
            .Subscribe(UpdateWeekText)
            .AddTo(this);
    }

    /// <summary>回避の購入状態と待機時間を表示へ接続する</summary>
    /// <param name="dodge">共有の回避待機時間</param>
    /// <param name="upgrades">購入状態</param>
    [Inject]
    public void ConstructDodge(DodgeCooldownService dodge, UpgradeService upgrades)
    {
        _dodge = dodge;
        _upgrades = upgrades;
    }

    /// <summary>購入後だけ回避の使用可否を表示する</summary>
    private void Update()
    {
        if (_dodgeText == null || _dodge == null || _upgrades == null) return;
        if (_dodgePanel == null && !CreateDodgePanel()) return;
        bool visible = _upgrades.DodgeStepEnabled;
        if (_dodgePanel.gameObject.activeSelf != visible) _dodgePanel.gameObject.SetActive(visible);
        if (!visible) { _displayedDodgeSeconds = -1; return; }
        float progress = _dodge.RecoveryProgress;
        _dodgeFill.rectTransform.anchorMax = new Vector2(progress, 1f);
        _dodgeFill.color = _dodge.Remaining <= 0f
            ? new Color(0.35f, 0.85f, 0.72f) : new Color(0.35f, 0.67f, 0.8f);
        int seconds = Mathf.CeilToInt(_dodge.Remaining);
        if (seconds == _displayedDodgeSeconds) return;
        _displayedDodgeSeconds = seconds;
        _dodgeText.text = seconds == 0 ? "Space\n使用可能" : $"Space\n残り {seconds}秒";
        _boot.Ready = seconds == 0;
    }

    /// <summary>右端に回避の靴と待機時間の表示を作る</summary>
    /// <returns>Canvasに表示を接続できた場合true</returns>
    private bool CreateDodgePanel()
    {
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return false;

        _dodgePanel = (RectTransform)new GameObject("DodgeCooldown", typeof(RectTransform), typeof(Image)).transform;
        _dodgePanel.SetParent(canvas.transform, false);
        _dodgePanel.anchorMin = _dodgePanel.anchorMax = new Vector2(1f, 0.5f);
        _dodgePanel.pivot = new Vector2(1f, 0.5f);
        _dodgePanel.anchoredPosition = new Vector2(-16f, -110f);
        _dodgePanel.sizeDelta = new Vector2(180f, 94f);
        var background = _dodgePanel.GetComponent<Image>();
        background.color = new Color(0.08f, 0.15f, 0.19f, 0.86f);
        background.raycastTarget = false;

        var icon = new GameObject("Boot", typeof(RectTransform), typeof(DodgeBootIcon));
        var iconRect = (RectTransform)icon.transform;
        iconRect.SetParent(_dodgePanel, false);
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(34f, 0f);
        iconRect.sizeDelta = new Vector2(52f, 52f);
        _boot = icon.GetComponent<DodgeBootIcon>();
        _boot.raycastTarget = false;

        var label = _dodgeText.rectTransform;
        label.SetParent(_dodgePanel, false);
        label.anchorMin = Vector2.zero;
        label.anchorMax = Vector2.one;
        label.offsetMin = new Vector2(62f, 18f);
        label.offsetMax = new Vector2(-4f, 0f);
        _dodgeText.gameObject.SetActive(true);
        _dodgeText.fontSize = 18f;
        _dodgeText.alignment = TextAlignmentOptions.Center;
        _dodgeText.color = Color.white;
        _dodgeText.raycastTarget = false;

        // 魚すくい網と同じ位置に回復ゲージを置く
        var track = (RectTransform)new GameObject("Track", typeof(RectTransform), typeof(Image)).transform;
        track.SetParent(_dodgePanel, false);
        track.anchorMin = new Vector2(0f, 0f);
        track.anchorMax = new Vector2(1f, 0.18f);
        track.offsetMin = new Vector2(12f, 7f);
        track.offsetMax = new Vector2(-12f, 0f);
        var trackImage = track.GetComponent<Image>();
        trackImage.color = new Color(0.22f, 0.30f, 0.34f);
        trackImage.raycastTarget = false;
        var fill = (RectTransform)new GameObject("Fill", typeof(RectTransform), typeof(Image)).transform;
        fill.SetParent(track, false);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        _dodgeFill = fill.GetComponent<Image>();
        _dodgeFill.raycastTarget = false;
        return true;
    }

    /// <summary>時計と一緒に作った回避表示を片付ける</summary>
    private void OnDestroy()
    {
        if (_dodgePanel != null) Destroy(_dodgePanel.gameObject);
    }

   // 時計の秒針を現実世界で24分で一周、ゲーム内時間で24時間で一周動かす
    private void ChangeClockHand(float second)
    {
        // 時刻を0時以上24時未満へ収める
        float gameTimeHour = Mathf.Repeat(second / 3600f, 24f);

        // 太陽があるほうを12時、月がある方を0時で0度として、1時間につき15度進める
        float angle = 180f - gameTimeHour * 15f;

        _transformClockHand.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    private void UpdateDayText(int currentDay)
    {
        _dayText.text = "Day." + currentDay.ToString();
    }

    private void UpdateWeekText(int currentWeek)
    {
        _weekText.text = "Week." + currentWeek.ToString();
    }
}
