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
    public RuleData Selected { get; private set; }
    public bool NeedsSelection => _state.week > 0 && string.IsNullOrEmpty(_state.selectedId);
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

    /// <summary>本編の新しい週だけ候補を抽選し、前週の翌日効果を残す</summary>
    /// <param name="week">1から始まる本編の週番号</param>
    /// <example>週初めのチェックポイントを作る直前に呼ぶ</example>
    public void BeginWeek(int week)
    {
        if (week < 1 || _state.week == week) return;
        var valid = new List<RuleData>();
        var ids = new HashSet<string>();
        foreach (var rule in _catalog)
        {
            if (rule == null || string.IsNullOrEmpty(rule.RuleId) || !ids.Add(rule.RuleId)
                || rule.ruleType == RuleType.TutorialNarrative) continue;
            valid.Add(rule);
        }

        _state.week = week;
        _state.firstMorning = MorningId;
        _state.day = new RuleDay { morning = MorningId };
        Selected = null;
        _state.selectedId = "";
        _reportedTransformation = false;
        _state.fishCount = 0;
        _state.misses = 0;
        _state.violated = false;
        _state.candidates.Clear();
        while (valid.Count > 0 && _state.candidates.Count < 3)
        {
            int index = UnityEngine.Random.Range(0, valid.Count);
            _state.candidates.Add(valid[index].RuleId);
            valid.RemoveAt(index);
        }
        if (_state.candidates.Count < 3) Debug.LogError("本編の掟を3件以上登録してください");
        RefreshFishAvailability();
    }

    /// <summary>候補の1件だけを確定し、保存を通知する</summary>
    /// <param name="id">表示中の候補ID</param>
    /// <returns>初回の有効な選択ならtrue</returns>
    /// <example>選択ボタンの確定時に呼ぶ</example>
    public bool Select(string id)
    {
        if (!NeedsSelection || Find(id) == null || !_state.candidates.Contains(id)) return false;
        _state.selectedId = id;
        Selected = Find(id);
        StartDay(MorningId);
        RefreshFishAvailability();
        SelectionConfirmed?.Invoke();
        return true;
    }

    /// <summary>確定した釣果を対象魚の判定へ加算する</summary>
    /// <param name="fishId">獲得済みの魚ID</param>
    /// <example>GameProgressの釣果通知から呼ぶ</example>
    private void RecordFishCaught(int fishId)
    {
        RecordCatch(fishId, 1);
        var rule = Selected;
        if (_state.violated || rule == null || rule.targetFish == null || rule.targetFish.ItemId != fishId) return;
        if (rule.ruleType != RuleType.CatchExactCount && rule.ruleType != RuleType.MustCatchFish) return;
        _state.fishCount++;
        _dirty = true;
        if (rule.ruleType == RuleType.CatchExactCount && _state.fishCount > rule.requireCount)
            Violate(WeeklyRuleEffect.ExcludeFish, fishId);
    }

    /// <summary>成功した売却だけを売却禁止の判定へ渡す</summary>
    /// <param name="fishId">売却した魚ID</param>
    /// <example>交換所の保存成功後に呼ぶ</example>
    public void RecordFishSold(int fishId)
    {
        var rule = Selected;
        if (rule?.ruleType == RuleType.DontSellFish && rule.targetFish != null
            && rule.targetFish.ItemId == fishId) Violate(WeeklyRuleEffect.BlockSale, fishId);
    }

    /// <summary>完了したミニゲームの失敗回数を数える</summary>
    /// <param name="failed">結果がMissならtrue</param>
    /// <example>結果確定時に一度だけ呼ぶ</example>
    public void RecordMiniGame(bool failed)
    {
        if (Selected?.ruleType != RuleType.HardMinigame || !failed || _state.violated) return;
        _dirty = true;
        if (++_state.misses >= MiniGameMissLimit) Violate(WeeklyRuleEffect.GrassShop, GrassItemId);
    }

    /// <summary>週末に不足している釣果を判定する</summary>
    /// <example>ノルマの期限判定時に呼ぶ</example>
    public void EndWeek()
    {
        var rule = Selected;
        if (rule == null || rule.targetFish == null) return;
        if (rule.ruleType == RuleType.MustCatchFish && _state.fishCount == 0)
            Violate(WeeklyRuleEffect.OnlyFish, rule.targetFish.ItemId);
        if (rule.ruleType == RuleType.CatchExactCount && _state.fishCount != rule.requireCount)
            Violate(WeeklyRuleEffect.ExcludeFish, rule.targetFish.ItemId);
    }

    /// <summary>違反を一度だけ記録し、次の朝から一日だけ効果を予約する</summary>
    /// <param name="kind">適用する効果</param>
    /// <param name="itemId">対象の魚または草のID</param>
    /// <example>各掟の違反が確定したときに呼ぶ</example>
    private void Violate(WeeklyRuleEffect kind, int itemId)
    {
        if (_state.violated) return;
        _state.violated = true;
        _dirty = true;
        int start = MorningId + 1;
        _state.effects.Add(new WeeklyRuleEffectData { kind = kind, itemId = itemId,
            startMorning = start, endMorning = start + 1 });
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

    /// <summary>旧保存の欠落を許容し、登録済みのIDだけを復元する</summary>
    /// <param name="data">保存された掟状態、旧形式ではnull</param>
    /// <returns>復元できる場合true</returns>
    /// <example>ゲーム状態の復元時に呼ぶ</example>
    public bool Restore(WeeklyRuleSaveData data)
    {
        if (data == null) data = new WeeklyRuleSaveData();
        if (data.week < 0 || data.fishCount < 0 || data.misses < 0
            || data.candidates == null || data.effects == null) return false;
        var ids = new HashSet<string>();
        foreach (string id in data.candidates)
            if (string.IsNullOrEmpty(id) || !ids.Add(id)) return false;
        if (!string.IsNullOrEmpty(data.selectedId) && !ids.Contains(data.selectedId)) return false;
        var selected = Find(data.selectedId);
        if (selected != null && selected.ruleType >= RuleType.NightDuty
            && data.day != null && !data.day.IsValid(data.firstMorning)) return false;
        foreach (var effect in data.effects)
            if (effect == null || !Enum.IsDefined(typeof(WeeklyRuleEffect), effect.kind)
                || effect.itemId <= 0 || effect.endMorning <= effect.startMorning) return false;

        var restored = JsonUtility.FromJson<WeeklyRuleSaveData>(JsonUtility.ToJson(data));
        // 削除済みアセットの候補だけを入れ替え、他の進行と予約効果を維持する
        if (restored.candidates.RemoveAll(id => Find(id) == null) > 0)
        {
            if (!string.IsNullOrEmpty(restored.selectedId) && Find(restored.selectedId) == null)
            {
                restored.selectedId = "";
                restored.fishCount = 0;
                restored.misses = 0;
                restored.violated = false;
            }
            foreach (var rule in _catalog)
            {
                if (restored.candidates.Count >= 3) break;
                if (rule != null && !string.IsNullOrEmpty(rule.RuleId)
                    && rule.ruleType != RuleType.TutorialNarrative && !restored.candidates.Contains(rule.RuleId))
                    restored.candidates.Add(rule.RuleId);
            }
        }
        _state = restored;
        _reportedTransformation = false;
        Selected = Find(_state.selectedId);
        _state.day ??= new RuleDay { morning = MorningId };
        _state.day.held ??= new();
        if (Selected == null) _state.day = new RuleDay { morning = MorningId };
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
        Selected = null;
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
        if (!NeedsSelection || _state.candidates.Count == 0) return;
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
    EasyFishing, HardFishing, LongNight, SkipNight, HelperLoss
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
    public int fishCount;
    public int misses;
    public bool violated;
    public List<WeeklyRuleEffectData> effects = new();
}


