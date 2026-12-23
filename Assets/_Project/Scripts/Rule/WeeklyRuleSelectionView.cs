using System;
using Controller;
using Input;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>本編の毎朝に候補を表示し、選択中の入力と時計を管理する</summary>
public sealed class WeeklyRuleSelectionView : MonoBehaviour
{
    private WeeklyRuleService _rules;
    private MenuInputService _menus;
    private ClockController _clock;
    private TMP_FontAsset _font;
    private IDisposable _pause;
    private GameObject _canvas;
    private TMP_Text[] _labels;
    private string[] _ids;
    private int _index;

    /// <summary>共有サービスと表示フォントを設定する</summary>
    /// <param name="rules">候補と確定処理の共有先</param>
    /// <param name="menus">入力の所有権</param>
    /// <param name="clock">選択中に停止する時計</param>
    /// <param name="font">ゲーム共通の日本語フォント</param>
    /// <example>Rootが画面を生成した直後に呼ぶ</example>
    public void Configure(WeeklyRuleService rules, MenuInputService menus, ClockController clock, TMP_FontAsset font)
    {
        _rules = rules;
        _menus = menus;
        _clock = clock;
        _font = font;
    }

    /// <summary>ほかの画面が閉じてから選択画面を開く</summary>
    /// <example>WeeklyRuleService.Tickから呼ぶ</example>
    public void TryShow()
    {
        if (_canvas != null || !_menus.TryAcquire(this)) return;
        _pause = _clock.Pause();
        _index = 0;
        _canvas = new GameObject("RuleCanvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvas.transform.SetParent(transform, false);
        var canvas = _canvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = _canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(_canvas.transform, false);
        Stretch((RectTransform)panel.transform, Vector2.zero, Vector2.one);
        panel.GetComponent<Image>().color = new Color(0.08f, 0.12f, 0.16f, 0.94f);
        MakeText(panel.transform, "今日追加する掟を選ぶ  W/Sで選択  Jで決定",
            new Vector2(.12f, .83f), new Vector2(.88f, .96f), 38);

        _ids = new string[_rules.Candidates.Count];
        _labels = new TMP_Text[_ids.Length];
        for (int i = 0; i < _ids.Length; i++)
        {
            int index = i;
            _ids[i] = _rules.Candidates[i];
            var rule = _rules.Find(_ids[i]);
            float top = .79f - i * .23f;
            var button = new GameObject("Choice", typeof(RectTransform), typeof(Image), typeof(Button));
            button.transform.SetParent(panel.transform, false);
            Stretch((RectTransform)button.transform, new Vector2(.12f, top - .20f), new Vector2(.88f, top));
            button.GetComponent<Image>().color = new Color(.22f, .29f, .34f, 1);
            button.GetComponent<Button>().onClick.AddListener(() => Confirm(index));
            _labels[i] = MakeText(button.transform, rule.ruleName + "\n" + rule.DisplayDescription,
                new Vector2(.04f, .05f), new Vector2(.96f, .95f), 30);
        }
        RefreshLabels();
    }

    /// <summary>日本語テキストを指定範囲へ配置する</summary>
    /// <param name="parent">表示先</param>
    /// <param name="text">表示文</param>
    /// <param name="min">左下のアンカー</param>
    /// <param name="max">右上のアンカー</param>
    /// <param name="size">文字サイズ</param>
    /// <returns>生成した表示</returns>
    /// <example>選択肢の名前と説明を表示する</example>
    private TMP_Text MakeText(Transform parent, string text, Vector2 min, Vector2 max, float size)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        Stretch((RectTransform)go.transform, min, max);
        var label = go.GetComponent<TextMeshProUGUI>();
        if (_font != null) label.font = _font;
        label.text = text;
        label.fontSize = size;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        return label;
    }

    /// <summary>矩形を親に対するアンカー範囲へ合わせる</summary>
    /// <param name="rect">配置する矩形</param><param name="min">左下</param><param name="max">右上</param>
    /// <example>画面全体にはzeroとoneを渡す</example>
    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    /// <summary>キーボードの選択と決定を処理する</summary>
    /// <example>画面表示中にUnityが毎フレーム呼ぶ</example>
    private void Update()
    {
        if (_canvas == null) return;
        if (!_rules.NeedsSelection) { Close(); return; }
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.wKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame)
            _index = (_index + _ids.Length - 1) % _ids.Length;
        if (keyboard.sKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame)
            _index = (_index + 1) % _ids.Length;
        RefreshLabels();
        if (keyboard.jKey.wasPressedThisFrame) Confirm(_index);
    }

    /// <summary>現在の選択位置を表示する</summary>
    /// <example>カーソル移動後に呼ぶ</example>
    private void RefreshLabels()
    {
        for (int i = 0; i < _labels.Length; i++)
        {
            var rule = _rules.Find(_ids[i]);
            _labels[i].text = (i == _index ? "▶ " : "　 ") + rule.ruleName + "\n" + rule.DisplayDescription;
        }
    }

    /// <summary>候補を確定し、画面の入力と時計を返す</summary>
    /// <param name="index">選んだ候補の位置</param>
    /// <example>ボタンまたはJキーから呼ぶ</example>
    private void Confirm(int index)
    {
        if (index >= 0 && index < _ids.Length && _rules.Select(_ids[index])) Close();
    }

    /// <summary>画面を閉じて所有している停止要求を解除する</summary>
    /// <example>確定時と破棄時に呼ぶ</example>
    private void Close()
    {
        if (_canvas != null) { _canvas.SetActive(false); Destroy(_canvas); _canvas = null; }
        _pause?.Dispose();
        _pause = null;
        _menus?.Release(this);
    }

    private void OnDestroy() => Close();
}
