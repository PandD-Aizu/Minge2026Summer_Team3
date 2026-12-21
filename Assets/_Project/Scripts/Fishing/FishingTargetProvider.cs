using _Project.Scripts.Data.Fish;
using UnityEngine;
using _Project.Scripts.Core;
using R3;
using VContainer;
using System.Collections.Generic;
using MiniGame;
using Quota;

namespace Fishing
{
    /// <summary>
    /// 釣り場の魚候補と現在のFishDefinitionを保持する
    /// </summary>
    public class FishingTargetProvider : MonoBehaviour
    {
        [SerializeField] private FishDefinition[] _fishCandidates;
        [Header("最終ノルマ専用 任意")]
        [SerializeField] private FishDefinition _specialFish;
        [SerializeField] private MiniGameSettings _specialFirstGame;
        [SerializeField] private MiniGameSettings _specialSecondGame;
        private QuotaPresenter _quota;

        private FishDefinition _fishDefinition;
        internal System.Func<bool> SelectionLocked;
        private bool _selectionPending;
        internal event System.Action FishChanged;
        private GameProgress _gameProgress;
        private System.IDisposable _timeSubscription;
        private WeeklyRuleService _rules;
        private InventoryData.ConsumableEffects _effects;

        public FishDefinition FishDefinition => _fishDefinition;
        public IReadOnlyList<FishDefinition> FishCandidates => _fishCandidates;
        public bool IsSpecialSpot => _specialFish != null;
        public bool CanSpawn => IsSpecialSpot ? IsSpecialAvailable : _rules?.NoFish != true;
        public float SpawnMultiplier => IsSpecialSpot ? 1f : _rules?.SpawnMultiplier ?? 1f;
        private bool NightFish => _rules?.NightFish ?? _gameProgress?.CurrentTimeOfDay == TimeOfDay.Night;
        public bool IsSpecialAvailable => IsSpecialSpot && _quota != null && _quota.IsActiveSpecialQuota(_specialFish);
        public MiniGameSettings SpecialFirstGame => _specialFirstGame;
        public MiniGameSettings SpecialSecondGame => _specialSecondGame;

        /// <summary>出現中の魚が現在の時間帯と掟で獲得可能か返す</summary>
        public bool IsCurrentFishAllowed()
        {
            if (IsSpecialSpot) return IsSpecialAvailable && _fishDefinition == _specialFish;
            if (!CanSpawn) return false;
            if (_fishDefinition == null || _fishDefinition.ItemId == _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish)) return false;
            if (_rules?.ForcedFish != null && _rules.ForcedFish.ItemId != _fishDefinition.ItemId) return false;
            if (_fishDefinition.ItemId == WeeklyRuleService.RedFishId) return _rules?.RedBaitActive == true && NightFish;
            return !_fishDefinition.IsAbnormal || NightFish;
        }

        /// <summary>同じ釣り場と時間帯からメイン魚以外を重複なしで抽選する</summary>
        /// <param name="main">狙った魚</param>
        /// <param name="count">追加する種類数の上限</param>
        /// <returns>抽選できた追加魚</returns>
        /// <example>SelectExtras(mainFish, 2)で最大2種類を取得する</example>
        public List<FishDefinition> SelectExtras(FishDefinition main, int count)
        {
            var result = new List<FishDefinition>();
            if (main == null || count <= 0 || _fishCandidates == null || _rules?.ForcedFish != null) return result;

            // 同じIDの候補と昼の異形魚を除く
            bool night = NightFish;
            int? excluded = _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish);
            var seen = new HashSet<int> { main.ItemId };
            var candidates = new List<FishDefinition>();
            foreach (var fish in _fishCandidates)
                if (fish != null && fish.ItemId != excluded && fish.ItemId != WeeklyRuleService.RedFishId
                    && (night || !fish.IsAbnormal) && seen.Add(fish.ItemId))
                    candidates.Add(fish);

            while (result.Count < count && candidates.Count > 0)
            {
                int index = FishSpawnLottery.DrawIndex(candidates, _rules?.RarityMultiplier ?? 1f);
                result.Add(candidates[index]);
                candidates.RemoveAt(index);
            }
            return result;
        }

        /// <summary>表示済みの魚影も直前の釣果と重複しないよう確認する 引数はなし</summary>
        /// <returns>釣りを始める魚 候補がなければnull</returns>
        /// <example>インタラクト時にGetFishForCatch()で魚を受け取る</example>
        public FishDefinition GetFishForCatch()
        {
            if (IsSpecialSpot) return IsSpecialAvailable ? _specialFish : null;
            if (!CanSpawn) return null;
            // 別の魚影を釣った後は、出現時の抽選結果が古くなっている場合がある
            if (_fishDefinition == null || (_rules?.ForcedFish == null && _fishDefinition.ItemId == _gameProgress?.LastCaughtFishId))
                SelectFish();

            return _fishDefinition;
        }

        /// <summary>時間帯を接続し、表示中の魚も時間帯変更時に抽選し直す 戻り値はなし</summary>
        /// <param name="gameProgress">現在の時間帯と変更通知を持つゲーム進行</param>
        /// <example>FishingSpotLifetimeScopeに登録したコンポーネントへVContainerが注入する</example>
        [Inject]
        public void Construct(GameProgress gameProgress, WeeklyRuleService rules = null, QuotaPresenter quota = null,
            InventoryData.ConsumableEffects effects = null)
        {
            _timeSubscription?.Dispose();
            if (_rules != null) _rules.FishAvailabilityChanged -= HandleFishAvailabilityChanged;
            _rules = rules;
            if (_rules != null) _rules.FishAvailabilityChanged += HandleFishAvailabilityChanged;
            _gameProgress = gameProgress;
            _quota = quota;
            _effects = effects;

            // 注入前に魚影が準備されていた場合も実際の時間帯に合わせる
            if (_fishDefinition != null) SelectFish();

            _timeSubscription = gameProgress.TimeOfDayChanged.Subscribe(_ =>
            {
                if (_fishDefinition != null) SelectFish();
            });
        }

        /// <summary>
        /// 夜は全種類、それ以外は普通の魚から今回の魚を抽選する 引数と戻り値はなし
        /// </summary>
        /// <example>FishingSpotで魚影を準備するときにSelectFish()を呼ぶ</example>
        public void SelectFish()
        {
            if (SelectionLocked?.Invoke() == true) { _selectionPending = true; return; }
            _selectionPending = false;
            SelectFishCore();
            FishChanged?.Invoke();
        }

        /// <summary>予約解除後に保留した魚種更新を反映する</summary>
        internal void RefreshPendingSelection()
        {
            if (_selectionPending) SelectFish();
        }

        /// <summary>時間帯と掟に合う魚を抽選する</summary>
        private void SelectFishCore()
        {
            if (IsSpecialSpot)
            {
                _fishDefinition = IsSpecialAvailable ? _specialFish : null;
                return;
            }
            // 抽選できないときは以前の魚を残さない
            _fishDefinition = null;
            if (!CanSpawn) return;
            if (_rules?.ForcedFish != null)
            {
                _fishDefinition = _rules.ForcedFish;
                return;
            }
            if (_fishCandidates == null || _fishCandidates.Length == 0)
            {
                _fishDefinition = null;
                Debug.LogError("FishingTargetProviderに魚候補を設定してください", this);
                return;
            }

            // 初期化前は昼として扱い、nullや昼の異形魚を候補から除く
            bool allowAbnormal = NightFish;
            int? excluded = _rules?.ActiveItem(WeeklyRuleEffect.ExcludeFish);
            float rarity = _rules?.RarityMultiplier ?? 1f;

            // 赤い夜魚は餌を撒いた夜だけ通常の抽選に先立って候補に入れる
            if (allowAbnormal && _rules?.RedBaitActive == true && _rules.RedFish != null
                && excluded != WeeklyRuleService.RedFishId && _gameProgress?.LastCaughtFishId != WeeklyRuleService.RedFishId
                && Random.value < _rules.GetActiveRule(RuleType.RedBait).chance)
            {
                _fishDefinition = _rules.RedFish;
                return;
            }

            int candidateCount = 0;
            foreach (var fish in _fishCandidates)
            {
                if (fish != null && fish.ItemId != excluded && fish.ItemId != WeeklyRuleService.RedFishId
                    && (allowAbnormal || !fish.IsAbnormal)
                    && fish.ItemId != _gameProgress?.LastCaughtFishId)
                    candidateCount += FishSpawnLottery.Weight(fish, rarity) * (_effects?.GetFishWeight(fish.ItemId) ?? 1);
            }

            if (candidateCount == 0)
            {
                Debug.LogError("現在の時間帯で直前の釣果と異なる魚候補がない 普通の魚を複数設定してほしい", this);
                return;
            }

            // 既存の候補の重複を保ち、餌の効果中は対象魚の重みを増やす
            int selectedIndex = Random.Range(0, candidateCount);
            foreach (var fish in _fishCandidates)
            {
                if (fish == null || fish.ItemId == excluded || fish.ItemId == WeeklyRuleService.RedFishId
                    || (!allowAbnormal && fish.IsAbnormal)
                    || fish.ItemId == _gameProgress?.LastCaughtFishId) continue;
                selectedIndex -= FishSpawnLottery.Weight(fish, rarity) * (_effects?.GetFishWeight(fish.ItemId) ?? 1);
                if (selectedIndex >= 0) continue;

                _fishDefinition = fish;
                return;
            }
        }

        /// <summary>時間帯通知の購読を解放する 引数と戻り値はなし</summary>
        /// <example>シーンのアンロード時にUnityが呼ぶ</example>
        private void OnDestroy()
        {
            _timeSubscription?.Dispose();
            if (_rules != null) _rules.FishAvailabilityChanged -= HandleFishAvailabilityChanged;
        }

        /// <summary>翌日の魚制限が変わったら表示中の候補も抽選し直す</summary>
        /// <example>WeeklyRuleServiceの時計通知から呼ばれる</example>
        private void HandleFishAvailabilityChanged()
        {
            if (_fishDefinition != null) SelectFish();
        }
    }
}
