using System;
using System.Reflection;
using Quota;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

/// <summary>実際のノルマPrefabでJキーによる表示切替と入力所有権を検証する</summary>
public static class QuotaViewChecks
{
    /// <summary>発表時の押下、再押下、再発行、非表示後と所有権の解除を検証する</summary>
    /// <example>Tools/Quota/Validate Presentation InputまたはbatchのexecuteMethodから呼ぶ</example>
    [MenuItem("Tools/Quota/Validate Presentation Input")]
    public static void Run()
    {
        var instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/_Project/Prefab/Canvas/QuotaCanvas.prefab"));
        var view = instance.GetComponent<QuotaView>();
        var canvas = instance.GetComponent<Canvas>();
        var panel = (GameObject)typeof(QuotaView).GetField("_progressPanel",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
        var rect = panel.GetComponent<RectTransform>();
        var previousKeyboard = Keyboard.current;
        var keyboard = InputSystem.AddDevice<Keyboard>();
        using var menuInput = new Input.MenuInputService();
        GameObject eventSystem = UnityEngine.EventSystems.EventSystem.current == null
            ? new GameObject("QuotaCheckEventSystem", typeof(UnityEngine.EventSystems.EventSystem)) : null;
        if (eventSystem != null && UnityEngine.EventSystems.EventSystem.current == null)
            eventSystem.SendMessage("OnEnable");

        try
        {
            // Edit Modeでは通常のAwakeが自動実行されないため明示的に初期化する
            InvokeLifecycle(view, "Awake");
            view.Construct(menuInput);
            canvas.enabled = true;
            Check(!panel.activeSelf && !menuInput.IsOpen, "発行前からノルマが表示されている");

            // 会話を閉じたJを押したまま発表しても、次の押下まで中央を維持する
            SendKey(view, keyboard, Key.J);
            view.Present("魚を1匹釣る", "明日の朝まで");
            InvokeLifecycle(view, "Update");
            CheckCentral(panel, rect);
            Check(menuInput.IsOpen, "中央表示中にゲーム入力を制限していない");
            InputSystem.Update();
            InvokeLifecycle(view, "Update");
            CheckCentral(panel, rect);
            SendKey(view, keyboard);
            SendKey(view, keyboard, Key.Space);
            CheckCentral(panel, rect);

            // Jの再押下で直接右上へ切り替え、進捗と表示をその後も維持する
            view.SetProgress(1, 2);
            SendKey(view, keyboard, Key.J);
            Check(keyboard.jKey.isPressed && keyboard.jKey.wasPressedThisFrame,
                $"検証用J入力が届いていない: enabled={keyboard.enabled}, pressed={keyboard.jKey.isPressed}, pressedThisFrame={keyboard.jKey.wasPressedThisFrame}");
            CheckCompact(panel, rect);
            Check(!menuInput.IsOpen && menuInput.WasReleasedThisFrame, "確定時に入力所有権を返していない");
            Check(instance.GetComponentInChildren<UnityEngine.UI.Slider>().normalizedValue == 0.5f,
                "切替時に進捗を失った");
            SendKey(view, keyboard);
            SendKey(view, keyboard, Key.J);
            CheckCompact(panel, rect);

            // 次のノルマは中央へ戻り、Hide後の入力で再表示されない
            view.Present("魚を2匹釣る", "一週間後の朝まで");
            CheckCentral(panel, rect);
            view.Hide();
            SendKey(view, keyboard);
            SendKey(view, keyboard, Key.J);
            Check(!panel.activeSelf && !menuInput.IsOpen, "Hide後の入力で表示か所有権が復活した");

            // タイトルなどCanvasを隠す場面では入力を消費しない
            SendKey(view, keyboard);
            view.Present("魚を3匹釣る", "一週間後の朝まで");
            canvas.enabled = false;
            SendKey(view, keyboard, Key.J);
            CheckCentral(panel, rect);
            Check(!menuInput.IsOpen, "Canvas非表示中も入力所有権を保持している");
            canvas.enabled = true;
            SendKey(view, keyboard);
            SendKey(view, keyboard, Key.J);
            CheckCompact(panel, rect);

            // 無効化と破棄のどちらでも、自分の入力所有権だけを返す
            view.Present("魚を4匹釣る", "一週間後の朝まで");
            InvokeLifecycle(view, "OnDisable");
            Check(!menuInput.IsOpen, "無効化後も入力所有権を保持している");
            var otherOwner = new object();
            menuInput.TryAcquire(otherOwner);
            SendKey(view, keyboard);
            SendKey(view, keyboard, Key.J);
            CheckCentral(panel, rect);
            view.Hide();
            Check(menuInput.IsOpen, "別メニューの入力所有権を解除した");
            menuInput.Release(otherOwner);
            view.Present("魚を5匹釣る", "一週間後の朝まで");
            InvokeLifecycle(view, "OnDestroy");
            Check(!menuInput.IsOpen, "破棄後も入力所有権を保持している");

            Debug.Log("PASS: QuotaView 発行前非表示、中央表示、発表時のJ長押し、別キー、J再押下、右上表示、進捗保持、再発行、Hide、Canvas非表示、無効化、別メニューとの所有権、破棄時解除");
        }
        finally
        {
            view.Hide();
            Object.DestroyImmediate(instance);
            InputSystem.RemoveDevice(keyboard);
            previousKeyboard?.MakeCurrent();
            if (eventSystem != null) Object.DestroyImmediate(eventSystem);
        }
    }

    /// <summary>中央の位置と拡大率を確認する</summary>
    /// <param name="panel">表示中のノルマパネル</param>
    /// <param name="rect">パネルのRectTransform</param>
    /// <example>発表直後とJを押す前に呼ぶ</example>
    private static void CheckCentral(GameObject panel, RectTransform rect)
    {
        Check(panel.activeSelf && rect.anchorMin == new Vector2(0.5f, 0.5f)
            && rect.anchorMax == rect.anchorMin && rect.pivot == rect.anchorMin
            && rect.anchoredPosition == Vector2.zero && rect.localScale == new Vector3(2, 2, 1),
            "Jで確認する前に中央の拡大表示が変わった");
    }

    /// <summary>右上への切替後の位置と縮小率を確認する</summary>
    /// <param name="panel">表示中のノルマパネル</param>
    /// <param name="rect">パネルのRectTransform</param>
    /// <example>Jを押した直後に呼ぶ</example>
    private static void CheckCompact(GameObject panel, RectTransform rect)
    {
        Check(panel.activeSelf && rect.anchorMin == Vector2.one && rect.anchorMax == Vector2.one
            && rect.pivot == Vector2.one && rect.anchoredPosition == new Vector2(-32, -32)
            && rect.localScale == Vector3.one, "Jで確認した後に右上の通常サイズ表示にならない");
    }

    /// <summary>仮想キーボードの状態を更新し、Viewに1回分の入力を処理させる</summary>
    /// <param name="view">検証するView</param>
    /// <param name="keyboard">検証用キーボード</param>
    /// <param name="keys">押下状態にするキー 省略時はすべて離す</param>
    /// <example>SendKey(view, keyboard, Key.J)でJを押す</example>
    private static void SendKey(QuotaView view, Keyboard keyboard, params Key[] keys)
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        InputSystem.Update();
        InvokeLifecycle(view, "Update");
    }

    /// <summary>Edit Modeで自動実行されないライフサイクルを呼ぶ</summary>
    /// <param name="view">検証するView</param>
    /// <param name="method">呼び出すメソッド名</param>
    /// <example>InvokeLifecycle(view, "Update")</example>
    private static void InvokeLifecycle(QuotaView view, string method) => typeof(QuotaView)
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);

    /// <summary>期待する表示や入力状態でなければ検証を失敗させる</summary>
    /// <param name="condition">満たすべき条件</param>
    /// <param name="message">失敗した条件の説明</param>
    /// <example>Check(panel.activeSelf, "パネルが非表示")</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
