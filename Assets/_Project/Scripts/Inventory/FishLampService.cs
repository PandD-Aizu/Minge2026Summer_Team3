using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Item;
using _Project.Scripts.Data;
using _Project.Scripts.Data.Fish;
using Fishing;
using R3;
using SaveSettings;
using UnityEngine;

namespace InventoryData
{
    /// <summary>集魚灯の設置、ゲーム内時刻による蓄積、未回収魚をシーン間で保持する</summary>
    public sealed class FishLampService : IDisposable
    {
        public const int ItemId = 4002;
        internal const int LegacyUpgradeId = 6;
        public const int Capacity = 3;
        public const float Interval = 3600f;
        private readonly GameProgress _progress;
        private readonly Inventory _inventory;
        private readonly ItemCatalog _items;
        private readonly WeeklyRuleService _rules;
        private readonly EconomyAssets _assets;
        private readonly IDisposable _clock;
        private List<FishLampSaveData> _states = new();
        public bool Armed { get; private set; }
        public bool Placed => _states.Count > 0;
        public int Count => _states.Count == 0 ? 0 : _states[0].fishIds.Count;
        public int PlacementCount => _states.Count;
        public event Action Changed;
        public event Action Accumulated;

        /// <summary>共有時計と魚定義を使って灯りの状態を更新する</summary>
        /// <param name="progress">累積ゲーム秒</param>
        /// <param name="inventory">集魚灯の所持数と設置時の消費</param>
        /// <param name="items">保存した魚IDの定義</param>
        /// <param name="rules">魚種の制限</param>
        public FishLampService(GameProgress progress, Inventory inventory, ItemCatalog items, WeeklyRuleService rules,
            EconomyAssets assets)
        {
            _progress = progress;
            _inventory = inventory;
            _items = items;
            _rules = rules;
            _assets = assets;
            _clock = progress.GameSeconds.Subscribe(Advance);
        }

        /// <summary>所持している灯りを消費せずに設置準備する</summary>
        /// <returns>装備できた場合true</returns>
        public bool TryArm()
        {
            if (!_inventory.Has(ItemId)) return false;
            Armed = true;
            Changed?.Invoke();
            return true;
        }

        /// <summary>表示と保存に使う設置位置のコピーを返す</summary>
        public FishLampSaveData Capture()
        {
            return _states.Count == 0 ? null : Copy(_states[0]);
        }

        /// <summary>全設置灯の独立した保存用コピーを返す</summary>
        public List<FishLampSaveData> CaptureAll()
        {
            return _states.ConvertAll(Copy);
        }

        /// <summary>灯りの保存状態を複製する</summary>
        private static FishLampSaveData Copy(FishLampSaveData state)
            => JsonUtility.FromJson<FishLampSaveData>(JsonUtility.ToJson(state));

        /// <summary>旧セーブの未設置状態を含め、保存値が安全か確認する</summary>
        /// <param name="data">復元候補</param>
        /// <returns>座標、魚ID、期限が有効ならtrue</returns>
        public bool IsValid(FishLampSaveData data)
        {
            if (data == null) return true;
            if (string.IsNullOrEmpty(data.spotId) || !VectorValid(data.position) || !VectorValid(data.waterPosition)
                || !Finite(data.yaw) || !Finite(data.nextSeconds) || data.nextSeconds < 0
                || data.candidateIds == null || data.candidateIds.Count == 0 || data.fishIds == null
                || data.fishIds.Count > Capacity || (data.fishIds.Count < Capacity && data.nextSeconds <= 0)) return false;
            foreach (int id in data.candidateIds) if (!IsFish(id)) return false;
            foreach (int id in data.fishIds) if (!IsFish(id)) return false;
            return true;
        }

        /// <summary>保存点を独立した状態として復元する</summary>
        /// <param name="data">未設置ならnull</param>
        public void Restore(FishLampSaveData data)
        {
            if (!IsValid(data)) throw new ArgumentException("集魚灯の保存値が無効");
            _states = data == null ? new List<FishLampSaveData>() : new List<FishLampSaveData> { Copy(data) };
            Armed = false;
            Changed?.Invoke();
        }

        /// <summary>複数の灯りを検証して復元する</summary>
        public void RestoreAll(List<FishLampSaveData> states)
        {
            if (states != null && states.Exists(s => s == null || !IsValid(s)))
                throw new ArgumentException("集魚灯の保存値が無効");
            _states = states == null ? new List<FishLampSaveData>() : states.ConvertAll(Copy);
            Armed = false;
            Changed?.Invoke();
        }

        /// <summary>設置と1個の消費を同じ保存で確定し、失敗時は設置準備へ戻す</summary>
        /// <param name="spotId">釣り場内の魚候補の識別子</param>
        /// <param name="pose">岸の接地姿勢</param>
        /// <param name="water">水面の寄り先</param>
        /// <param name="candidates">設置地点の魚候補</param>
        /// <param name="save">現在の進行を保存する処理</param>
        /// <returns>保存まで成功した場合true</returns>
        public bool TryPlace(string spotId, Pose pose, Vector3 water, List<int> candidates, Func<bool> save)
        {
            if (!Armed || !_inventory.Has(ItemId) || save == null || _assets == null || _assets.FishLampPrefab == null
                || !IsPositionAvailable(pose.position)) return false;
            var p = pose.position;
            var next = new FishLampSaveData
            {
                spotId = spotId, position = new[] { p.x, p.y, p.z }, yaw = pose.rotation.eulerAngles.y,
                waterPosition = new[] { water.x, water.y, water.z }, candidateIds = candidates,
                nextSeconds = _progress.GameSeconds.CurrentValue + Interval
            };
            if (!IsValid(next)) return false;
            _states.Add(next);
            bool committed = false;
            try { return committed = _inventory.TryConsumeWithProgress(ItemId, save); }
            finally
            {
                if (!committed) _states.Remove(next);
                else { Armed = false; Changed?.Invoke(); }
            }
        }

        /// <summary>個別回収できるよう既存の灯りから1m以上離れているか返す</summary>
        public bool IsPositionAvailable(Vector3 position)
        {
            foreach (var lamp in _states)
            {
                var existing = lamp.position;
                if ((position - new Vector3(existing[0], existing[1], existing[2])).sqrMagnitude < 1f) return false;
            }
            return true;
        }

        /// <summary>回収魚を仮に空け、所持品と進行の保存に失敗したら戻す</summary>
        /// <param name="commit">魚IDの一覧を所持品と進行へ保存する処理</param>
        /// <returns>回収を保存できた場合true</returns>
        public bool TryCollect(Func<IReadOnlyList<int>, bool> commit) => TryCollect(0, commit);

        /// <summary>指定した灯りの魚だけを回収して保存する</summary>
        public bool TryCollect(int index, Func<IReadOnlyList<int>, bool> commit)
        {
            if (index < 0 || index >= _states.Count || _states[index].fishIds.Count == 0 || commit == null) return false;
            var state = _states[index];
            var previous = Copy(state);
            var fish = new List<int>(state.fishIds);
            state.fishIds.Clear();
            state.nextSeconds = _progress.GameSeconds.CurrentValue + Interval;
            bool committed = false;
            try { return committed = commit(fish); }
            finally
            {
                if (!committed) _states[index] = previous;
                else Changed?.Invoke();
            }
        }

        /// <summary>時刻を越えた分を期限順に蓄積し、満杯なら停止する</summary>
        /// <param name="seconds">累積ゲーム秒</param>
        private void Advance(float seconds)
        {
            if (!Finite(seconds)) return;
            bool changed = false;
            foreach (var state in _states)
            {
                while (state.nextSeconds > 0 && seconds >= state.nextSeconds && state.fishIds.Count < Capacity)
                {
                    float due = state.nextSeconds;

                    // 早送り中も捕獲時点の掟を使い、出現禁止時は捕獲せず次の周期へ進む
                    int attempts = _rules?.NoFishAt(due) == true ? 0 : _rules?.PassiveMultiplierAt(due) ?? 1;
                    for (int i = 0; i < attempts && state.fishIds.Count < Capacity; i++)
                    {
                        int? fish = SelectFish(state, due);
                        if (!fish.HasValue) break;
                        state.fishIds.Add(fish.Value);
                    }
                    state.nextSeconds = state.fishIds.Count == Capacity ? 0f : due + Interval;
                    changed = true;
                }
            }
            if (changed) { Changed?.Invoke(); Accumulated?.Invoke(); }
        }

        /// <summary>期限時刻の昼夜と掟から魚を選ぶ</summary>
        /// <param name="seconds">魚が集まる予定のゲーム秒</param>
        /// <returns>候補がなければnull</returns>
        private int? SelectFish(FishLampSaveData state, float seconds)
        {
            if (_rules?.ActiveItemAt(WeeklyRuleEffect.OnlyFish, seconds) is int forced && IsFish(forced)) return forced;
            bool night = _rules?.NightFishAt(seconds) ?? (seconds % 86400f >= 19 * 3600f || seconds % 86400f < 4 * 3600f);
            int? excluded = _rules?.ActiveItemAt(WeeklyRuleEffect.ExcludeFish, seconds);
            var candidates = new List<FishDefinition>();
            foreach (int id in state.candidateIds)
                if (id != excluded && id != WeeklyRuleService.RedFishId
                    && _items.FindById(id) is FishDefinition fish && (night || !fish.IsAbnormal))
                    candidates.Add(fish);
            if (candidates.Count == 0) return null;
            int index = FishSpawnLottery.DrawIndex(candidates, _rules?.RarityMultiplierAt(seconds) ?? 1f);
            return candidates[index].ItemId;
        }

        /// <summary>保存できる登録済みの魚IDか返す</summary>
        /// <param name="id">魚のアイテムID</param>
        /// <returns>魚として登録済みならtrue</returns>
        /// <example>設置候補の魚一覧を作る際に使う</example>
        public bool IsFish(int id) => id > 0 && _items.FindById(id) is FishDefinition;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool VectorValid(float[] v) => v != null && v.Length == 3 && Finite(v[0]) && Finite(v[1]) && Finite(v[2]);

        /// <summary>時計の購読を解放する</summary>
        public void Dispose() { _clock.Dispose(); Changed = null; Accumulated = null; }
    }
}
