using System;
using Controller;
using DodgeLogic;
using SaveSettings;
using UnityEngine;
using VContainer.Unity;

/// <summary>シーン間で回避の待機時間を共有する</summary>
public sealed class DodgeCooldownService : IInitializable, ITickable, IDisposable
{
    private readonly DodgeCooldown _state = new();
    private readonly ClockController _clock;
    private readonly GameSaveCoordinator _save;
    private float _duration;
    public float Remaining => _state.Remaining;
    public float RecoveryProgress => _duration > 0f ? Mathf.Clamp01(1f - Remaining / _duration) : 1f;

    /// <summary>時計と新規開始通知を受け取る</summary>
    /// <param name="clock">停止中の判定に使う時計</param>
    /// <param name="save">新規ゲームの通知元</param>
    public DodgeCooldownService(ClockController clock, GameSaveCoordinator save)
    {
        _clock = clock;
        _save = save;
    }

    /// <summary>新規ゲームの通知を購読する</summary>
    public void Initialize() => _save.SessionReset += Reset;

    /// <summary>停止中を除いて待機時間を進める</summary>
    public void Tick() => _state.Advance(Time.deltaTime, _clock.IsPaused);

    /// <summary>条件を満たす新しい回避入力を受理する</summary>
    /// <param name="purchased">購入済みか</param>
    /// <param name="grounded">接地中か</param>
    /// <param name="allowed">操作可能か</param>
    /// <param name="dodging">回避中か</param>
    /// <param name="parameters">購入段階の回避設定</param>
    /// <returns>開始できた場合true</returns>
    /// <example>Spaceの押下時に呼ぶ</example>
    public bool TryStart(bool purchased, bool grounded, bool allowed, bool dodging, DodgeStepParameters parameters)
    {
        if (!_state.TryStart(purchased, grounded, allowed, _clock.IsPaused, dodging, parameters)) return false;
        _duration = parameters.Cooldown;
        return true;
    }

    /// <summary>新規ゲームで待機を解除する</summary>
    private void Reset()
    {
        _state.Reset();
        _duration = 0f;
    }

    /// <summary>新規ゲームの購読を解除する</summary>
    public void Dispose() => _save.SessionReset -= Reset;
}
