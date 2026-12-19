using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using Fishing;
using SaveSettings;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Upgrades;
using VContainer.Unity;

namespace _Project.Scripts.Fishing
{
    /// <summary>釣り場にいる間、海鳥の共通時計と飛行表示を管理する</summary>
    public sealed class SeabirdFlight : ITickable, IDisposable
    {
        public const int EmptyCanId = 4003;
        private readonly UpgradeService _upgrades;
        private readonly GameProgress _progress;
        private readonly GameSaveCoordinator _save;
        private readonly PlayerInputReader _player;
        private readonly WeeklyRuleService _rules;
        private readonly EconomyAssets _assets;
        private FishingTargetProvider[] _targets;
        private GameObject _flock;
        private GameObject _notice;
        private List<SeabirdModel> _models;
        private Vector3 _start, _water, _lateral;
        private float _flightElapsed;
        private int _lastLevel;
        private bool _disposed;

        /// <summary>釣り場の共有状態と表示素材を受け取る</summary>
        /// <example>FishingSceneLifetimeScopeから生成する</example>
        public SeabirdFlight(UpgradeService upgrades, GameProgress progress, GameSaveCoordinator save,
            PlayerInputReader player, WeeklyRuleService rules, EconomyAssets assets)
        {
            _upgrades = upgrades;
            _progress = progress;
            _save = save;
            _player = player;
            _rules = rules;
            _assets = assets;
            _save.SessionReset += ClearFlight;
            _progress.CaptureStarted += ClearFlight;
        }

        // 購入済み回数を添字にして、鳥の数と出発間隔を同時に決める
        private static readonly int[] BirdCounts = { 0, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 10 };
        private static readonly float[] Intervals = { 30, 30, 28, 26, 26, 24, 24, 22, 22, 20, 20, 18, 18, 16, 16, 14, 14, 11, 11, 8, 5 };

        /// <summary>購入回数から出発する羽数を返す</summary>
        /// <param name="level">購入済み回数</param><returns>未購入なら0羽</returns>
        /// <example>Birds(20)は10を返す</example>
        public static int Birds(int level) => BirdCounts[Mathf.Clamp(level, 0, 20)];

        /// <summary>購入回数から共通の出発間隔を返す</summary>
        /// <param name="level">購入済み回数</param><returns>実時間の秒数</returns>
        /// <example>Interval(20)は5秒を返す</example>
        public static float Interval(int level) => Intervals[Mathf.Clamp(level, 0, 20)];

        /// <summary>釣り場でだけ共通クールタイムを進め、期限で運搬を開始する</summary>
        /// <example>VContainerの毎フレーム更新から呼ぶ</example>
        public void Tick()
        {
            int level = _upgrades.SeabirdLevel;
            if (_disposed || level <= 0 || Time.deltaTime <= 0f || _player == null) return;

            // 強化直後も新しい間隔を超えて待たせない
            if (level != _lastLevel)
            {
                _lastLevel = level;
                _save.SetSeabirdCooldown(Mathf.Min(_save.SeabirdCooldownRemaining, Interval(level)));
            }

            UpdateFlight();
            float remaining = Mathf.Max(0f, _save.SeabirdCooldownRemaining - Time.deltaTime);
            _save.SetSeabirdCooldown(remaining);
            if (remaining > 0f || _models != null) return;

            Dispatch(true);
        }

        /// <summary>現在の釣り場と時間帯から運搬物を確定して保存する</summary>
        /// <param name="showFlight">飛行と通知を表示する場合true</param>
        /// <example>通常はTickから表示付きで呼ぶ</example>
        private void Dispatch(bool showFlight)
        {
            int level = _upgrades.SeabirdLevel;
            // 魚影が消えている間もスポットの候補を使い、主人公の釣果を要求しない
            if (_targets == null)
                _targets = UnityEngine.Object.FindObjectsByType<FishingTargetProvider>(FindObjectsSortMode.None);
            var spots = new List<FishingTargetProvider>();
            foreach (var target in _targets)
                if (target != null && target.gameObject.scene == _player.gameObject.scene
                    && target.FishCandidates != null && target.FishCandidates.Count > 0) spots.Add(target);
            if (spots.Count == 0) return;

            // 主人公に近い釣り場を使い、遠方の飛行で群れが見失われるのを防ぐ
            var selected = spots[0];
            float nearest = float.PositiveInfinity;
            foreach (var spot in spots)
            {
                Vector3 distance = spot.transform.position - _player.transform.position;
                distance.y = 0f;
                if (distance.sqrMagnitude >= nearest) continue;
                nearest = distance.sqrMagnitude;
                selected = spot;
            }
            var candidates = new List<FishDefinition>();
            bool night = _progress.CurrentTimeOfDay == TimeOfDay.Night;
            int? excluded = _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish);
            var forced = _rules?.ForcedFish;
            if (forced != null)
            {
                if (forced.ItemId != excluded && (night || !forced.IsAbnormal)) candidates.Add(forced);
            }
            else
            {
                foreach (var fish in selected.FishCandidates)
                    if (fish != null && fish.ItemId != excluded && (night || !fish.IsAbnormal)) candidates.Add(fish);
            }

            var items = new Dictionary<int, int>();
            var fishIds = new List<int>();
            int birds = Birds(level);
            var cans = new bool[birds];
            for (int i = 0; i < birds; i++)
            {
                // 魚の候補がない場合は出発を待ち、設定された抽選率を保つ
                if (candidates.Count == 0) return;
                cans[i] = UnityEngine.Random.value >= 0.5f;
                int id = cans[i] ? EmptyCanId : candidates[UnityEngine.Random.Range(0, candidates.Count)].ItemId;
                if (!cans[i]) fishIds.Add(id);
                items.TryGetValue(id, out int count);
                items[id] = count + 1;
            }

            // 運搬物と次の出発までの時間を同じ保存に含める
            _save.SetSeabirdCooldown(Interval(level));
            if (!_save.TryDeliverSeabirds(items, fishIds))
            {
                _save.SetSeabirdCooldown(0f);
                return;
            }

            if (showFlight)
            {
                StartFlight(cans, selected.transform.position);
                ShowNotice(fishIds.Count, birds - fishIds.Count);
            }
        }

        /// <summary>運搬確定後の群れを釣り場に生成する</summary>
        /// <param name="cans">各鳥が空き缶を運ぶ場合true</param><param name="water">向かう海面</param>
        /// <example>保存成功後に呼ぶ</example>
        private void StartFlight(bool[] cans, Vector3 water)
        {
            _water = water;
            _start = _player.transform.position + Vector3.up * 1.5f;
            var camera = Camera.main;
            _lateral = camera != null ? camera.transform.right : Vector3.right;
            _lateral.y = 0f;
            _lateral.Normalize();

            // 飛行表示を主人公の近くに収め、遠い釣り場でも画面内に見せる
            Vector3 travel = _water - _start;
            Vector3 horizontal = new Vector3(travel.x, 0f, travel.z);
            if (horizontal.magnitude > 6f)
            {
                horizontal = horizontal.normalized * 6f;
                _water = _start + horizontal;
                _water.y = _player.transform.position.y;
            }
            _flightElapsed = 0f;
            _flock = new GameObject("Seabird flight");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_flock, _player.gameObject.scene);
            _models = new List<SeabirdModel>();
            for (int i = 0; i < cans.Length; i++)
            {
                var model = SeabirdModel.Create(_assets.SeabirdPrefab);
                model.transform.SetParent(_flock.transform, false);
                model.transform.position = _start + _lateral * ((i - (cans.Length - 1) * 0.5f) * 0.32f);
                model.SetCanCargo(cans[i]);
                _models.Add(model);
            }
        }

        /// <summary>群れを海面へ飛ばし、岸へ戻ったら表示を片付ける</summary>
        /// <example>Tickから停止していない間だけ呼ぶ</example>
        private void UpdateFlight()
        {
            if (_models == null) return;
            if (_flock == null) { ClearFlight(); return; }
            _flightElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_flightElapsed / 2.5f);
            Vector3 shore = _player.transform.position + Vector3.up * 1.5f;
            for (int i = 0; i < _models.Count; i++)
            {
                var model = _models[i];
                if (model == null) continue;
                float arc = Mathf.Sin(t * Mathf.PI);
                Vector3 pos = Vector3.Lerp(_start, shore, t)
                    + (_water - Vector3.Lerp(_start, shore, 0.5f)) * arc
                    + Vector3.up * (arc * (2f + i * 0.2f));
                pos += _lateral * ((i - (_models.Count - 1) * 0.5f) * 0.32f);
                Vector3 direction = pos - model.transform.position;
                model.transform.position = pos;
                if (direction.sqrMagnitude > 0.00001f)
                    model.transform.rotation = Quaternion.Slerp(model.transform.rotation,
                        Quaternion.LookRotation(direction), 1f - Mathf.Exp(-Time.deltaTime * 8f));
                model.Animate(_flightElapsed, i, t > 0.5f, null);
            }
            if (t >= 1f) ClearFlight();
        }

        /// <summary>確定した魚と空き缶の個数を短時間表示する</summary>
        /// <param name="fish">魚の匹数</param><param name="cans">空き缶の個数</param>
        /// <example>配達保存に成功したときに呼ぶ</example>
        private void ShowNotice(int fish, int cans)
        {
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
            _notice = new GameObject("Seabird delivery");
            var canvas = _notice.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = _notice.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var panel = new GameObject("Delivery background", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_notice.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.32f, 0.07f);
            panelRect.anchorMax = new Vector2(0.68f, 0.14f);
            panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
            var background = panel.GetComponent<Image>();
            background.color = new Color(0.08f, 0.16f, 0.20f, 0.90f);
            background.raycastTarget = false;

            var label = new GameObject("Delivery", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(panel.transform, false);
            if (_assets.Font != null) label.font = _assets.Font;
            label.text = $"海鳥が運搬　魚 ×{fish}　空き缶 ×{cans}";
            label.fontSize = 30;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.outlineWidth = 0.2f;
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            UnityEngine.Object.Destroy(_notice, 3f);
        }

        /// <summary>シーン移動や進行の復元時に表示だけを片付ける</summary>
        /// <example>保存済み運搬物は再加算しない</example>
        private void ClearFlight()
        {
            if (_flock != null) UnityEngine.Object.Destroy(_flock);
            _flock = null;
            _models = null;
        }

        /// <summary>シーン終了時に表示と購読を解放する</summary>
        /// <example>VContainerがシーン終了時に呼ぶ</example>
        public void Dispose()
        {
            _disposed = true;
            _save.SessionReset -= ClearFlight;
            _progress.CaptureStarted -= ClearFlight;
            ClearFlight();
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
        }
    }
}
