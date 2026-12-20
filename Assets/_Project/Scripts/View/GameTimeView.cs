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
    private GameObject _coolingFill;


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
        _boot.NetCoverage = 1f - progress;
        _dodgeFill.rectTransform.anchorMax = new Vector2(progress, 1f);
        _coolingFill.SetActive(_dodge.Remaining > 0f);
        int seconds = Mathf.CeilToInt(_dodge.Remaining);
        if (seconds == _displayedDodgeSeconds) return;
        _displayedDodgeSeconds = seconds;
        _dodgeText.text = seconds == 0 ? "使用可能" : $"残り {seconds}秒";
        _boot.Ready = seconds == 0;
    }

    /// <summary>右端に回避の靴と待機時間の表示を作る</summary>
    /// <returns>Canvasに表示を接続できた場合true</returns>
    private bool CreateDodgePanel()
    {
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return false;

        var prefab = Resources.Load<GameObject>("UI/DodgeCooldown");
        if (prefab == null) return false;

        // Prefabの配置と背景を保持して状態表示を接続する
        _dodgePanel = (RectTransform)Instantiate(prefab, canvas.transform, false).transform;
        _boot = _dodgePanel.Find("Boot").GetComponent<DodgeBootIcon>();
        var status = _dodgePanel.Find("Status").GetComponent<TextMeshProUGUI>();
        status.font = _dodgeText.font;
        _dodgeText.gameObject.SetActive(false);
        _dodgeText = status;
        var key = _dodgePanel.Find("Key").GetComponent<TextMeshProUGUI>();
        key.font = status.font;
        _dodgeFill = _dodgePanel.Find("Track/Fill").GetComponent<Image>();
        _coolingFill = _dodgeFill.transform.Find("Cooling").gameObject;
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
