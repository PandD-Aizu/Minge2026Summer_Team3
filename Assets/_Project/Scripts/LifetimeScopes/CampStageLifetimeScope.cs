using System;
using Controller;
using PauseMenu;
using Presentation;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace LifetimeScopes
{
    /// <summary>CampStageの帰還通知と時間帯表示を登録する</summary>
    public sealed class CampStageLifetimeScope : LifetimeScope
    {
        [SerializeField] private TimeOfDayView _timeOfDayView;
        [SerializeField] private TimeOfDayLightingSettings _timeOfDayLighting = new();
        [SerializeField] private PlayerInputReader _playerInputReader;
        [SerializeField] private PauseMenuView _pauseMenuView;
        [SerializeField] private Campfire.CampfireView _campfireView;
        [SerializeField] private _Project.Scripts.InteractableObject.InteractableConnector _campfireConnector;

        /// <summary>集荷所への帰還と時間帯表示をシーンの依存関係に登録する</summary>
        /// <param name="builder">CampStageの依存関係の登録先</param>
        /// <example>CampStageのLifetimeScopeから自動実行される</example>
        protected override void Configure(IContainerBuilder builder)
        {
            _timeOfDayView.ConfigureLighting(_timeOfDayLighting);
            builder.RegisterComponent(_timeOfDayView);
            builder.RegisterEntryPoint<TutorialCollectionReturnEntryPoint>();
            builder.RegisterEntryPoint<TimeOfDayPresenter>();

            // 時計
            builder.RegisterComponentInHierarchy<GameTimeView>();
            builder.RegisterComponentInHierarchy<PlayerMovement>();

            if (_pauseMenuView == null && _campfireView == null) return;
            if (_playerInputReader == null)
                throw new InvalidOperationException("CampStageLifetimeScopeのPlayer Input Readerを設定してください");

            builder.RegisterComponent(_playerInputReader);
            if (_pauseMenuView != null)
            {
                builder.RegisterComponent(_pauseMenuView);
                builder.RegisterEntryPoint<PauseMenuPresenter>();
            }

            // 焚火も同じプレイヤー入力とRootの時計を使う
            if (_campfireView != null && _campfireConnector != null)
            {
                builder.RegisterComponent(_campfireView);
                builder.RegisterComponent(_campfireConnector);
                builder.RegisterEntryPoint<Campfire.CampfirePresenter>().AsSelf();
            }

        }
    }
}
