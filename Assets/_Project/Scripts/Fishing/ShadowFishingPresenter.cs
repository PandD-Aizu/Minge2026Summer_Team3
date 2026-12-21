using Controller;
using SaveSettings;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Upgrades;
using VContainer.Unity;

namespace _Project.Scripts.Fishing
{
    /// <summary>釣り場の寿命に合わせて購入済みの影を一体だけ生成する</summary>
    public sealed class ShadowFishingPresenter : IStartable, ITickable, System.IDisposable
    {
        private readonly ShadowFishingActor _prefab;
        private readonly UpgradeService _upgrades;
        private readonly PlayerInputReader _player;
        private readonly TutorialController _tutorial;
        private readonly ClockController _clock;
        private readonly GameSaveCoordinator _save;
        private readonly WeeklyRuleService _rules;
        private bool _manual;
        private ShadowFishingActor _actor;

        public ShadowFishingPresenter(ShadowFishingActor prefab, UpgradeService upgrades, PlayerInputReader player,
            TutorialController tutorial, ClockController clock,
            GameSaveCoordinator save, WeeklyRuleService rules = null)
        {
            _prefab = prefab;
            _upgrades = upgrades;
            _player = player;
            _tutorial = tutorial;
            _clock = clock;
            _save = save;
            _rules = rules;
        }

        /// <summary>本編の釣り場で購入済みなら影を配置する</summary>
        public void Start()
        {
            _manual = _rules?.Is(RuleType.NoHelpers) == true;
            if (!_manual) Spawn();
        }

        /// <summary>分身禁止の週は自動召喚を停止し、購入済みの分身を手動で切り替える</summary>
        /// <example>釣り場でHを押して分身を呼び、もう一度押して帰す</example>
        public void Tick()
        {
            bool manual = _rules?.Is(RuleType.NoHelpers) == true;
            if (_manual != manual)
            {
                _manual = manual;
                if (manual) Dismiss();
                else Spawn();
            }

            if (!manual || !_tutorial.IsCompleted || !_upgrades.ShadowFishingEnabled || _clock.IsPaused
                || _player == null || !_player.CanStartGameplayAction || Keyboard.current?.hKey.wasPressedThisFrame != true)
                return;

            if (_actor != null) Dismiss();
            else Spawn();
        }

        /// <summary>購入済みの分身を釣り場に一体だけ呼び出す</summary>
        /// <example>通常の週はシーン入場時に呼ぶ</example>
        private void Spawn()
        {
            if (_actor != null || !_upgrades.ShadowFishingEnabled || !_tutorial.IsCompleted) return;
            _actor = Object.Instantiate(_prefab);
            SceneManager.MoveGameObjectToScene(_actor.gameObject, _player.gameObject.scene);
            _actor.Initialize(_player, _tutorial, _clock, _save, _upgrades, _rules);
            _rules?.RecordPassiveUse();
        }

        /// <summary>分身を帰して魚影の予約を解放する</summary>
        /// <example>分身の手動解除またはシーン離脱時に呼ぶ</example>
        private void Dismiss()
        {
            if (_actor != null) Object.Destroy(_actor.gameObject);
            _actor = null;
        }

        /// <summary>シーンを離れる際に分身を帰す</summary>
        /// <example>釣り場のスコープ破棄時に呼ぶ</example>
        public void Dispose() => Dismiss();
    }
}
