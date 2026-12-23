using System;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Data.Item;
using Input;
using R3;
using FMODServices;
using FMODSettings;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using VContainer.Unity;

namespace _Project.Scripts.Inventory
{
    /// <summary>インベントリ専用Prefabの生成とF・Esc・J・WASD操作を管理する</summary>
    public sealed class InventoryPresenter : IInitializable, ITickable, IDisposable
    {
        private readonly PlayerInputAction _input;
        private readonly MenuInputService _menuInput;
        private readonly Func<InventoryView> _viewFactory;
        private readonly CompositeDisposable _subscriptions = new();
        private InventoryView _view;
        private readonly InventoryData.Inventory _inventory;
        private readonly ItemCatalog _itemCatalog;
        private readonly FMODSEService _se;
        private readonly InventoryData.ConsumableEffects _effects;
        private readonly InventoryData.FishLampService _fishLamp;
        private readonly SaveSettings.GameSaveCoordinator _save;
        private readonly WeeklyRuleService _rules;
        private readonly EconomyAssets _assets;
        private int _mealId;
        private int _mealFrame;
        private int _shownRisk;

        /// <summary>共通入力とインベントリ用Prefabを受け取る</summary>
        /// <param name="input">ゲーム全体の入力アクション</param>
        /// <param name="menuInput">メニュー同士の入力の競合を防ぐサービス</param>
        /// <param name="viewFactory">VContainerに登録したインベントリを初回だけ生成するFactory</param>
        /// <param name="inventory">所持アイテムの一覧</param>
        /// <param name="itemCatalog">アイテムの表示情報</param>
        /// <param name="se">画面を開く音を再生するサービス</param>
        /// <param name="effects">消耗品の使用を確定する共有状態</param>
        /// <param name="fishLamp">集魚灯の共有状態</param><param name="save">餌の使用を反映する進行保存</param>
        /// <param name="rules">赤い餌と捕食の条件・進捗</param>
        /// <param name="assets">掟の説明に使う日本語フォントの取得元</param>
        /// <example>GameLifetimeScopeのEntryPointとして登録する</example>
        public InventoryPresenter(PlayerInputAction input, MenuInputService menuInput, Func<InventoryView> viewFactory,
            InventoryData.Inventory inventory, ItemCatalog itemCatalog, FMODSEService se, InventoryData.ConsumableEffects effects,
            InventoryData.FishLampService fishLamp, SaveSettings.GameSaveCoordinator save = null,
            WeeklyRuleService rules = null, EconomyAssets assets = null)
        {
            _input = input;
            _menuInput = menuInput;
            _viewFactory = viewFactory;
            _inventory = inventory;
            _itemCatalog = itemCatalog;
            _se = se;
            _effects = effects;
            _fishLamp = fishLamp;
            _save = save;
            _rules = rules;
            _assets = assets;
        }

        /// <summary>開閉・決定キーとシーン終了の通知を購読する</summary>
        /// <example>Root Scopeの起動時にVContainerが呼ぶ</example>
        public void Initialize()
        {
            _input.Player.Inventory.OnPerformedAsObservable()
                .Subscribe(_ => Toggle()).AddTo(_subscriptions);
            _input.Player.Cancel.OnPerformedAsObservable()
                .Subscribe(_ => Close()).AddTo(_subscriptions);
            _input.Player.Interact.OnPerformedAsObservable()
                .Subscribe(_ => Confirm()).AddTo(_subscriptions);

            // Unityのシーンイベントも購読の破棄と同時に解除する
            Observable.FromEvent<UnityAction<Scene, Scene>, (Scene Previous, Scene Next)>(
                    handler => (previous, next) => handler((previous, next)),
                    handler => SceneManager.activeSceneChanged += handler,
                    handler => SceneManager.activeSceneChanged -= handler)
                .Subscribe(_ => Close()).AddTo(_subscriptions);
            Observable.FromEvent<UnityAction<Scene>, Scene>(
                    handler => scene => handler(scene),
                    handler => SceneManager.sceneUnloaded += handler,
                    handler => SceneManager.sceneUnloaded -= handler)
                .Subscribe(_ => Close()).AddTo(_subscriptions);
        }

        /// <summary>Fで開閉し、初回だけ専用Prefabを生成する</summary>
        /// <example>集荷所を操作中なら開かず、その画面の操作を維持する</example>
        private void Toggle()
        {
            if (_view != null && _view.gameObject.activeSelf)
            {
                Close();
                return;
            }

            if (!_menuInput.TryAcquire(this)) return;
            try
            {
                if (_view == null)
                {
                    _view = _viewFactory();
                    _view.OnItemSelected.Subscribe(UseItem).AddTo(_subscriptions);
                    _view.OnTabSelected.Subscribe(_ => ShowRuleControls()).AddTo(_subscriptions);
                    _view.OnCloseClicked.Subscribe(_ => Close()).AddTo(_subscriptions);
                }

                RefreshItem();
                _view.Show();
                ShowRuleControls();
                _se.PlayOneShot(FMODEventPath.SE_OLD_DOOR_OPEN.Reference);
            }
            catch
            {
                Close();
                throw;
            }
        }

        /// <summary>所持品一覧に通常アイテムと掟専用の操作を並べる</summary>
        /// <example>インベントリを開いた時に呼ぶ</example>
        private void RefreshItem()
        {
            _view.ClearItems();

            if (_rules?.Is(RuleType.RedBait) == true)
                _view.AddRedBait(_itemCatalog.FindById(InventoryData.ConsumableEffects.AjiBaitId), _assets.Font, ScatterBait);

            foreach (var item in _inventory.Items)
            {
                int itemId = item.Key;
                int count = item.Value;

                ItemDefinition definition = _itemCatalog.FindById(itemId);
                if (definition == null)
                {
                    Debug.LogWarning($"ItemId {itemId} がItemCatalogに登録されていません");
                    continue;
                }

                _view.AddItem(definition, count);
            }
        }

        /// <summary>Jでタブを確定するか、選択アイテムの使用処理を呼ぶ</summary>
        /// <example>タブ上では画面の切り替えだけを行う</example>
        private void Confirm()
        {
            if (_view != null && _view.gameObject.activeSelf && _view.Navigation.ConfirmSelection())
                _view.Navigation.SelectedItem.GetComponent<UnityEngine.UI.Button>()?.onClick.Invoke();
        }

        /// <summary>決定またはクリックした消耗品を使用してフィールドへ戻る</summary>
        /// <param name="id">選択枠に対応するアイテムID</param>
        /// <example>素材タブで松明を選択したときに呼ぶ</example>
        private void UseItem(int id)
        {
            if (_rules?.CanEat == true && _itemCatalog.FindById(id) is FishDefinition fish)
            {
                ConfirmMeal(fish);
                return;
            }

            if (id == InventoryData.FishLampService.ItemId)
            {
                if (_fishLamp.TryArm()) Close();
                return;
            }
            if (id == InventoryData.ConsumableEffects.AjiBaitId)
            {
                if (_save != null && _effects.TryUseAjiBait(_save.SaveManual)) Close();
                return;
            }
            if (id != InventoryData.ConsumableEffects.TorchId && id != InventoryData.ConsumableEffects.PotionId) return;
            var player = GameObject.FindWithTag("Player");
            if (player != null && player.TryGetComponent<PlayerItemEffects>(out var view)
                && view.Ready && _save != null && _effects.TryUse(id, _save.SaveManual)) Close();
        }

        /// <summary>捕食の確認を解除し、選択中の掟に応じた操作方法を表示する</summary>
        /// <example>所持品を開いた時やタブを切り替えた時に呼ぶ</example>
        private void ShowRuleControls()
        {
            _mealId = 0;
            if (_rules?.Is(RuleType.RedBait) == true)
                _view.ShowRuleHint("夜にToolから\n赤い餌を選んでJ", _assets.Font);
            else if (_rules?.CanEat == true)
                _view.ShowRuleHint($"Fishで魚を選んでJ\n危険度 {_rules.HungerRisk} / 100", _assets.Font);
        }

        /// <summary>夜だけ使える赤い餌を撒き、保存に失敗した場合は使用前に戻す</summary>
        /// <example>素材欄で赤い餌を選択して決定した時に呼ぶ</example>
        private void ScatterBait()
        {
            if (_save == null || !_rules.CanScatterBait)
            {
                _view.ShowRuleHint("赤い餌を撒けるのは\n一夜に一度だけ", _assets.Font);
                return;
            }

            var before = _rules.Capture();
            if (!_rules.TryScatterBait()) return;
            if (SaveRuleAction(before)) Close();
        }

        /// <summary>食後の危険度を表示し、同じ魚で再度決定した時だけ1匹消費する</summary>
        /// <param name="fish">選択した魚</param>
        /// <example>異形魚なら移動と釣りの両方が強化される</example>
        private void ConfirmMeal(FishDefinition fish)
        {
            if (_save == null || _inventory.GetCount(fish.ItemId) <= _rules.HeldCount(fish.ItemId)) return;
            if (_mealId != fish.ItemId || _shownRisk != _rules.HungerRisk)
            {
                _mealId = fish.ItemId;
                _mealFrame = Time.frameCount;
                _shownRisk = _rules.HungerRisk;
                int risk = _rules.RiskAfterMeal(fish.IsAbnormal);
                string effect = fish.IsAbnormal ? "移動と釣りを強化" : "移動を強化";
                string warning = risk >= 100 ? "<color=#B50000>怪物化して敗北</color>" : effect;
                _view.ShowRuleHint($"{fish.ItemName}\n{warning}\n危険度 {_shownRisk} → {risk}\n再度Jで食べる", _assets.Font);
                return;
            }

            // 同じフレームの入力の重複による誤消費を防ぐ
            if (_mealFrame == Time.frameCount) return;
            _mealId = 0;
            var before = _rules.Capture();
            if (_inventory.TryConsumeWithProgress(fish.ItemId, () =>
                {
                    _rules.RecordMeal(fish.IsAbnormal);
                    return SaveRuleAction(before);
                })) Close();
        }

        /// <summary>掟の進行を所持品と同時に保存し、失敗時は掟を復元する</summary>
        /// <param name="before">専用操作の直前の掟</param>
        /// <returns>保存成功ならtrue</returns>
        /// <example>赤い餌や捕食の確定時に呼ぶ</example>
        private bool SaveRuleAction(WeeklyRuleSaveData before)
        {
            bool saved = false;
            try { return saved = _save.SaveManual(); }
            finally
            {
                if (!saved)
                {
                    _rules.Restore(before);
                    _view.ShowRuleHint("保存できなかった", _assets.Font);
                }
            }
        }

        /// <summary>表示中の選択枠を動かし、通常操作が終わったら閉じる</summary>
        /// <example>ミニゲームへの移行時はインベントリを閉じる</example>
        public void Tick()
        {
            if (_view == null || !_view.gameObject.activeSelf) return;
            if (!_input.Player.enabled)
            {
                Close();
                return;
            }

            // カーソルが別の魚へ動けば、保留中の確認を破棄する
            var previous = _view.Navigation.SelectedItem;
            _view.Navigation.Navigate(_input.Player.Move.ReadValue<Vector2>());
            if (_mealId != 0 && previous != _view.Navigation.SelectedItem) ShowRuleControls();
        }

        /// <summary>画面を閉じて、このメニューの入力所有権を解除する</summary>
        /// <example>F・Esc・閉じるボタンから共通で呼ぶ</example>
        private void Close()
        {
            if (_view != null) _view.Hide();
            _menuInput.Release(this);
        }

        /// <summary>購読と入力所有権を解除し、Viewの破棄は親のRoot Scopeへ委ねる</summary>
        /// <example>Root Scopeの破棄時にVContainerが呼ぶ</example>
        public void Dispose()
        {
            _subscriptions.Dispose();
            Close();
        }
    }
}
