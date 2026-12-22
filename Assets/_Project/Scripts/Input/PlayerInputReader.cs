using UnityEngine;
using Input;
using R3;
using VContainer;

public class PlayerInputReader : MonoBehaviour
{
    private PlayerInputAction _inputActions;
    private bool _isSubscribed;
    private InventoryData.StagePlacements _placements;
    private InventoryData.IHeldPlaceable[] _placeableItems;
    private CharacterController _player;
    private InventoryData.FishLampService _fishLamp;
    private SaveSettings.GameSaveCoordinator _save;
    private System.Func<bool> _collectFishLamp;
    private Input.MenuInputService _menuInput;

    private int _movementBlockCount;
    private int _dodgeBlockCount;
    private int _gameplayBlockCount;
    private bool _restorePlayerMapPending;
    private Vector2 _navigationInput;

    public bool IsGameplayInputBlocked => _gameplayBlockCount > 0;
    public bool IsMenuOpen => _menuInput != null && _menuInput.IsOpen;
    public bool CanStartGameplayAction => isActiveAndEnabled && _inputActions != null
        && _inputActions.Player.enabled && !IsGameplayInputBlocked && !IsMenuOpen && _movementBlockCount == 0;
    public bool CanOpenPauseMenu => CanStartGameplayAction || (isActiveAndEnabled && _inputActions != null
        && _inputActions.Player.enabled && !IsGameplayInputBlocked && !IsMenuOpen
        && _dodgeBlockCount == 1 && _movementBlockCount == 1);
    public Vector2 NavigationInput => IsGameplayInputBlocked ? Vector2.zero : _navigationInput;
    public Vector2 MoveInput => _movementBlockCount > 0 || IsMenuOpen ? Vector2.zero : NavigationInput;

    /// <summary>UI操作中の歩行を止め、解除用の購読オブジェクトを返す</summary>
    /// <returns>Disposeすると、この呼び出しによる歩行停止を解除する</returns>
    /// <example>ショップ表示中だけ保持し、閉じるときにDisposeする</example>
    public System.IDisposable BlockMovement()
    {
        _movementBlockCount++;
        return Disposable.Create(() => _movementBlockCount--);
    }

    /// <summary>回避中の歩行を制限し、ポーズへの切り替えを許可する</summary>
    /// <returns>回避終了時に解除する操作制限</returns>
    public System.IDisposable BlockDodgeMovement()
    {
        var movement = BlockMovement();
        _dodgeBlockCount++;
        return Disposable.Create(() =>
        {
            _dodgeBlockCount--;
            movement.Dispose();
        });
    }

    /// <summary>会話中の歩行とゲーム操作を止め、解除用のオブジェクトを返す</summary>
    /// <returns>Disposeすると、この呼び出しが所有する制限だけを解除する</returns>
    /// <example>会話開始時に保持し、正常終了・中断・破棄時にDisposeする</example>
    public System.IDisposable BlockGameplayInput()
    {
        var movement = BlockMovement();
        _gameplayBlockCount++;
        return Disposable.Create(() =>
        {
            _gameplayBlockCount--;
            movement.Dispose();
            if (_gameplayBlockCount == 0 && _restorePlayerMapPending)
                RestorePlayerMapAfterGameplayBlock();
        });
    }

    /// <summary>釣りの終了後に通常入力へ戻し、捕獲中なら最後の操作制限解除まで待つ</summary>
    /// <example>釣りのfinallyでミニゲーム入力を止めた後に呼ぶ</example>
    public void RestorePlayerMapAfterGameplayBlock()
    {
        if (!isActiveAndEnabled || _inputActions == null)
        {
            _restorePlayerMapPending = false;
            return;
        }

        _restorePlayerMapPending = IsGameplayInputBlocked;
        if (_restorePlayerMapPending) return;
        _inputActions.Disable();
        _inputActions.Player.Enable();
    }

    private readonly Subject<Unit> _interactPressed = new();
    private readonly Subject<Unit> _inventoryPressed = new();
    private readonly Subject<Unit> _cancelPressed = new();
    private readonly Subject<Unit> _scoopPressed = new();
    private readonly Subject<Unit> _dodgePressed = new();

    public Observable<Unit> OnInteractPressed => _interactPressed;
    public Observable<Unit> OnInventoryPressed => _inventoryPressed;
    public Observable<Unit> OnCancelPressed => _cancelPressed;
    public Observable<Unit> OnScoopPressed => _scoopPressed;
    public Observable<Unit> OnDodgePressed => _dodgePressed;
    public bool IsGrounded => _player != null && _player.isGrounded;

    /// <summary>共通入力とメニューの状態を受け取り、キー入力を購読する</summary>
    /// <param name="inputActions">ゲーム全体で共有する入力アクション</param>
    /// <param name="menuInput">メニュー表示中の歩行を制限するサービス</param>
    /// <example>シーンのLifetimeScopeがコンポーネントを登録したときに呼ぶ</example>
    [Inject]
    public void Construct(PlayerInputAction inputActions, Input.MenuInputService menuInput)
    {
        _menuInput = menuInput;
        _inputActions = inputActions;
        if (_isSubscribed) return;
        _isSubscribed = true;

        // 押下と解放を同じストリームで受け取り、破棄時の購読解除はR3へ委ねる
        _inputActions.Player.Move.OnPerformedAsObservable()
            .Merge(_inputActions.Player.Move.OnCanceledAsObservable())
            .Subscribe(context => _navigationInput = context.ReadValue<Vector2>())
            .AddTo(this);

        _inputActions.Player.Interact.OnPerformedAsObservable()
            .Where(_ => !IsGameplayInputBlocked)
            .Subscribe(_ => DispatchInteract()).AddTo(this);
        _inputActions.Player.Inventory.OnPerformedAsObservable()
            .Where(_ => !IsGameplayInputBlocked)
            .Subscribe(_ => _inventoryPressed.OnNext(Unit.Default)).AddTo(this);
        _inputActions.Player.Cancel.OnPerformedAsObservable()
            .Where(_ => !IsGameplayInputBlocked)
            .Subscribe(_ => _cancelPressed.OnNext(Unit.Default)).AddTo(this);
        _inputActions.Player.Scoop.OnPerformedAsObservable()
            .Where(_ => CanStartGameplayAction)
            .Subscribe(_ => _scoopPressed.OnNext(Unit.Default)).AddTo(this);
        _inputActions.Player.Dodge.OnPerformedAsObservable()
            .Where(_ => CanStartGameplayAction)
            .Subscribe(_ => _dodgePressed.OnNext(Unit.Default)).AddTo(this);

        if (isActiveAndEnabled)
        {
            _inputActions.Player.Enable();
        }
    }

    /// <summary>入力を受け取るプレイヤーの設置対象を一度だけ収集する</summary>
    /// <param name="placements">ステージ間で共有する設置記録</param>
    /// <example>追加の道具は同じプレイヤーにIHeldPlaceableの実装を付ける</example>
    [Inject]
    private void BindPlacements(InventoryData.StagePlacements placements)
    {
        _placements = placements;
        _player = GetComponent<CharacterController>();
        _placeableItems = GetComponents<InventoryData.IHeldPlaceable>();
    }

    /// <summary>集魚灯の手持ち状態と保存処理を入力へ接続する</summary>
    /// <param name="lamp">共有する集魚灯の状態</param>
    /// <param name="save">設置を保存する進行管理</param>
    [Inject]
    private void BindFishLamp(InventoryData.FishLampService lamp, SaveSettings.GameSaveCoordinator save)
    {
        _fishLamp = lamp;
        _save = save;
    }

    /// <summary>釣り場の集魚灯が近くにいる場合の回収操作を登録する</summary>
    /// <param name="collect">入力を消費した場合trueを返す処理</param>
    public void SetFishLampInteraction(System.Func<bool> collect) => _collectFishLamp = collect;

    private System.Func<bool> _collectAutoNet;

    /// <summary>網の回収処理を登録する</summary>
    /// <param name="collect">入力を消費した場合trueを返す処理 解除時はnull</param>
    public void SetAutoNetInteraction(System.Func<bool> collect) => _collectAutoNet = collect;

    /// <summary>手持ちアイテムの設置を優先し、同じJで会話や釣りを開始するのを防ぐ</summary>
    /// <example>インベントリを閉じた決定入力はフィールドへ引き継がない</example>
    private void DispatchInteract()
    {
        if (_menuInput.WasReleasedThisFrame) return;
        var fishingScope = _fishLamp != null && _fishLamp.Armed
            ? UnityEngine.Object.FindFirstObjectByType<LifetimeScopes.FishingSceneLifetimeScope>() : null;
        if (CanStartGameplayAction && fishingScope != null && fishingScope.gameObject.scene == gameObject.scene)
        {
            _save.TryPlaceFishLamp(_player);
            return;
        }
        if (CanStartGameplayAction && _collectFishLamp != null && _collectFishLamp()) return;
        if (CanStartGameplayAction && _placeableItems != null)
        {
            foreach (var item in _placeableItems)
            {
                var prefab = item.PlacementPrefab;
                if (prefab == null) continue;

                // 足場が見つからなければ手に残し、同じ入力が釣りなどへ流れるのを防ぐ
                if (_placements.TryPlaceAtFeet(_player, prefab)) item.OnPlaced();
                return;
            }
        }

        if (CanStartGameplayAction && _collectAutoNet != null && _collectAutoNet()) return;

        _interactPressed.OnNext(Unit.Default);
    }

    private void OnEnable()
    {
        if (_inputActions == null) return;
        _inputActions.Player.Enable();
    }

    private void OnDisable()
    {
        _restorePlayerMapPending = false;
        if (_inputActions == null) return;
        _inputActions.Player.Disable();
        _navigationInput = Vector2.zero;
    }

    /// <summary>入力通知の発行元を破棄する</summary>
    /// <example>シーン終了時にUnityが呼び、AddTo(this)の購読も破棄される</example>
    private void OnDestroy()
    {
        _interactPressed.Dispose();
        _inventoryPressed.Dispose();
        _cancelPressed.Dispose();
        _scoopPressed.Dispose();
        _dodgePressed.Dispose();
    }

}
