using R3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Campfire
{
    /// <summary>焚火の休憩先選択と最終確認をmessage_window上に表示する</summary>
    public sealed class CampfireView : MonoBehaviour
    {
        [SerializeField] private GameObject _panel;
        [SerializeField] private TMP_Text _message;
        [SerializeField] private UnityEngine.UI.Button[] _buttons;
        [SerializeField] private TMP_Text[] _labels;
        private readonly Subject<int> _clicked = new();
        private readonly Subject<Unit> _disabled = new();
        private int _selected;
        private int _shownFrame;
        private bool _waitForKeyRelease;

        public Observable<int> Clicked => _clicked;
        public Observable<Unit> Disabled => _disabled;
        public bool IsVisible => isActiveAndEnabled && _panel != null && _panel.activeInHierarchy;

        /// <summary>ボタンを番号付きの選択通知へ接続し、初期表示を隠す</summary>
        /// <example>焚火Canvasの生成時にUnityが呼ぶ</example>
        private void Awake()
        {
            for (int i = 0; i < _buttons.Length; i++)
            {
                int index = i;
                _buttons[i].OnClickAsObservable().Subscribe(_ => Click(index)).AddTo(this);
            }
            Hide();
        }

        /// <summary>表示中だけ上下の選択、J決定、Escで戻る入力を受け取る</summary>
        /// <example>開いたときのJを離してから次の押下で選ぶ</example>
        private void Update()
        {
            if (!IsVisible || Time.frameCount == _shownFrame) return;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                Click(2);
                return;
            }

            // 開く操作や選択画面の決定を、次の確認へ持ち越さない
            if (_waitForKeyRelease)
            {
                if (!keyboard.jKey.isPressed) _waitForKeyRelease = false;
                return;
            }
            int count = _buttons[2].gameObject.activeSelf ? 3 : 2;
            if (keyboard.wKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame
                || keyboard.aKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame)
                Select((_selected + count - 1) % count);
            else if (keyboard.sKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame
                || keyboard.dKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame)
                Select((_selected + 1) % count);

            if (keyboard.jKey.wasPressedThisFrame) Click(_selected);
        }

        /// <summary>朝と夜の休憩先、および終了を選べる状態にする</summary>
        /// <example>焚火へのインタラクト時や確認の取り消し時に呼ぶ</example>
        public void ShowChoices()
        {
            _message.text = "いつまで休みますか？";
            _labels[0].text = "次の朝まで　7:00";
            _labels[1].text = "次の夜まで　19:00";
            _labels[2].text = "やめる";
            _buttons[2].gameObject.SetActive(true);
            Show(0);
        }

        /// <summary>選んだ到達時刻を表示し、いいえを初期選択にして確認する</summary>
        /// <param name="hour">到達先の時刻 朝は7、夜は19</param>
        /// <example>ShowConfirmation(7)で朝まで進める確認を表示する</example>
        public void ShowConfirmation(int hour)
        {
            string destination = hour == 7 ? "次の朝（7:00）" : "次の夜（19:00）";
            _message.text = $"{destination}まで時間を進めます\n本当に進めますか？";
            _labels[0].text = "はい、進める";
            _labels[1].text = "いいえ、戻る";
            _buttons[2].gameObject.SetActive(false);
            Show(1);
        }

        /// <summary>画面を表示し、入力持ち越しを防いで指定ボタンを選ぶ</summary>
        /// <param name="selected">最初に選択するボタンの番号</param>
        /// <example>確認画面ではShow(1)でいいえを選ぶ</example>
        private void Show(int selected)
        {
            _shownFrame = Time.frameCount;
            _waitForKeyRelease = Keyboard.current?.jKey.isPressed ?? false;
            _panel.SetActive(true);
            Select(selected);
        }

        /// <summary>指定ボタンへキーボードの選択を移す</summary>
        /// <param name="index">選択するボタンの番号</param>
        /// <example>上下キーや初期表示時に呼ぶ</example>
        private void Select(int index)
        {
            _selected = index;
            _buttons[index].Select();
        }

        /// <summary>表示開始と同フレームの重複操作を除き、選択を通知する</summary>
        /// <param name="index">選択したボタンの番号 2は終了または戻る</param>
        /// <example>ButtonクリックとJキーから共通で呼ぶ</example>
        private void Click(int index)
        {
            if (IsVisible && Time.frameCount != _shownFrame) _clicked.OnNext(index);
        }

        /// <summary>休憩の選択画面と確認画面を閉じる</summary>
        /// <example>取り消しや休憩の確定後に呼ぶ</example>
        public void Hide()
        {
            if (_panel != null) _panel.SetActive(false);
        }

        /// <summary>外部から無効化された場合にも操作制限を解除できるよう通知する</summary>
        /// <example>Canvasや親を無効化したときにUnityが呼ぶ</example>
        private void OnDisable() => _disabled.OnNext(Unit.Default);

        /// <summary>画面が所有する通知を解放する</summary>
        /// <example>CampStageのアンロード時にUnityが呼ぶ</example>
        private void OnDestroy()
        {
            _clicked.Dispose();
            _disabled.Dispose();
        }
    }
}
