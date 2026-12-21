using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Data.Enum;
using UnityEngine;

/// <summary>朝7時から翌朝7時までの進捗を保存する</summary>
[Serializable]
public sealed class RuleDay
{
    public int morning;
    public int fishCount;
    public int exactFishCount;
    public bool castAtNight;
    public bool detected;
    public bool usedBait;
    public bool usedRod;
    public bool usedHelpers;
    public int gameMask;
    public double activeSeconds;
    public int marketPercent = 100;
    public int risk;
    public float speedUntil;
    public float easyUntil;
    public List<SaveSettings.OwnedItemData> held = new();

    /// <summary>不正な日付の繰り返し精算や壊れた没収データの適用を防ぐ</summary>
    /// <param name="firstMorning">この掟を選んだ週の開始日</param>
    /// <returns>日次状態を復元できる場合true</returns>
    /// <example>週の掟のセーブを読み込む前に検証する</example>
    public bool IsValid(int firstMorning)
    {
        if (firstMorning < -1 || morning < firstMorning || morning > firstMorning + 7L
            || fishCount < 0 || exactFishCount < 0 || risk < 0 || risk > 100 || marketPercent < 50 || marketPercent > 150
            || !(activeSeconds >= 0 && activeSeconds <= 32400)
            || !float.IsFinite(speedUntil) || !float.IsFinite(easyUntil)) return false;

        if (held == null || held.Count == 0) return true;
        var ids = new HashSet<int>();
        foreach (var item in held)
            if (item == null || item.itemId <= 0 || item.count <= 0 || !ids.Add(item.itemId)) return false;
        return !detected;
    }
}

public sealed partial class WeeklyRuleService
{
    private RuleDay Day => _state.day;
    private float Seconds => _progress.GameSeconds.CurrentValue;
    private bool AtNight => _progress.CurrentTimeOfDay == TimeOfDay.Night;
    private int GameCount
    {
        get
        {
            int count = 0;
            for (int mask = Day.gameMask; mask != 0; mask &= mask - 1) count++;
            return count;
        }
    }

    /// <summary>選択中の掟を照合する</summary>
    /// <param name="type">判定する種類</param><returns>選択が一致するときtrue</returns>
    /// <example>Is(RuleType.RedBait)</example>
    public bool Is(RuleType type) => GetActiveRule(type) != null;

    /// <summary>新しい日の進捗を用意し、相場は日替わり時に一度だけ決める</summary>
    /// <param name="morning">朝7時を境にした通算日</param>
    /// <example>週の選択直後と日次精算後に呼ぶ</example>
    private void StartDay(int morning)
    {
        _state.day = new RuleDay { morning = morning };
        if (Is(RuleType.Market)) RollMarket();
    }

    /// <summary>その日の取引で使う相場を一度抽選する</summary>
    /// <example>朝の更新時と相場の掟を追加したときに呼ぶ</example>
    private void RollMarket() => Day.marketPercent = UnityEngine.Random.Range(50, 151);

    /// <summary>朝7時に前日の掟を精算し、週内なら朝の候補を更新する</summary>
    /// <example>共有時計の時刻通知から呼ぶ</example>
    private void OnClockChanged()
    {
        // 週の期限を越えても、次週までは前週の7日分だけを精算する
        if (_state.week > 0 && !Transformed)
        {
            int today = (int)Math.Min(MorningId, (long)_state.firstMorning + 7);
            if (Day.morning < today)
            {
                while (Day.morning < today)
                {
                    SettleDay();
                    StartDay(Day.morning + 1);
                }
                _state.selectedId = "";
                if ((long)today < (long)_state.firstMorning + 7) DrawCandidates();
                else _state.candidates.Clear();
                _dirty = true;
            }
        }
        RefreshFishAvailability();
    }

    /// <summary>その日の状態を確定し、翌朝から次の朝までの効果を予約する</summary>
    /// <example>OnClockChangedで日付の更新前に実行する</example>
    private void SettleDay()
    {
        int next = Day.morning + 1;
        float morning = Day.morning * 86400f + 25200f;
        bool skipped = ActiveItemAt(WeeklyRuleEffect.SkipNight, morning).HasValue;
        // 前週の違反で竿を使えない日は、投竿を条件とする掟を免除する
        bool canCast = !skipped && !ActiveItemAt(WeeklyRuleEffect.RodBan, morning).HasValue;
        // それぞれの掟を精算し、同じ日に発生した効果をすべて予約する
        foreach (var rule in _activeRules)
        {
            WeeklyRuleEffect? effect = rule.ruleType switch
            {
                RuleType.CatchExactCount when rule.targetFish != null && Day.exactFishCount != rule.requireCount
                    => WeeklyRuleEffect.HalfPriceFish,
                RuleType.NightDuty when canCast && !Day.castAtNight => WeeklyRuleEffect.NightEmbargo,
                RuleType.NightBan when Day.castAtNight => WeeklyRuleEffect.CheapDayFish,
                RuleType.CatchLimit when Day.fishCount > rule.requireCount => WeeklyRuleEffect.HalfPrice,
                RuleType.PurseLimit when _inventory?.Balance > rule.requireCount => WeeklyRuleEffect.ExpensiveUpgrades,
                RuleType.RedBait when !skipped && !Day.usedBait => WeeklyRuleEffect.EmptyDay,
                RuleType.NoRod when Day.usedRod => WeeklyRuleEffect.RodBan,
                RuleType.NightVariety when canCast => GameCount >= rule.requireCount
                    ? WeeklyRuleEffect.EasyFishing : WeeklyRuleEffect.HardFishing,
                RuleType.HalfNight when !skipped => Day.activeSeconds <= rule.requireCount
                    ? WeeklyRuleEffect.LongNight : WeeklyRuleEffect.SkipNight,
                RuleType.NoHelpers when Day.usedHelpers && rule.chance > 0 => WeeklyRuleEffect.HelperLoss,
                _ => null
            };
            if (!effect.HasValue) continue;

            int itemId = effect.Value switch
            {
                WeeklyRuleEffect.HalfPriceFish => rule.targetFish.ItemId,
                WeeklyRuleEffect.HelperLoss => Mathf.Max(1, Mathf.RoundToInt(rule.chance * 100)),
                _ => 1
            };
            ScheduleEffect(effect.Value, itemId, next);
        }

        // 夜がない日は発見義務を免除し、前日以前の在庫は没収しない
        if (Is(RuleType.SeekEnemy) && !skipped && !Day.detected && Day.held.Count > 0 && _inventory != null)
        {
            var counts = new Dictionary<int, int>();
            foreach (var item in Day.held)
            {
                int amount = Math.Min(item.count, _inventory.GetCount(item.itemId));
                if (amount > 0) counts[item.itemId] = amount;
            }
            if (counts.Count > 0 && !_inventory.TryForfeit(counts, out var error))
                Debug.LogError($"掟の釣果没収に失敗　{error}");
        }

    }

    /// <summary>確定した獲得分だけを当日の匹数または未発見の保留分に加える</summary>
    /// <param name="fishId">獲得した魚のID</param><param name="count">増えた匹数</param>
    /// <example>竿は釣果通知、網は回収時に渡す</example>
    public void RecordCatch(int fishId, int count)
    {
        if (count <= 0 || fishId <= 0) return;
        // 同じ釣果を、対象魚の条件と総数の条件の両方へ反映する
        bool countExact = GetActiveRule(RuleType.CatchExactCount)?.targetFish?.ItemId == fishId;
        bool countTotal = Is(RuleType.CatchLimit);
        bool holdCatch = Is(RuleType.SeekEnemy) && !Day.detected && !NightSkipped;
        if (!countExact && !countTotal && !holdCatch) return;
        if (countExact) Day.exactFishCount += count;
        if (countTotal) Day.fishCount += count;
        if (holdCatch)
        {
            var entry = Day.held.Find(x => x.itemId == fishId);
            if (entry == null) Day.held.Add(new SaveSettings.OwnedItemData { itemId = fishId, count = count });
            else entry.count += count;
        }
        _dirty = true;
    }

    /// <summary>未発見のため売却や消費に使えない当日分を返す</summary>
    /// <param name="fishId">所持品ID</param><returns>保留中の匹数</returns>
    /// <example>売却可能な数を計算するときに引く</example>
    public int HeldCount(int fishId) => Is(RuleType.SeekEnemy) ? Day.held.Find(x => x.itemId == fishId)?.count ?? 0 : 0;

    /// <summary>夜に発見された時点で当日分を解放する</summary>
    /// <example>敵が追跡を開始したときに呼ぶ</example>
    public void RecordDetection()
    {
        if (!Is(RuleType.SeekEnemy) || !AtNight || Day.detected) return;
        Day.detected = true;
        Day.held.Clear();
        _dirty = true;
    }

    /// <summary>釣果にかかわらず夜の投竿を記録する</summary>
    /// <example>竿の操作が受理されたときに呼ぶ</example>
    public void RecordCast()
    {
        if (!AtNight || Day.castAtNight || !(Is(RuleType.NightDuty) || Is(RuleType.NightBan))) return;
        Day.castAtNight = true;
        _dirty = true;
    }

    /// <summary>竿禁止の判定には獲得に成功した釣りだけを使う</summary>
    /// <example>竿の釣果と同じ保存処理で呼ぶ</example>
    public void RecordRodCatch()
    {
        if (!Is(RuleType.NoRod) || Day.usedRod) return;
        Day.usedRod = true;
        _dirty = true;
    }

    /// <summary>補助手段の利用を記録する</summary>
    /// <example>網の回収確定時に呼ぶ</example>
    public void RecordPassiveUse()
    {
        if (!Is(RuleType.NoHelpers) || Day.usedHelpers) return;
        Day.usedHelpers = true;
        _dirty = true;
    }

    /// <summary>夜に完了した種類を成否にかかわらず一度ずつ数える</summary>
    /// <param name="type">実際に遊んだミニゲーム</param>
    /// <example>釣りの結果が出たら呼ぶ</example>
    public void RecordGameType(MiniGameType type)
    {
        if (!AtNight || !Is(RuleType.NightVariety)) return;
        int bit = 1 << (int)type;
        if ((Day.gameMask & bit) != 0) return;
        Day.gameMask |= bit;
        _dirty = true;
    }

    /// <summary>睡眠以外で進んだ夜の時間を次回の保存に含める</summary>
    /// <param name="gameSeconds">夜に自然経過したゲーム秒</param>
    /// <example>GameClockの更新から呼ぶ</example>
    public void RecordNightActivity(float gameSeconds)
    {
        if (gameSeconds > 0 && Is(RuleType.HalfNight)) Day.activeSeconds += gameSeconds;
    }

    public bool CanScatterBait => Is(RuleType.RedBait) && AtNight && !Day.usedBait;
    public bool RedBaitActive => Is(RuleType.RedBait) && AtNight && Day.usedBait;

    /// <summary>その夜だけ専用の魚を解放する</summary>
    /// <returns>餌を使用できた場合true</returns>
    /// <example>素材欄の赤い餌を決定したときに呼ぶ</example>
    public bool TryScatterBait()
    {
        if (!CanScatterBait) return false;
        Day.usedBait = true;
        _dirty = true;
        RefreshFishAvailability();
        return true;
    }

    public int HungerRisk => Day.risk;
    public bool CanEat => Is(RuleType.Feast) && HungerRisk < 100;
    public bool Transformed => Is(RuleType.Feast) && HungerRisk >= 100;

    /// <summary>捕食の確認画面と消費時に同じ危険度を使う</summary>
    /// <param name="abnormal">異形魚ならtrue</param><returns>消費後の危険度</returns>
    /// <example>RiskAfterMeal(fish.IsAbnormal)</example>
    public int RiskAfterMeal(bool abnormal) => Math.Min(100, Day.risk + (abnormal ? 35 : 20));

    /// <summary>一匹分の強化と怪物化の危険度を保存する</summary>
    /// <param name="abnormal">食べたのが異形魚ならtrue</param>
    /// <example>魚を一匹消費した保存処理内で呼ぶ</example>
    public void RecordMeal(bool abnormal)
    {
        if (!CanEat) return;
        Day.risk = RiskAfterMeal(abnormal);
        Day.speedUntil = Seconds + 7200;
        if (abnormal) Day.easyUntil = Seconds + 7200;
        _dirty = true;
    }
}
