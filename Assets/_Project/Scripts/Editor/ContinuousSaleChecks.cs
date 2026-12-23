using System;
using System.Reflection;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using Controller;
using ExchangePoint;
using InventoryData;
using ItemMenus;
using LifetimeScopes;
using Upgrades;
using UnityEditor;
using UnityEngine;
using VContainer;

/// <summary>実際の取引UIで部分売却と次の商品への移動を検証する</summary>
public static class ContinuousSaleChecks
{
    private static TradePanelBinding _binding;
    private static ItemMenuNavigation _navigation;
    private static Inventory _inventory;
    private static GameObject _list, _detail;
    private static RectTransform _first, _second;
    private static int _stage, _frame;
    private static int _balance;
    public static string Result { get; private set; } = "未実行";

    /// <summary>タイトルを一時保存先で起動して連続売却を検査する</summary>
    /// <example>Unityのバッチ起動でContinuousSaleChecks.RunBatchを指定する</example>
    public static void RunBatch()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_Project/Scenes/Title.unity");
        SessionState.SetBool(nameof(ContinuousSaleChecks), true);
        TutorialRetryChecks.StartPlayValidation();
    }

    /// <summary>バッチ実行時だけPlay開始と終了を検知する</summary>
    /// <example>ドメイン再読み込み後にUnityが呼ぶ</example>
    [InitializeOnLoadMethod]
    private static void ObserveBatch()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (!SessionState.GetBool(nameof(ContinuousSaleChecks), false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall += Run;
            if (state != PlayModeStateChange.EnteredEditMode) return;

            TutorialRetryChecks.FinishPlayValidation();
            SessionState.EraseBool(nameof(ContinuousSaleChecks));
            EditorApplication.Exit(SessionState.GetInt("ContinuousSaleExit", 1));
        };
    }

    /// <summary>Play中に保存先を持たない所持品で検証を始める</summary>
    /// <example>TitleのPlay中にRun()を呼ぶ</example>
    public static void Run()
    {
        if (!EditorApplication.isPlaying || _stage != 0) throw new InvalidOperationException("Play中に実行する");
        try
        {
            var assets = UnityEngine.Object.FindAnyObjectByType<GameLifetimeScope>().Container.Resolve<EconomyAssets>();
            _inventory = new Inventory();
            _inventory.Add(1001, 2);
            _inventory.Add(1002, 3);
            _inventory.Add(1003, 4);
            _balance = _inventory.Balance;
            _list = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefab/Canvas/ItemListMenu.prefab"));
            _detail = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefab/Canvas/ItemSelectedPage.prefab"));
            _detail.SetActive(true);
            _navigation = _list.GetComponent<ItemMenuNavigation>();
            _binding = new TradePanelBinding(_list, _navigation, new ExchangePointService(_inventory, assets.Items),
                new TutorialController(new GameProgress(), new ClockController()), () => { },
                new UpgradeService(_inventory, assets), assets);
            _navigation.SelectTab(0);
            _navigation.SelectFirst();
            // 先頭の一括売却を飛ばして個別の商品を選ぶ
            _navigation.Move(Vector2Int.right);
            _first = _navigation.SelectedItem;
            Check(_first != null, "先頭選択");
            _binding.Select(_first);
            _binding.BindDetail(_detail);
            _list.GetComponent<CanvasGroup>().interactable = false;
            _stage = 1;
            _frame = -1;
            Result = "検証中";
            EditorApplication.update += Tick;
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>フレームを分けて部分売却、全数売却、次の商品売却を確認する</summary>
    /// <example>Editorの更新から呼ぶ</example>
    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { Finish("再生終了"); return; }
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;
        try
        {
            if (_stage == 1)
            {
                _binding.Execute();
                Check(_navigation.SelectedItem == _first, "部分売却で選択を維持");
            }
            else if (_stage == 2)
            {
                SetQuantityToMaximum();
                _binding.Execute();
                _second = _navigation.SelectedItem;
                Check(_second != null && _second != _first, "売り切り後の次商品");
                Check(Quantity() == Maximum(), "次商品の全数");
            }
            else if (_stage == 3)
            {
                _binding.Execute();
                Check(_navigation.SelectedItem != null && _navigation.SelectedItem != _second, "次の商品へ移動");
                Check(Quantity() == Maximum(), "次の全数");
            }
            else if (_stage == 4)
            {
                _binding.Execute();
                Check(_inventory.GetCount(1001) == 0 && _inventory.GetCount(1002) == 0
                    && _inventory.GetCount(1003) == 0 && _inventory.Balance > _balance, "全商品売却");
                Finish("合格 部分売却・次商品・全数売却");
                return;
            }
            _stage++;
        }
        catch (Exception ex) { Finish("失敗 " + ex); }
    }

    /// <summary>詳細の現在数量を読む</summary>
    /// <returns>表示中の数量</returns>
    private static int Quantity() => (int)typeof(TradePanelBinding).GetField("_quantity",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_binding);

    /// <summary>現在の商品を売却できる最大数量を読む</summary>
    /// <returns>売却可能な数量</returns>
    private static int Maximum() => (int)typeof(TradePanelBinding).GetMethod("Maximum",
        BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_binding, null);

    /// <summary>詳細の数量を最大に変更する</summary>
    private static void SetQuantityToMaximum()
    {
        typeof(TradePanelBinding).GetField("_quantity", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(_binding, Maximum());
    }

    /// <summary>検査失敗時に理由を通知する</summary>
    /// <param name="ok">検査結果</param><param name="message">検査名</param>
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    /// <summary>検証UIと更新購読を破棄する</summary>
    /// <param name="result">検証結果</param>
    private static void Finish(string result)
    {
        EditorApplication.update -= Tick;
        if (_list != null) UnityEngine.Object.Destroy(_list);
        if (_detail != null) UnityEngine.Object.Destroy(_detail);
        _stage = 0;
        Result = result;
        if (SessionState.GetBool(nameof(ContinuousSaleChecks), false))
            SessionState.SetInt("ContinuousSaleExit", result.StartsWith("合格") ? 0 : 1);
        Debug.Log("[ContinuousSaleChecks] " + result);
        EditorApplication.isPlaying = false;
    }
}
