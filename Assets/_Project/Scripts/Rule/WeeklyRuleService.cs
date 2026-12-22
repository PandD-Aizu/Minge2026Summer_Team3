using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Data;
using Controller;
using Input;
using R3;
using UnityEngine;
using VContainer.Unity;

/// <summary>週の掟、判定途中の値、翌朝に始まる効果をシーン間で共有する</summary>
public sealed partial class WeeklyRuleService : ITickable, IDisposable
{
    public const int MiniGameMissLimit = 3;
    public const int GrassItemId = 4001;

    private readonly RuleData[] _catalog;
    private readonly InventoryData.Inventory _inventory;
    private readonly GameProgress _progress;
    private readonly MenuInputService _menus;
    private readonly ClockController _clock;
    private readonly TMPro.TMP_FontAsset _font;
    private readonly _Project.Scripts.Data.Item.ItemCatalog _items;
    private readonly IDisposable _fishSubscription;
    private readonly IDisposable _timeSubscription;
    private WeeklyRuleSelectionView _view;
    private WeeklyRuleSaveData _state = new();
    private int _activeEffectMask;

    public event Action SelectionConfirmed;
    public event Action ProgressChanged;
    public event Action Transformation;
    private bool _reportedTransformation;
    private bool _dirty;
    public event Action FishAvailabilityChanged;
    private readonly List<RuleData> _activeRules = new();
    private readonly Dictionary<RuleType, RuleData> _activeByType = new();
    public IReadOnlyList<RuleData> ActiveRules => _activeRules;
    public RuleData Selected => _activeRules.Count == 0 ? null : _activeRules[^1];
    public bool HasWeek => _state.week > 0;
    // 朝の精算は通常どおり行い、釣りの入力が終わるまで選択画面と決定だけを保留する
    internal bool FishingInProgress { get; set; }
    private bool CanSelect => NeedsSelection && !FishingInProgress;
    public bool NeedsSelection => HasWeek && (long)Day.morning < (long)_state.firstMorning + 7
        && string.IsNullOrEmpty(_state.selectedId) && _state.candidates.Count > 0;
    public IReadOnlyList<string> Candidates => _state.candidates;

    /// <summary>Rootに登録した掟と共有時計を受け取り、確定済みの行動を監視する</summary>
    /// <param name="catalog">本編の掟アセット一覧</param>
    /// <param name="progress">時計と釣果の通知元</param>
    /// <param name="menus">選択画面の入力所有権</param>
    /// <param name="clock">選択中の時計停止</param>
    /// <param name="assets">日本語表示に使う共有フォント</param>
    /// <param name="inventory">日次精算で所持金と当日分の釣果を確認する先</param>
    /// <example>RootのEntryPointとして生成する</example>
    public WeeklyRuleService(RuleData[] catalog, GameProgress progress, MenuInputService menus,
        ClockController clock, EconomyAssets assets, InventoryData.Inventory inventory = null)
    {
        _catalog = catalog ?? Array.Empty<RuleData>();
        _progress = progress;
        _inventory = inventory;
        progress.Rules = this;
        _menus = menus;
        _clock = clock;
        _font = assets != null ? assets.Font : null;
        _items = assets != null ? assets.Items : null;
        _fishSubscription = progress.OnFishCaught.Subscribe(RecordFishCaught);
        _timeSubscription = progress.GameSeconds.Subscribe(_ => OnClockChanged());
    }

    /// <summary>保存IDから登録された掟を探す</summary>
    /// <param name="id">名称や並び順に依存しない保存ID</param>
    /// <returns>登録がなければnull</returns>
    /// <example>選択画面と保存復元で呼ぶ</example>
    public RuleData Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var rule in _catalog)
            if (rule != null && rule.RuleId == id) return rule;
        return null;
    }

    /// <summary>新しい週を開始し、前週の翌日効果を残して最初の候補を抽選する</summary>
    /// <param name="week">1から始まる本編の週番号</param>
    /// <example>週初めのチェックポイントを作る直前に呼ぶ</example>
    public void BeginWeek(int week)
    {
        if (week < 1 || _state.week == week) return;
        var effects = _state.effects;
        _state = new WeeklyRuleSaveData
        {
            week = week,
            firstMorning = MorningId,
            activeIds = new(),
            effects = effects
        };
        _activeRules.Clear();
        _activeByType.Clear();
        _reportedTransformation = false;
        StartDay(MorningId);
        DrawCandidates();
        RefreshFishAvailability();
    }

    /// <summary>有効な掟や当日の効果と矛盾しない候補を最大3件抽選する</summary>
    /// <example>朝7時に前日の精算が終わった後で呼ぶ</example>
    private void DrawCandidates()
    {
        var valid = new List<RuleData>();
        var ids = new HashSet<string>();
        foreach (var rule in _catalog)
        {
            if (rule != null && !string.IsNullOrEmpty(rule.RuleId) && ids.Add(rule.RuleId)
                && CanOffer(rule)) valid.Add(rule);
        }

        _state.candidates.Clear();
        while (valid.Count > 0 && _state.candidates.Count < 3)
        {
            int index = UnityEngine.Random.Range(0, valid.Count);
            _state.candidates.Add(valid[index].RuleId);
            valid.RemoveAt(index);
        }
    }

    /// <summary>当日と週内の両方で両立する掟かを調べる</summary>
    /// <param name="rule">抽選または確定の候補</param>
    /// <returns>既存の掟や効果と両立する場合true</returns>
    /// <example>朝の抽選とプレイヤーの選択時に呼ぶ</example>
    private bool CanOffer(RuleData rule)
    {
        if (rule.ruleType == RuleType.TutorialNarrative || Is(rule.ruleType)) return false;
        foreach (var selected in _activeRules)
            if (Conflicts(rule.ruleType, selected.ruleType) || Conflicts(selected.ruleType, rule.ruleType))
                return false;

        if (rule.ruleType == RuleType.CatchExactCount && rule.targetFish != null)
        {
            int fishId = rule.targetFish.ItemId;
            if (ActiveItem(WeeklyRuleEffect.ExcludeFish) == fishId
                || (ActiveItem(WeeklyRuleEffect.OnlyFish) is int forced && forced != fishId))
                return false;
        }
        if ((rule.ruleType is RuleType.NightDuty or RuleType.NightVariety) && !CanUseRod) return false;
        return !NightSkipped || rule.ruleType is not (RuleType.NightDuty or RuleType.NightVariety
            or RuleType.RedBait or RuleType.SeekEnemy or RuleType.EndlessNight or RuleType.BloodMoon);
    }

    /// <summary>同じ週に重ねると条件や効果が衝突する掟の組み合わせを返す</summary>
    /// <param name="first">候補側の種類</param><param name="second">比較する種類</param>
    /// <returns>両立できない組み合わせならtrue</returns>
    /// <example>順序を入れ替えた比較も行い、追加順に関係なく除外する</example>
    private static bool Conflicts(RuleType first, RuleType second) => first switch
    {
        RuleType.NightDuty or RuleType.NightVariety => second is RuleType.NightBan or RuleType.NoRod or RuleType.NetsOnly,
        RuleType.NetsOnly => second is RuleType.NoRod or RuleType.NoHelpers or RuleType.Treasure,
        RuleType.NoRod => second is RuleType.Treasure or RuleType.CatchExactCount or RuleType.MustCatchFish,
        // 通常の竿で獲得する匹数が2の倍数になり、追加装備なしでは3匹ちょうどにできない
        RuleType.NoHelpers => second == RuleType.CatchExactCount,
        RuleType.HalfNight => second is RuleType.EndlessNight or RuleType.BloodMoon,
        _ => false
    };

    /// <summary>候補の1件を週末まで有効にし、当日の選択を確定する</summary>
    /// <param name="id">表示中の候補ID</param>
    /// <returns>当日の有効な選択ならtrue</returns>
    /// <example>朝の選択ボタンで決定したときに呼ぶ</example>
    public bool Select(string id)
    {
        if (!CanSelect || !_state.candidates.Contains(id)) return false;
        var rule = Find(id);
        if (rule == null || !CanOffer(rule)) return false;

        _state.selectedId = id;
        _state.activeIds.Add(id);
        AddActiveRule(rule);
        if (rule.ruleType == RuleType.Market) RollMarket();
        RefreshFishAvailability();
        SelectionConfirmed?.Invoke();
        return true;
    }

    /// <summary>有効な掟を選択順と種類の両方で参照できるようにする</summary>
    /// <param name="rule">確定済みの掟</param>
    /// <example>選択の確定時と保存の復元時に呼ぶ</example>
    private void AddActiveRule(RuleData rule)
    {
        _activeRules.Add(rule);
        _activeByType.Add(rule.ruleType, rule);
    }

    /// <summary>有効な種類から対応する掟を取得する</summary>
    /// <param name="type">釣りや取引の処理が必要とする種類</param>
    /// <returns>有効な掟、未選択ならnull</returns>
    /// <example>GetActiveRule(RuleType.RedBait)で餌の出現確率を取得する</example>
    public RuleData GetActiveRule(RuleType type) => _activeByType.GetValueOrDefault(type);

    /// <summary>確定した釣果を、その魚を条件とする掟に加算する</summary>
    /// <param name="fishId">獲得済みの魚ID</param>
    /// <example>GameProgressの釣果通知から呼ぶ</example>
    private void RecordFishCaught(int fishId)
    {
        RecordCatch(fishId, 1);
        if (GetActiveRule(RuleType.MustCatchFish)?.targetFish?.ItemId != fishId) return;
        _state.fishCount++;
        _dirty = true;
    }

    /// <summary>成功した売却だけを売却禁止の判定へ渡す</summary>
    /// <param name="fishId">売却した魚ID</param>
    /// <example>交換所の保存成功後に呼ぶ</example>
    public void RecordFishSold(int fishId)
    {
        if (GetActiveRule(RuleType.DontSellFish)?.targetFish?.ItemId == fishId)
            Violate(WeeklyRuleEffect.BlockSale, fishId, ref _state.violated);
    }

    /// <summary>週内のミニゲーム失敗回数を数える</summary>
    /// <param name="failed">結果がMissならtrue</param>
    /// <example>結果確定時に一度だけ呼ぶ</example>
    public void RecordMiniGame(bool failed)
    {
        if (!Is(RuleType.HardMinigame) || !failed || _state.misses >= MiniGameMissLimit) return;
        _dirty = true;
        if (++_state.misses >= MiniGameMissLimit)
            ScheduleEffect(WeeklyRuleEffect.GrassShop, GrassItemId, Day.morning + 1);
    }

    /// <summary>週末に指定魚の未達を判定する</summary>
    /// <example>ノルマの期限判定時に呼ぶ</example>
    public void EndWeek()
    {
        var fish = GetActiveRule(RuleType.MustCatchFish)?.targetFish;
        if (fish != null && _state.fishCount == 0)
            Violate(WeeklyRuleEffect.OnlyFish, fish.ItemId, ref _state.missedRequiredFish);
    }

    /// <summary>違反を一度だけ記録し、次の朝から一日だけ効果を予約する</summary>
    /// <param name="kind">適用する効果</param>
    /// <param name="itemId">対象の魚のID</param>
    /// <param name="violated">この条件の違反を記録済みかどうか</param>
    /// <example>週内で一度だけ発生する違反に使う</example>
    private void Violate(WeeklyRuleEffect kind, int itemId, ref bool violated)
    {
        if (violated) return;
        violated = true;
        _dirty = true;
        ScheduleEffect(kind, itemId, MorningId + 1);
    }

    /// <summary>朝7時を起点とする一日分の効果を追加する</summary>
    /// <param name="kind">適用する効果</param><param name="itemId">対象IDまたは効果の値</param>
    /// <param name="start">効果が始まる朝の通算日</param>
    /// <example>前日の精算ではDay.morning + 1を渡す</example>
    private void ScheduleEffect(WeeklyRuleEffect kind, int itemId, int start)
    {
        _state.effects.Add(new WeeklyRuleEffectData
        {
            kind = kind, itemId = itemId, startMorning = start, endMorning = start + 1
        });
    }

    private int MorningId => (int)Math.Floor((_progress.GameSeconds.CurrentValue - 25200d) / 86400d);

    /// <summary>現在有効な予約効果の対象IDを返す</summary>
    /// <param name="kind">調べる効果</param>
    /// <returns>対象ID、効果がなければnull</returns>
    /// <example>釣り場と交換所が操作前に呼ぶ</example>
    public int? ActiveItem(WeeklyRuleEffect kind)
        => ActiveItemAt(kind, _progress.GameSeconds.CurrentValue);

    /// <summary>指定したゲーム時刻に有効な魚種制限を返す</summary>
    /// <param name="kind">調べる効果</param>
    /// <param name="seconds">累積ゲーム秒</param>
    /// <returns>有効な対象ID、なければnull</returns>
    public int? ActiveItemAt(WeeklyRuleEffect kind, float seconds)
    {
        int morning = (int)Math.Floor((seconds - 25200d) / 86400d);
        foreach (var effect in _state.effects)
            if (effect.kind == kind && effect.startMorning <= morning && morning < effect.endMorning)
                return effect.itemId;
        return null;
    }

    /// <summary>翌日の指定魚制限で使う正規の魚を返す</summary>
    /// <returns>指定がなければnull</returns>
    /// <example>釣り場の魚影抽選から参照する</example>
    public _Project.Scripts.Data.Fish.FishDefinition ForcedFish =>
        ActiveItem(WeeklyRuleEffect.OnlyFish) is int id
            ? _items?.FindById(id) as _Project.Scripts.Data.Fish.FishDefinition : null;

    /// <summary>魚の制限が切り替わったときだけ釣り場へ通知する</summary>
    /// <example>時計の更新から呼ぶ</example>
    private void RefreshFishAvailability()
    {
        int mask = ActiveItem(WeeklyRuleEffect.OnlyFish) ?? 0;
        mask = unchecked(mask * 397 ^ (ActiveItem(WeeklyRuleEffect.ExcludeFish) ?? 0));
        mask = unchecked(mask * 397 ^ (NoFish ? 1 : 0) ^ (RedBaitActive ? 2 : 0)
            ^ (NightFish ? 4 : 0) ^ (CanUseRod ? 8 : 0) ^ (IsBloodMoon ? 16 : 0));
        if (_activeEffectMask == mask) return;
        _activeEffectMask = mask;
        FishAvailabilityChanged?.Invoke();
    }

    /// <summary>保存状態を独立したデータとして取り出す</summary>
    /// <returns>候補、進捗、効果を含むコピー</returns>
    /// <example>通常保存と週初め保存から呼ぶ</example>
    public WeeklyRuleSaveData Capture() =>
        JsonUtility.FromJson<WeeklyRuleSaveData>(JsonUtility.ToJson(_state));

    /// <summary>保存された候補、選択、進捗を復元し、旧形式の選択も引き継ぐ</summary>
    /// <param name="data">保存された掟状態、旧形式ではnullの場合がある</param>
    /// <returns>保存値が有効で復元できた場合true</returns>
    /// <example>通常のロードと週初めの再挑戦で呼ぶ</example>
    public bool Restore(WeeklyRuleSaveData data)
        => Restore(data, false);

    /// <summary>復元処理と同じ条件で掟を検証し、現在の進捗や通知には触れない</summary>
    /// <param name="data">検査する掟の保存値</param>
    /// <returns>適用可能ならtrue</returns>
    /// <example>週初めのデータを書き込む前に呼ぶ</example>
    internal bool CanRestore(WeeklyRuleSaveData data) => Restore(data, true);

    /// <summary>保存値を検証し、検査だけの場合は適用前に終了する</summary>
    /// <param name="data">保存された掟</param><param name="validateOnly">検証だけならtrue</param>
    /// <returns>検証または復元の成功</returns>
    /// <example>通常のロードではvalidateOnlyをfalseにする</example>
    private bool Restore(WeeklyRuleSaveData data, bool validateOnly)
    {
        data ??= new WeeklyRuleSaveData();
        if (data.week < 0 || data.fishCount < 0 || data.misses < 0
            || data.candidates == null || data.effects == null) return false;
        var ids = new HashSet<string>();
        foreach (string id in data.candidates)
            if (string.IsNullOrEmpty(id) || !ids.Add(id)) return false;
        if (!string.IsNullOrEmpty(data.selectedId) && !ids.Contains(data.selectedId)) return false;
        foreach (var effect in data.effects)
            if (effect == null || !Enum.IsDefined(typeof(WeeklyRuleEffect), effect.kind)
                || effect.itemId <= 0 || effect.endMorning <= effect.startMorning) return false;

        bool legacy = data.activeIds == null;
        var restored = JsonUtility.FromJson<WeeklyRuleSaveData>(JsonUtility.ToJson(data));
        restored.activeIds = legacy
            ? (string.IsNullOrEmpty(restored.selectedId) ? new() : new() { restored.selectedId })
            : restored.activeIds;
        if (restored.activeIds.Count > 7 || (!string.IsNullOrEmpty(restored.selectedId)
            && !restored.activeIds.Contains(restored.selectedId))) return false;

        var active = new List<RuleData>();
        ids.Clear();
        foreach (string id in restored.activeIds)
        {
            if (string.IsNullOrEmpty(id) || !ids.Add(id)) return false;
            var rule = Find(id);
            if (rule == null) continue;
            if (rule.ruleType == RuleType.TutorialNarrative || active.Exists(other =>
                    other.ruleType == rule.ruleType || Conflicts(other.ruleType, rule.ruleType)
                    || Conflicts(rule.ruleType, other.ruleType))) return false;
            active.Add(rule);
        }

        restored.day ??= new RuleDay { morning = MorningId };
        if (restored.week > 0 && !restored.day.IsValid(restored.firstMorning)) return false;
        if (validateOnly) return true;
        restored.day.held ??= new();

        // 旧形式には日ごとのアジの匹数がないため、復元日の獲得分から数え始める
        if (legacy)
        {
            var oldRule = active.Count > 0 ? active[0] : null;
            if (oldRule?.ruleType != RuleType.MustCatchFish) restored.fishCount = 0;
            if (oldRule?.ruleType != RuleType.DontSellFish) restored.violated = false;
            restored.missedRequiredFish = oldRule?.ruleType == RuleType.MustCatchFish && data.violated;
            if (oldRule == null || oldRule.ruleType < RuleType.NightDuty)
                restored.day = new RuleDay { morning = MorningId };
        }

        restored.activeIds.RemoveAll(id => Find(id) == null);
        bool removedCandidate = restored.candidates.RemoveAll(id => Find(id) == null) > 0;
        if (Find(restored.selectedId) == null) restored.selectedId = "";

        _state = restored;
        _activeRules.Clear();
        _activeByType.Clear();
        foreach (var rule in active) AddActiveRule(rule);
        if (restored.week > 0 && string.IsNullOrEmpty(restored.selectedId)
            && (removedCandidate || restored.candidates.Exists(id => !CanOffer(Find(id))))
            && (long)Day.morning < (long)_state.firstMorning + 7)
            DrawCandidates();

        _reportedTransformation = false;
        _dirty = false;
        RefreshFishAvailability();
        return true;
    }

    /// <summary>新規開始時に掟と予約効果を消す</summary>
    /// <example>新規ゲームの保存確定後に呼ぶ</example>
    public void Reset()
    {
        _state = new WeeklyRuleSaveData();
        _reportedTransformation = false;
        _activeRules.Clear();
        _activeByType.Clear();
        _dirty = false;
        RefreshFishAvailability();
    }

    /// <summary>選択待ちの間だけ入力と時計を確保して画面を表示する</summary>
    /// <example>Rootのフレーム更新から呼ぶ</example>
    public void Tick()
    {
        // 同期通知が全て終わってから進捗を保存する
        if (_dirty)
        {
            _dirty = false;
            ProgressChanged?.Invoke();
        }
        if (Transformed && !_reportedTransformation && !_menus.IsOpen && Transformation != null)
        {
            // タイトルでセーブを読んだ時はゲームシーンに入るまで敗北画面を保留する
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (active == "CampStage" || active == "FishingStage")
            {
                _reportedTransformation = true;
                Transformation.Invoke();
            }
        }
        if (!CanSelect) return;
        // Rootはタイトルでも保存を読むため、探索シーンに入るまで選択を開かない
        string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (scene != "CampStage" && scene != "FishingStage") return;
        if (_view == null)
        {
            var go = new GameObject("WeeklyRuleSelection");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _view = go.AddComponent<WeeklyRuleSelectionView>();
            _view.Configure(this, _menus, _clock, _font);
        }
        _view.TryShow();
    }

    /// <summary>購読と選択画面を解放する</summary>
    /// <example>Root破棄時に呼ぶ</example>
    public void Dispose()
    {
        if (_progress.Rules == this) _progress.Rules = null;
        _fishSubscription.Dispose();
        _timeSubscription.Dispose();
        if (_view != null) UnityEngine.Object.Destroy(_view.gameObject);
    }

}

public enum WeeklyRuleEffect
{
    OnlyFish, ExcludeFish, BlockSale, GrassShop,
    NightEmbargo, CheapDayFish, HalfPrice, ExpensiveUpgrades, EmptyDay, RodBan,
    EasyFishing, HardFishing, LongNight, SkipNight, HelperLoss, HalfPriceFish
}

[Serializable]
public sealed class WeeklyRuleEffectData
{
    public WeeklyRuleEffect kind;
    public int itemId;
    public int startMorning;
    public int endMorning;
}

[Serializable]
public sealed class WeeklyRuleSaveData
{
    public int firstMorning;
    public RuleDay day = new();
    public int week;
    public List<string> candidates = new();
    public string selectedId = "";
    public List<string> activeIds;
    public int fishCount;
    public int misses;
    public bool violated;
    public bool missedRequiredFish;
    public List<WeeklyRuleEffectData> effects = new();
}


