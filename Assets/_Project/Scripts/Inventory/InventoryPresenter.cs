using System;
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

        /// <summary>共通入力とインベントリ用Prefabを受け取る</summary>
        /// <param name="input">ゲーム全体の入力アクション</param>
        /// <param name="menuInput">メニュー同士の入力の競合を防ぐサービス</param>
        /// <param name="viewFactory">VContainerに登録したインベントリを初回だけ生成するFactory</param>
        /// <param name="inventory">所持アイテムの一覧</param>
        /// <param name="itemCatalog">アイテムの表示情報</param>
        /// <param name="se">画面を開く音を再生するサービス</param>
        /// <param name="effects">消耗品の使用を確定する共有状態</param>
        /// <param name="fishLamp">集魚灯の共有状態</param><param name="save">餌の使用を反映する進行保存</param>
        /// <example>GameLifetimeScopeのEntryPointとして登録する</example>
        public InventoryPresenter(PlayerInputAction input, MenuInputService menuInput, Func<InventoryView> viewFactory,
            InventoryData.Inventory inventory, ItemCatalog itemCatalog, FMODSEService se, InventoryData.ConsumableEffects effects,
            InventoryData.FishLampService fishLamp, SaveSettings.GameSaveCoordinator save = null)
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
                    _view.OnCloseClicked.Subscribe(_ => Close()).AddTo(_subscriptions);
                }

                RefreshItem();
                _view.Show();
                _se.PlayOneShot(FMODEventPath.SE_OLD_DOOR_OPEN.Reference);
            }
            catch
            {
                Close();
                throw;
            }
        }

        private void RefreshItem()
        {
            _view.ClearItems();

            if (_fishLamp.Unlocked)
                _view.AddItem(_itemCatalog.FindById(InventoryData.FishLampService.DisplayItemId), 1);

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
            if (id == InventoryData.FishLampService.DisplayItemId)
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
                && view.Ready && _effects.TryUse(id)) Close();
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

            _view.Navigation.Navigate(_input.Player.Move.ReadValue<Vector2>());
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
