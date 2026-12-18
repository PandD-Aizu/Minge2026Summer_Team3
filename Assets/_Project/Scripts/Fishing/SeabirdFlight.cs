using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;
using Fishing;
using Controller;
using SaveSettings;
using TMPro;
using UnityEngine;
using Upgrades;

namespace _Project.Scripts.Fishing
{
    /// <summary>主人公の釣果から海鳥の一便を開始し、岸への到着で配達を確定する</summary>
    public sealed class SeabirdFlight : IDisposable
    {
        private readonly UpgradeService _upgrades;
        private readonly GameProgress _progress;
        private readonly GameSaveCoordinator _save;
        private readonly PlayerInputReader _player;
        private readonly WeeklyRuleService _rules;
        private readonly EconomyAssets _assets;
        private readonly ClockController _clock;
        private CancellationTokenSource _flight;
        private GameObject _flock;
        private GameObject _notice;
        private bool _disposed;

        public SeabirdFlight(UpgradeService upgrades, GameProgress progress, GameSaveCoordinator save,
            PlayerInputReader player, WeeklyRuleService rules, EconomyAssets assets, ClockController clock)
        {
            _upgrades = upgrades;
            _progress = progress;
            _save = save;
            _player = player;
            _rules = rules;
            _assets = assets;
            _clock = clock;
            _save.SessionReset += Cancel;
            _progress.CaptureStarted += Cancel;
        }

        /// <summary>購入段階ごとの見える羽数を返す</summary>
        public static int Birds(int level) => level <= 0 ? 0 : level == 1 ? 1 : level == 2 ? 3 : 10;

        /// <summary>購入段階ごとの配達匹数を返す</summary>
        public static int FishCount(int level) => level <= 0 ? 0 : level == 1 ? 1 : level == 2 ? 2 : 4;

        /// <summary>引き上げ完了時だけ候補を選び、待機時間が過ぎていれば出発する</summary>
        /// <param name="targets">釣った場所の魚候補</param>
        /// <param name="water">着水位置</param>
        public void TryStart(FishingTargetProvider targets, Vector3 water)
        {
            int level = _upgrades.SeabirdLevel;
            float now = _progress.GameSeconds.CurrentValue;
            if (_disposed || level <= 0 || _flight != null || now < _save.SeabirdNextSeconds ||
                targets == null || _player == null || !_player.isActiveAndEnabled) return;
            var candidates = new List<FishDefinition>();
            bool night = _progress.CurrentTimeOfDay == TimeOfDay.Night;
            int? excluded = _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish);
            var forced = _rules?.ForcedFish;
            foreach (var fish in targets.FishCandidates)
                if (fish != null && fish.ItemId != excluded && (night || !fish.IsAbnormal) &&
                    (forced == null || fish.ItemId == forced.ItemId)) candidates.Add(fish);
            if (candidates.Count == 0) return;
            var catchFish = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            _flight = new CancellationTokenSource();
            _save.SetSeabirdNext(now + 3600f);
            FlyAsync(Birds(level), FishCount(level), catchFish, water, _flight).Forget();
        }

        /// <summary>飛行経路を更新し、到着時に一度だけ魚を届ける</summary>
        private async UniTask FlyAsync(int birds, int count, FishDefinition fish, Vector3 water,
            CancellationTokenSource flight)
        {
            var models = new List<SeabirdModel>();
            Vector3 start = _player.transform.position + Vector3.up * 1.5f;
            Vector3 shore = start;
            Vector3 offshore = water + (water - start).normalized * 3f;
            offshore.y = water.y;
            try
            {
                _flock = new GameObject("Seabird flight");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_flock, _player.gameObject.scene);
                for (int i = 0; i < birds; i++)
                {
                    var model = SeabirdModel.Create(_assets.SeabirdPrefab);
                    model.transform.SetParent(_flock.transform, false);
                    Vector3 heading = offshore - start;
                    heading.y = 0f;
                    float side = birds > 1 ? Mathf.Sin(i * 2.4f) * 5f : 0f;
                    model.transform.position = start + Vector3.Cross(Vector3.up, heading.normalized) * side * 0.3f;
                    if (heading.sqrMagnitude > 0.000001f)
                        model.transform.rotation = Quaternion.LookRotation(heading);
                    models.Add(model);
                }

                float elapsed = 0f;
                while (elapsed < 15f)
                {
                    flight.Token.ThrowIfCancellationRequested();
                    if (_player == null || !_player.isActiveAndEnabled || !_flock)
                        return;
                    if (_clock.IsPaused || Time.deltaTime <= 0f)
                    {
                        await UniTask.Yield(PlayerLoopTiming.Update, flight.Token);
                        continue;
                    }
                    elapsed += Time.deltaTime;
                    shore = _player.transform.position + Vector3.up * 1.5f;
                    for (int i = 0; i < birds; i++)
                    {
                        float delay = birds > 1 ? i * 0.24f : 0f;
                        float t = Mathf.Clamp01((elapsed - delay) / (15f - (birds - 1) * 0.24f));
                        float side = birds > 1 ? Mathf.Sin(i * 2.4f) * 5f : 0f;
                        Vector3 lateral = Vector3.Cross(Vector3.up, (offshore - start).normalized) * side;
                        Vector3 a = start + lateral * 0.3f;
                        Vector3 b = offshore + lateral;
                        if (birds > 1)
                        {
                            Vector3 forward = offshore - start;
                            forward.y = 0f;
                            b += forward.normalized * (Mathf.Cos(i * 2.4f) * 1.5f);
                        }
                        Vector3 end = shore + lateral * 0.35f;
                        Vector3 pos = Vector3.Lerp(a, end, t) + (b - Vector3.Lerp(a, end, 0.5f))
                            * Mathf.Sin(t * Mathf.PI);
                        pos.y = Mathf.Lerp(Mathf.Lerp(a.y, end.y, t), b.y + 0.65f,
                            Mathf.Pow(Mathf.Sin(t * Mathf.PI), 8f))
                            + Mathf.Sin(t * Mathf.PI) * (3f + i * 0.35f) * (1f - Mathf.Pow(Mathf.Sin(t * Mathf.PI), 8f));
                        var model = models[i];
                        Vector3 previous = model.transform.position;
                        model.transform.position = pos;
                        Vector3 direction = pos - previous;
                        Vector3 horizontal = direction;
                        horizontal.y = 0f;
                        if (direction.sqrMagnitude > 0.00001f && horizontal.sqrMagnitude > 0.000001f)
                        {
                            float pitch = Mathf.Clamp(-Mathf.Atan2(direction.y, horizontal.magnitude) * Mathf.Rad2Deg, -75f, 75f);
                            Quaternion heading = Quaternion.LookRotation(horizontal);
                            model.transform.rotation = Quaternion.Slerp(model.transform.rotation,
                                heading * Quaternion.Euler(pitch, 0f, 0f), 1f - Mathf.Exp(-Time.deltaTime * 8f));
                        }
                        model.Animate(elapsed, i, t > 0.5f && i < count, fish.ItemImage);
                    }
                    await UniTask.Yield(PlayerLoopTiming.Update, flight.Token);
                }
                if (_save.TryDeliverSeabirds(fish.ItemId, count)) ShowNotice(fish.ItemName, count);
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (_flock != null) UnityEngine.Object.Destroy(_flock);
                _flock = null;
                if (_flight == flight) _flight = null;
                flight.Dispose();
            }
        }

        /// <summary>配達結果を短時間だけ画面に表示する</summary>
        private void ShowNotice(string fish, int count)
        {
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
            _notice = new GameObject("Seabird delivery");
            var canvas = _notice.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var label = new GameObject("Delivery", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(_notice.transform, false);
            if (_assets.Font != null) label.font = _assets.Font;
            label.text = $"海鳥が {fish} ×{count} を届けた";
            label.fontSize = 24;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.outlineWidth = 0.2f;
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0.25f, 0.82f);
            rect.anchorMax = new Vector2(0.75f, 0.9f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            UnityEngine.Object.Destroy(_notice, 4f);
        }

        private void Cancel() => _flight?.Cancel();

        /// <summary>シーン終了時に便と通知を破棄する</summary>
        public void Dispose()
        {
            _disposed = true;
            _save.SessionReset -= Cancel;
            _progress.CaptureStarted -= Cancel;
            Cancel();
            if (_notice != null) UnityEngine.Object.Destroy(_notice);
        }
    }
}
