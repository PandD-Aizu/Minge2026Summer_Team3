using System;
using AutoNets;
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
        private sealed class Flight
        {
            public GameObject Root;
            public List<SeabirdModel> Models = new();
            public List<Vector3> Offsets = new();
            public Vector3 Start, Water, Lateral;
            public float Elapsed;
        }
        private FishingTargetProvider[] _targets;
        private GameObject _notice;
        private readonly List<Flight> _flights = new();
        private readonly System.Random _formationRandom = new();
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
            if (remaining > 0f) return;

            Dispatch(true);
        }

        /// <summary>現在の釣り場と時間帯から運搬物を確定して保存する</summary>
        /// <param name="showFlight">飛行と通知を表示する場合true</param>
        /// <example>通常はTickから表示付きで呼ぶ</example>
        private void Dispatch(bool showFlight)
        {
            // 魚がいない時間帯は出発せず、次の出現まで待つ
            if (_rules?.NoFish == true) return;
            int level = _upgrades.SeabirdLevel;
            // 魚影が消えている間もスポットの候補を使い、主人公の釣果を要求しない
            if (_targets == null)
                _targets = UnityEngine.Object.FindObjectsByType<FishingTargetProvider>(FindObjectsSortMode.None);
            var spots = new List<FishingTargetProvider>();
            foreach (var target in _targets)
                if (target != null && target.gameObject.scene == _player.gameObject.scene
                    && target.FishCandidates != null && target.FishCandidates.Count > 0) spots.Add(target);
            if (spots.Count == 0) return;

            // 主人公から離れた釣り場を優先して海鳥の採集先を選ぶ
            var selected = spots[0];
            float farthest = float.NegativeInfinity;
            foreach (var spot in spots)
            {
                Vector3 distance = spot.transform.position - _player.transform.position;
                distance.y = 0f;
                if (distance.sqrMagnitude <= farthest) continue;
                farthest = distance.sqrMagnitude;
                selected = spot;
            }
            var candidates = new List<FishDefinition>();
            bool night = _rules?.NightFish ?? _progress.CurrentTimeOfDay == TimeOfDay.Night;
            int? excluded = _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish);
            var forced = _rules?.ForcedFish;
            if (forced != null)
            {
                if (forced.ItemId != excluded && (night || !forced.IsAbnormal)) candidates.Add(forced);
            }
            else
            {
                foreach (var fish in selected.FishCandidates)
                    if (fish != null && fish.ItemId != excluded && fish.ItemId != WeeklyRuleService.RedFishId
                        && (night || !fish.IsAbnormal)) candidates.Add(fish);
            }

            var items = new Dictionary<int, int>();
            var fishIds = new List<int>();
            int birds = Birds(level);
            int fishAmount = _rules != null && (_rules.Is(RuleType.NoRod) || _rules.IsBloodMoon) ? _rules.PassiveMultiplier : 1;
            float rarity = _rules?.RarityMultiplier ?? 1f;
            var cargo = new int[birds];
            int cans = 0, wood = 0, stone = 0;
            for (int i = 0; i < birds; i++)
            {
                // 魚の候補がない場合は出発を待ち、設定された抽選率を保つ
                if (candidates.Count == 0) return;
                // 8通りのうち魚を4、空き缶を2、木材と石ころを各1にする
                int roll = UnityEngine.Random.Range(0, 8);
                int id;
                if (roll < 4)
                {
                    id = candidates[FishSpawnLottery.DrawIndex(candidates, rarity)].ItemId;
                    for (int j = 0; j < fishAmount; j++) fishIds.Add(id);
                }
                else if (roll < 6) { id = EmptyCanId; cans++; }
                else if (roll == 6) { id = AutoNetSettings.WoodId; wood++; }
                else { id = AutoNetSettings.StoneId; stone++; }
                cargo[i] = id;
                items.TryGetValue(id, out int count);
                items[id] = count + (roll < 4 ? fishAmount : 1);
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
                StartFlight(cargo, selected.transform.position);
                ShowNotice(fishIds.Count, cans, wood, stone);
            }
        }

        /// <summary>運搬確定後の群れを釣り場に生成する</summary>
        /// <param name="cargo">各鳥の運搬アイテムID</param><param name="water">向かう海面</param>
        /// <example>保存成功後に呼ぶ</example>
        private void StartFlight(int[] cargo, Vector3 water)
        {
            var flight = new Flight { Water = water };
            var camera = Camera.main;
            flight.Lateral = camera != null ? camera.transform.right : Vector3.right;
            flight.Lateral.y = 0f;
            flight.Lateral.Normalize();

            // 採集先に近い側の画面端から飛来させる
            Vector3 shore = _player.transform.position + Vector3.up * 1.5f;
            float side = Vector3.Dot(flight.Water - shore, flight.Lateral) >= 0f ? 1f : -1f;
            flight.Start = shore + flight.Lateral * (side * 12f) + Vector3.up * 2f;
            if (camera != null)
            {
                Vector3 viewport = camera.WorldToViewportPoint(shore);
                viewport.x = side > 0f ? 1.15f : -0.15f;
                viewport.y = Mathf.Clamp(viewport.y + 0.15f, 0.15f, 0.85f);
                viewport.z = Mathf.Max(viewport.z, camera.nearClipPlane + 1f);
                flight.Start = camera.ViewportToWorldPoint(viewport);
            }
            flight.Root = new GameObject("Seabird flight");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(flight.Root, _player.gameObject.scene);
            for (int i = 0; i < cargo.Length; i++)
            {
                var model = SeabirdModel.Create(_assets.SeabirdPrefab);
                model.transform.SetParent(flight.Root.transform, false);
                // 各鳥の位置を一度だけ抽選し、飛行中も群れの広がりを保つ
                Vector3 offset = CreateFormationOffset(flight.Lateral);
                flight.Offsets.Add(offset);
                model.transform.position = flight.Start + offset;
                model.SetMaterialCargo(cargo[i]);
                flight.Models.Add(model);
            }
            _flights.Add(flight);
        }

        /// <summary>横、高さ、前後に広がる群れの中から一羽の位置を選ぶ</summary>
        /// <param name="lateral">水平面上の横方向</param>
        /// <returns>群れの中心からの位置差</returns><example>飛行開始時に各鳥へ一度割り当てる</example>
        private Vector3 CreateFormationOffset(Vector3 lateral)
        {
            Vector3 sample;
            do
            {
                sample = new Vector3((float)_formationRandom.NextDouble() * 2f - 1f,
                    (float)_formationRandom.NextDouble() * 2f - 1f,
                    (float)_formationRandom.NextDouble() * 2f - 1f);
            } while (sample.sqrMagnitude > 1f);

            Vector3 forward = Vector3.Cross(lateral, Vector3.up).normalized;
            return lateral * (sample.x * 2f) + Vector3.up * (sample.y * 1.2f)
                + forward * (sample.z * 2f);
        }

        /// <summary>群れを海面へ飛ばし、岸へ戻ったら表示を片付ける</summary>
        /// <example>Tickから停止していない間だけ呼ぶ</example>
        private void UpdateFlight()
        {
            for (int index = _flights.Count - 1; index >= 0; index--)
            {
                var flight = _flights[index];
                if (flight.Root == null) { _flights.RemoveAt(index); continue; }
                flight.Elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(flight.Elapsed / _assets.SeabirdFlightDuration);
                Vector3 shore = _player.transform.position + Vector3.up * 1.5f;
                for (int i = 0; i < flight.Models.Count; i++)
                {
                    var model = flight.Models[i];
                    if (model == null) continue;
                    float arc = Mathf.Sin(t * Mathf.PI);
                    Vector3 pos = Vector3.Lerp(flight.Start, shore, t)
                        + (flight.Water - Vector3.Lerp(flight.Start, shore, 0.5f)) * arc
                        + Vector3.up * (arc * 2f);
                    pos += flight.Offsets[i];
                    // 小さな揺れの位相を変え、飛行中も自然な位置差をつける
                    pos += Vector3.up * (Mathf.Sin(flight.Elapsed * 2f + i * 1.7f) * 0.15f);
                    Vector3 direction = pos - model.transform.position;
                    model.transform.position = pos;
                    if (direction.sqrMagnitude > 0.00001f)
                        model.transform.rotation = Quaternion.Slerp(model.transform.rotation,
                            Quaternion.LookRotation(direction), 1f - Mathf.Exp(-Time.deltaTime * 8f));
                    model.Animate(flight.Elapsed, i, t > 0.5f, null);
                }
                if (t >= 1f)
                {
                    UnityEngine.Object.Destroy(flight.Root);
                    _flights.RemoveAt(index);
                }
            }
        }

        /// <summary>確定した魚と空き缶の個数を短時間表示する</summary>
        /// <param name="fish">魚の匹数</param><param name="cans">空き缶の個数</param><param name="wood">木材の個数</param><param name="stone">石ころの個数</param>
        /// <example>配達保存に成功したときに呼ぶ</example>
        private void ShowNotice(int fish, int cans, int wood, int stone)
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
            panelRect.anchorMin = new Vector2(0.18f, 0.07f);
            panelRect.anchorMax = new Vector2(0.82f, 0.14f);
            panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
            var background = panel.GetComponent<Image>();
            background.color = new Color(0.08f, 0.16f, 0.20f, 0.90f);
            background.raycastTarget = false;

            var label = new GameObject("Delivery", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(panel.transform, false);
            if (_assets.Font != null) label.font = _assets.Font;
            label.text = $"海鳥が運搬　魚 ×{fish}　空き缶 ×{cans}　木材 ×{wood}　石ころ ×{stone}";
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
            foreach (var flight in _flights)
                if (flight.Root != null) UnityEngine.Object.Destroy(flight.Root);
            _flights.Clear();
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
