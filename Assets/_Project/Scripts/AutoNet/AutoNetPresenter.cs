using System;
using System.Collections.Generic;
using R3;
using UnityEngine;
using VContainer.Unity;

namespace AutoNets
{
    /// <summary>釣り場に設置済みの網を生成して回収入力と表示を接続する</summary>
    public sealed class AutoNetPresenter : IInitializable, IDisposable
    {
        private readonly AutoNetService _service;
        private readonly AutoNetAnchorGroup _group;
        private readonly PlayerInputReader _input;
        private readonly CompositeDisposable _subscriptions = new();
        private readonly List<AutoNetView> _views = new();
        private readonly List<int> _counts = new();

        /// <summary>シーン内の設置位置と入力を共有状態に結び付ける</summary>
        /// <param name="service">網の共有状態</param><param name="group">設置位置</param>
        /// <param name="input">プレイヤー入力</param><example>FishingSceneLifetimeScopeで生成する</example>
        public AutoNetPresenter(AutoNetService service, AutoNetAnchorGroup group, PlayerInputReader input)
        {
            _service = service;
            _group = group;
            _input = input;
        }

        /// <summary>シーン復帰時の網を復元し購入・捕獲・回収を購読する</summary>
        /// <remarks>戻り値はなし</remarks>
        /// <example>釣り場Scopeの開始時に呼ぶ</example>
        public void Initialize()
        {
            // Inspectorで設定を変えた時は不足する設置先を明示する
            if (_group.Prefab == null || (_service.Settings != null && _group.transform.childCount < _service.Settings.MaxNets))
                Debug.LogError("自動網のPrefabと設置上限分のアンカーを設定する", _group);
            Refresh();
            _service.Changed.Subscribe(_ => Refresh()).AddTo(_subscriptions);
            _service.Caught.Where(c => c.index < _views.Count)
                .Subscribe(c => _views[c.index].PlayCatch(c.fish)).AddTo(_subscriptions);

            // ゲームプレイを開始できる入力だけを回収に使う
            _input.SetAutoNetInteraction(CollectNearest);
        }

        /// <summary>新設分の網を生成して総数が変わった表示だけを更新する</summary>
        /// <remarks>戻り値はなし</remarks>
        /// <example>購入・捕獲・回収の保存成功後に呼ぶ</example>
        private void Refresh()
        {
            if (_group.Prefab == null) return;
            int visible = Math.Min(_service.Count, _group.transform.childCount);
            for (int i = 0; i < visible; i++)
            {
                int count = _service.GetStoredCount(i);
                if (i == _views.Count)
                {
                    var view = UnityEngine.Object.Instantiate(_group.Prefab, _group.transform.GetChild(i), false);
                    view.Initialize(i);
                    view.SetStoredFish(count, false);
                    var connector = view.Connector;
                    view.SetPromptVisible(connector.IsPlayerNearby);
                    connector.OnPlayerNearbyChanged.Subscribe(view.SetPromptVisible).AddTo(_subscriptions);
                    _views.Add(view);
                    _counts.Add(count);
                }
                else if (_counts[i] != count)
                {
                    _counts[i] = count;
                    _views[i].SetStoredFish(count, true);
                }
            }
        }

        /// <summary>接近範囲が重なっている場合は回収できる最寄りの網を選ぶ</summary>
        /// <returns>回収操作を消費した場合true、対象がなければfalse</returns>
        /// <example>釣り場でインタラクトを押した時に呼ぶ</example>
        private bool CollectNearest()
        {
            int nearest = -1;
            float distance = float.PositiveInfinity;
            // 空の網や再挑戦で消えた網は回収の候補にしない
            for (int i = 0; i < Math.Min(_views.Count, _service.Count); i++)
            {
                if (!_views[i].Connector.IsPlayerNearby || _service.GetStoredCount(i) <= 0) continue;
                float squared = (_views[i].transform.position - _input.transform.position).sqrMagnitude;
                if (squared >= distance) continue;
                distance = squared;
                nearest = i;
            }

            if (nearest < 0) return false;

            // 保存失敗でも回収に使った入力を別の釣りや会話へ渡さない
            if (!_service.TryCollect(nearest, out var fish)) return true;

            _views[nearest].PlayCollected(fish);
            return true;
        }

        /// <summary>シーンを離れる時に入力とRoot通知の購読を解除する</summary>
        /// <remarks>戻り値はなし</remarks>
        /// <example>FishingStageのアンロード時に呼ぶ</example>
        public void Dispose()
        {
            _input.SetAutoNetInteraction(null);
            _subscriptions.Dispose();
        }
    }
}
