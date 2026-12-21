using System;
using Controller;
using DodgeLogic;
using R3;
using UnityEngine;
using _Project.Scripts.Core;

public class PlayerMovement : MonoBehaviour , IPlayerPosition
{
    [SerializeField] private float _moveSpeed = 3f;
    [SerializeField, Min(0f), Tooltip("昼・夕方・明け方に基準速度へ掛ける倍率")]
    private float _daySpeedMultiplier = 1.25f;
    [SerializeField] private float _gravity = -9.81f;


    private CharacterController _characterController;
    private PlayerInputReader _inputReader;
    private Upgrades.UpgradeService _upgrades;
    private float _verticalVelocity;
    private const float GroundedVerticalVelocity = -2f;
    private PlayerAnimation _playerAnimation;
    private DodgeCooldownService _dodgeCooldown;
    private ClockController _clock;
    private GameProgress _progress;
    private IDisposable _dodgeInput;
    private IDisposable _dodgeMovementBlock;
    private Vector3 _dodgeDirection;
    private Vector3 _lastDirection;
    private float _dodgeRemaining;
    private DodgeStepParameters _dodgeParameters;
    private Vector3 _iceMomentum;
    private WinterCrossing _crossing;
    private bool _winter;

    public Transform PlayerPosition => transform;

    /// <summary>全シーンで共有する強化状態を受け取る</summary>
    /// <param name="upgrades">購入済み段階から倍率を返すサービス</param>
    /// <example>シーンのLifetimeScopeから注入する</example>
    [VContainer.Inject]
    public void Construct(Upgrades.UpgradeService upgrades) => _upgrades = upgrades;

    /// <summary>回避の待機状態、時計、捕獲通知を接続する</summary>
    /// <param name="cooldown">シーン間で共有する待機状態</param>
    /// <param name="clock">停止中の判定に使う時計</param>
    /// <param name="progress">捕獲開始の通知元</param>
    [VContainer.Inject]
    public void ConstructDodge(DodgeCooldownService cooldown, ClockController clock, GameProgress progress)
    {
        if (_progress != null) _progress.CaptureStarted -= StopDodge;
        _dodgeCooldown = cooldown;
        _clock = clock;
        _progress = progress;
        _progress.CaptureStarted += StopDodge;
    }

    /// <summary>アイテム演出を持つプレイヤーへ共有状態を渡す</summary>
    /// <param name="effects">ステージをまたぐ消耗品の効果</param>
    /// <example>キャンプと釣り場でプレイヤーを登録した時に呼ぶ</example>
    [VContainer.Inject]
    private void BindItemEffects(InventoryData.ConsumableEffects effects)
    {
        if (TryGetComponent<PlayerItemEffects>(out var view)) view.Construct(effects);
    }

    /// <summary>初回の交換後ラジオを聞いた後の夜だけ基準速度で移動する</summary>
    public float CurrentMoveSpeed
    {
        get
        {
            bool slowNight = _progress != null && _progress.CurrentTimeOfDay == TimeOfDay.Night
                && (_progress.HasStoryFlag(StoryFlag.NightWalkingUnlocked)
                    || _progress.HasStoryFlag(StoryFlag.FirstNightFishingCompleted));
            float timeMultiplier = slowNight ? 1f : _daySpeedMultiplier;
            return _moveSpeed * timeMultiplier * (_upgrades?.MoveSpeedMultiplier ?? 1f)
                * (_progress?.Rules?.PlayerSpeedMultiplier ?? 1f);
        }
    }

    private void Awake()
    {
        if (_characterController == null)
        {
            _characterController = GetComponent<CharacterController>();
        }

        if (_inputReader == null)
        {
            _inputReader = GetComponent<PlayerInputReader>();
        }

        _playerAnimation = GetComponentInChildren<PlayerAnimation>();

    }

    private void OnEnable()
    {
        _verticalVelocity = 0f;
        if (_inputReader != null) _dodgeInput = _inputReader.OnDodgePressed.Subscribe(_ => TryDodge());
    }

    /// <summary>入力、操作制限、捕獲通知を解放する</summary>
    private void OnDisable()
    {
        _iceMomentum = Vector3.zero;
        _dodgeInput?.Dispose();
        _dodgeInput = null;
        StopDodge();
    }

    /// <summary>捕獲通知の購読を解除する</summary>
    private void OnDestroy()
    {
        _crossing?.Dispose();
        if (_progress != null) _progress.CaptureStarted -= StopDodge;
    }

    /// <summary>接地中の新しい入力で方向を固定して回避を始める</summary>
    private void TryDodge()
    {
        if (_dodgeCooldown == null || _upgrades == null || _characterController == null || _inputReader == null) return;
        if (!_upgrades.TryGetDodgeParameters(out var parameters)) return;
        if (!_dodgeCooldown.TryStart(true, _characterController.isGrounded,
            _inputReader.CanStartGameplayAction, _dodgeMovementBlock != null, parameters)) return;

        Vector2 input = _inputReader.MoveInput;
        Vector3 direction = new Vector3(input.x, 0f, input.y);
        if (direction.sqrMagnitude < 0.01f) direction = _lastDirection;
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = transform.forward;
            direction.y = 0f;
        }
        _dodgeDirection = direction.sqrMagnitude < 0.01f ? Vector3.forward : direction.normalized;
        _dodgeParameters = parameters;
        _dodgeRemaining = parameters.Duration;
        _dodgeMovementBlock = _inputReader.BlockDodgeMovement();
    }

    /// <summary>回避の水平移動と操作制限を終了する</summary>
    private void StopDodge()
    {
        _dodgeRemaining = 0f;
        _dodgeMovementBlock?.Dispose();
        _dodgeMovementBlock = null;
    }

    /// <summary>冬に入った時に氷を張り、冬が終わる時は氷上の主人公を先に岸へ戻す</summary>
    /// <example>移動処理の前に呼ぶ</example>
    private void UpdateWinter()
    {
        bool winter = _progress?.Rules?.Is(RuleType.Winter) == true;
        if (winter == _winter) return;
        _winter = winter;

        if (winter)
        {
            _crossing = WinterCrossing.TryCreate(gameObject.scene);
            return;
        }

        if (_crossing == null) return;
        if (_crossing.TryGetReturnPosition(transform.position, out var shore))
        {
            StopDodge();
            _characterController.enabled = false;
            transform.position = shore;
            _characterController.enabled = true;
            _verticalVelocity = 0f;
        }
        _crossing.Dispose();
        _crossing = null;
    }

    private void Update()
    {
        UpdateWinter();

        // 入力の左右・上下を、地面のX・Z方向へ変換する
        Vector2 input = _inputReader.MoveInput;
        var direction = new Vector3(input.x, 0f, input.y);

        // 斜めの移動スピードを１までに抑える
        direction = Vector3.ClampMagnitude(direction, 1f);
        if (direction.sqrMagnitude > 0.01f) _lastDirection = direction.normalized;

        // 会話やメニューへ移ったら回避の操作制限を返す
        if (_dodgeMovementBlock != null && (_inputReader.IsMenuOpen || _inputReader.IsGameplayInputBlocked))
            StopDodge();

        // 接地中は落下速度をリセットする
        if (_characterController.isGrounded && _verticalVelocity < 0f)
        {
            _verticalVelocity =  GroundedVerticalVelocity;
        }

        // 重力を加算
        _verticalVelocity += _gravity * Time.deltaTime;

        Vector3 velocity = direction * CurrentMoveSpeed;
        // 全力移動の後は少し滑らせる。メニュー、会話、回避中には慣性を残さない
        if (_winter && _inputReader.CanStartGameplayAction && _clock?.IsPaused != true)
        {
            if (_iceMomentum.sqrMagnitude > 0f || direction.sqrMagnitude >= 0.81f)
            {
                _iceMomentum = Vector3.MoveTowards(_iceMomentum, velocity, CurrentMoveSpeed * 3.5f * Time.deltaTime);
                velocity = _iceMomentum;
            }
        }
        else _iceMomentum = Vector3.zero;

        velocity.y = _verticalVelocity;

        Vector3 displacement = velocity * Time.deltaTime;
        if (_dodgeMovementBlock != null && _clock != null && !_clock.IsPaused && Time.deltaTime > 0f)
        {
            float distance = DodgeStepRules.TakeDistance(ref _dodgeRemaining, Time.deltaTime, _dodgeParameters);
            displacement.x = _dodgeDirection.x * distance;
            displacement.z = _dodgeDirection.z * distance;
            var collisions = _characterController.Move(displacement);
            if (_dodgeRemaining <= 0f || (collisions & CollisionFlags.Sides) != 0 || !_characterController.isGrounded)
                StopDodge();
        }
        else
        {
            if (_dodgeMovementBlock != null) displacement.x = displacement.z = 0f;
            _characterController.Move(displacement);
        }


    }

    /// 会話演出などでプレイヤーの位置と向きを変更する
    /// CharacterControllerの物理状態もリセットする
    public void TeleportTo(Transform target)
    {
        if (target == null) return;

        StopDodge();
        _iceMomentum = Vector3.zero;
        bool wasEnabled = _characterController.enabled;

        try
        {
            // CharacterControllerを一時停止
            _characterController.enabled = false;

            // 位置と向きを変更
            transform.SetPositionAndRotation(
                target.position,
                target.rotation
            );

            // 落下速度をリセット
            _verticalVelocity = 0f;

            Physics.SyncTransforms();
        }
        finally
        {
            // 元の有効状態に戻す
            _characterController.enabled = wasEnabled;
        }
    }
    /// <summary>
    /// プレイヤーの立ち絵を右向きにする
    /// </summary>
    public void FaceRight()
    {
        if (_playerAnimation != null)
        {
            _playerAnimation.FaceRight();
        }
        else
        {
            Debug.LogWarning("PlayerAnimationが見つかりません");
        }
    }

    public void FaceBack()
    {
        if (_playerAnimation != null)
        {
            _playerAnimation.FaceBack();
        }
        else
        {
            Debug.Log("PlayerAnimationが見つかりません");
        }
    }
}
