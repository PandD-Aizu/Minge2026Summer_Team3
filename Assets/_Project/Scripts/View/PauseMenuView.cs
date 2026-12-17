
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using SceneLoadServices;

namespace PauseMenu
{
    /// <summary>
    /// ポーズメニューと各サブ画面の表示を管理する
    /// </summary>
    public sealed class PauseMenuView : MonoBehaviour
    {
        [Header("ポーズメニュー")]
        [SerializeField] private GameObject _canvas;
        [SerializeField] private GameObject _panel;

        [Header("保存")]
        [SerializeField] private Button _saveButton;
        private TMP_Text _saveButtonLabel;
        private string _defaultSaveLabel;

        [Header("音量調節")]
        [SerializeField] private Button _audioUpButton;
        [SerializeField] private Button _audioDownButton;
        [SerializeField] private TMP_Text _audioValue;

        [Header("操作説明")]
        [SerializeField] private Button _guideOpenButton;
        [SerializeField] private GameObject _guideCanvas;
        [SerializeField] private Button _guideBackButton;

        [Header("タイトル確認")]
        [SerializeField] private Button _titleOpenButton;
        [SerializeField] private GameObject _titleConfirmCanvas;
        [SerializeField] private Button _titleConfirmButton;
        [SerializeField] private Button _titleCancelButton;

        [Header("シーン")]
        [SerializeField] private SceneReference _titleScene = new();

        public bool IsConfigured =>
            _canvas != null &&
            _panel != null &&
            _saveButton != null &&
            _audioUpButton != null &&
            _audioDownButton != null &&
            _audioValue != null &&
            _guideOpenButton != null &&
            _guideCanvas != null &&
            _guideBackButton != null &&
            _titleOpenButton != null &&
            _titleConfirmCanvas != null &&
            _titleConfirmButton != null &&
            _titleCancelButton != null;

        public SceneReference TitleScene => _titleScene;
        public Observable<Unit> OnSaveClicked => _saveButton.OnClickAsObservable();
        public Observable<Unit> OnAudioUpClicked =>
            _audioUpButton.OnClickAsObservable();

        public Observable<Unit> OnAudioDownClicked =>
            _audioDownButton.OnClickAsObservable();

        public Observable<Unit> OnGuideOpenClicked =>
            _guideOpenButton.OnClickAsObservable();

        public Observable<Unit> OnGuideBackClicked =>
            _guideBackButton.OnClickAsObservable();

        public Observable<Unit> OnTitleOpenClicked =>
            _titleOpenButton.OnClickAsObservable();

        public Observable<Unit> OnTitleConfirmClicked =>
            _titleConfirmButton.OnClickAsObservable();

        public Observable<Unit> OnTitleCancelClicked =>
            _titleCancelButton.OnClickAsObservable();



        /// <summary>ポーズメニューを初期表示する</summary>
        public void Show()
        {
            _canvas.SetActive(true);

            if (_saveButtonLabel != null) _saveButtonLabel.text = _defaultSaveLabel;

            _panel.SetActive(true);
            _guideCanvas.SetActive(false);
            _titleConfirmCanvas.SetActive(false);

            // 開き直した場合も、キーボードで操作できるボタンを選択する
            _guideOpenButton.Select();
        }

        /// <summary>操作説明画面を表示する</summary>
        public void ShowGuide()
        {
            _panel.SetActive(false);
            _guideCanvas.SetActive(true);
            _titleConfirmCanvas.SetActive(false);

            _guideBackButton.Select();
        }

        /// <summary>タイトル確認画面を表示する</summary>
        public void ShowTitleConfirmation()
        {
            _panel.SetActive(false);
            _guideCanvas.SetActive(false);
            _titleConfirmCanvas.SetActive(true);

            _titleCancelButton.Select();
        }

        /// <summary>全てのポーズ関連画面を非表示にする</summary>
        public void Hide()
        {
            if (_canvas != null)
                _canvas.SetActive(false);
        }

        /// <summary>音量表示を更新する</summary>
        public void SetAudioValue(float volume)
        {
            _audioValue.text = Mathf.RoundToInt(volume * 100f).ToString();
        }

        /// <summary>音量ボタンの操作可否を変更する</summary>
        public void SetAudioInteractable(bool interactable)
        {
            _audioUpButton.interactable = interactable;
            _audioDownButton.interactable = interactable;
        }

        /// <summary>保存ボタンへ成功または失敗を短く表示する</summary>
        /// <param name="saved">ゲーム状態を保存できた場合はtrue</param>
        /// <example>ポーズ中の保存処理が終わったときに呼ぶ</example>
        public void SetSaveResult(bool saved)
        {
            if (_saveButtonLabel != null) _saveButtonLabel.text = saved ? "保存しました" : "保存に失敗しました";
        }

        /// <summary>保存ボタンの子にあるラベルを取得する</summary>
        /// <example>PauseMenuCanvasの生成時にUnityが呼ぶ</example>
        private void Awake()
        {
            if (_saveButton == null) return;
            _saveButtonLabel = _saveButton.GetComponentInChildren<TMP_Text>(true);
            _defaultSaveLabel = _saveButtonLabel != null ? _saveButtonLabel.text : string.Empty;
        }

        /// <summary>シーン遷移中などに全ボタンの操作を制限する</summary>
        public void SetInteractable(bool interactable)
        {
            _audioUpButton.interactable = interactable;
            _audioDownButton.interactable = interactable;
            _saveButton.interactable = interactable;
            _guideOpenButton.interactable = interactable;
            _titleOpenButton.interactable = interactable;
            _guideBackButton.interactable = interactable;
            _titleConfirmButton.interactable = interactable;
            _titleCancelButton.interactable = interactable;
        }
    }
}
