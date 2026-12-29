using Controller;
using NavigationArrowServices;
using UnityEngine;
using VContainer.Unity;
using View;

namespace Presentation
{
    /// <summary>ラジオ、釣り場、初回釣果の持ち帰り先へ進行に合わせて光る経路を案内する</summary>
    public class NavigationArrowPresenter : ILateTickable
    {
        private readonly NavigationArrowView _view;
        private readonly NavigationArrowService _service;
        private readonly TutorialController _tutorial;
        private float _nextPathTime;

        /// <summary>経路計算と表示、チュートリアル進行を接続する</summary>
        /// <param name="view">光る経路の描画先</param>
        /// <param name="service">プレイヤーから目的地までの経路計算</param>
        /// <param name="tutorial">ラジオ会話の完了状態</param>
        /// <example>LifetimeScopeからVContainerが生成する</example>
        public NavigationArrowPresenter(NavigationArrowView view, NavigationArrowService service,
            TutorialController tutorial)
        {
            _view = view;
            _service = service;
            _tutorial = tutorial;
        }

        /// <summary>現在の進行に必要なラジオ、集荷所、釣り地点、帰還先への光る経路を更新する</summary>
        /// <example>VContainerがLateUpdateで呼ぶ</example>
        public void LateTick()
        {
            if (_view == null) return;

            // 現在のシーンと進行段階から案内先を選ぶ
            var destination = GetDestination();
            if (!_view.CanUpdate || !_service.CanUpdate
                || !destination.HasValue)
            {
                _view.Hide();
                _nextPathTime = 0f;
                return;
            }

            // 目的地変更時は前の経路に残った粒を消して、そのフレームで再計算する
            var target = destination.Value;
            if (_service.TargetPosition != target)
            {
                _view.Hide();
                _service.SetTargetPosition(target);
                _nextPathTime = 0f;
            }

            // 経路探索は一定間隔に抑え、光の放出はViewに任せる
            if (Time.time < _nextPathTime) return;
            _nextPathTime = Time.time + 0.25f;

            if (_service.TryCalculatePath(out var corners)) _view.ShowPath(corners);
            else _view.Hide();
        }

        /// <summary>現在のシーンと進行段階から、次に向かう地点を選ぶ</summary>
        /// <returns>案内する地点、強制帰還中やチュートリアル完了後はnull</returns>
        /// <example>LateTickから呼び、夜のノルマ達成時には釣り地点から帰還先へ切り替える</example>
        private Vector3? GetDestination()
        {
            // 釣り場では昼夜とも同じ岸上の接近地点を使い、釣果が揃ったら帰還を案内する
            if (_service.GuideFirstFish)
            {
                return _tutorial.CurrentStep switch
                {
                    TutorialStep.CatchDayFish or TutorialStep.SeeUpperBeing => _service.RadioPosition,
                    TutorialStep.CatchNightFish => _tutorial.IsNightFishingQuotaCompleted
                        ? _service.FirstCatchReturnPosition : _service.RadioPosition,
                    TutorialStep.ReturnToCollectionAtNight or TutorialStep.ReturnFromNightFishing
                        => _service.FirstCatchReturnPosition,
                    _ => null
                };
            }

            // キャンプでは会話を優先し、集荷所を調べたことがあっても売却完了までは案内する
            return _tutorial.CurrentStep switch
            {
                TutorialStep.TalkToRadioFirst or TutorialStep.TalkToRadioBeforeFirstExchange
                    or TutorialStep.TalkToRadioAfterFirstExchange or TutorialStep.FirstNightEncounterReturned
                    or TutorialStep.TalkToRadioAfterFirstNightPreparation or TutorialStep.TalkToRadioAfterNightFishing
                    => _service.RadioPosition,
                TutorialStep.CatchDayFish or TutorialStep.GoNightFishing => _service.FishingStagePosition,
                TutorialStep.ExchangeFirstFish => _service.FirstCatchReturnPosition,
                _ => null
            };
        }
    }
}
