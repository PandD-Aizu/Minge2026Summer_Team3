using Controller;
using SaveSettings;
using UnityEngine;
using UnityEngine.SceneManagement;
using Upgrades;
using VContainer.Unity;

namespace _Project.Scripts.Fishing
{
    /// <summary>釣り場の寿命に合わせて購入済みの影を一体だけ生成する</summary>
    public sealed class ShadowFishingPresenter : IStartable, System.IDisposable
    {
        private readonly ShadowFishingActor _prefab;
        private readonly UpgradeService _upgrades;
        private readonly PlayerInputReader _player;
        private readonly TutorialController _tutorial;
        private readonly ClockController _clock;
        private readonly GameSaveCoordinator _save;
        private ShadowFishingActor _actor;

        public ShadowFishingPresenter(ShadowFishingActor prefab, UpgradeService upgrades, PlayerInputReader player,
            TutorialController tutorial, ClockController clock,
            GameSaveCoordinator save)
        {
            _prefab = prefab;
            _upgrades = upgrades;
            _player = player;
            _tutorial = tutorial;
            _clock = clock;
            _save = save;
        }

        /// <summary>本編の釣り場で購入済みなら影を配置する</summary>
        public void Start()
        {
            if (!_upgrades.ShadowFishingEnabled || !_tutorial.IsCompleted) return;
            _actor = Object.Instantiate(_prefab);
            SceneManager.MoveGameObjectToScene(_actor.gameObject, _player.gameObject.scene);
            _actor.Initialize(_player, _tutorial, _clock, _save, _upgrades);
        }

        /// <summary>シーンを離れる際に影と予約を破棄する</summary>
        public void Dispose()
        {
            if (_actor != null) Object.Destroy(_actor.gameObject);
            _actor = null;
        }
    }
}
