using _Project.Scripts.Core;
using _Project.Scripts.Data.Fish;
using UnityEngine;

/// <summary>釣り場・自動回収・取引画面から同じ条件で効果を参照する</summary>
public sealed partial class WeeklyRuleService
{
    public const int RedFishId = 1999;
    public FishDefinition RedFish => _items?.FindById(RedFishId) as FishDefinition;
    public bool NightSkipped => ActiveItem(WeeklyRuleEffect.SkipNight).HasValue;
    public float NightDurationMultiplier => NightSkipped ? 0 : ActiveItem(WeeklyRuleEffect.LongNight).HasValue ? 2 : 1;
    public bool CanUseRod => !Is(RuleType.NetsOnly) && !ActiveItem(WeeklyRuleEffect.RodBan).HasValue;
    public bool NoFish => NoFishAt(Seconds);
    public bool NightFish => NightFishAt(Seconds);
    public bool IsBloodMoon => BloodMoonAt(Seconds);
    public float SpawnMultiplier => 1 + NightDepth(Seconds);
    public float RarityMultiplier => RarityMultiplierAt(Seconds);
    public int PassiveMultiplier => PassiveMultiplierAt(Seconds);
    public int RodMultiplier => Is(RuleType.NoHelpers) || IsBloodMoon ? Mathf.Max(1, Mathf.RoundToInt(Selected.rewardMultiplier)) : 1;
    public float PlayerSpeedMultiplier => Is(RuleType.Feast) && Seconds < Day.speedUntil ? 1.25f : 1f;
    public float EnemySpeedMultiplier => IsBloodMoon ? 1.75f : Is(RuleType.FastEnemy) ? 1.25f : 1 + NightDepth(Seconds) * 0.5f;

    public float DifficultyMultiplier
    {
        get
        {
            if (ActiveItem(WeeklyRuleEffect.HardFishing).HasValue) return 1.75f;
            if (ActiveItem(WeeklyRuleEffect.EasyFishing).HasValue) return 0.7f;
            if (Is(RuleType.Feast) && Seconds < Day.easyUntil) return 0.7f;
            return Is(RuleType.ShortSight) ? Selected.rewardMultiplier : 1;
        }
    }

    /// <summary>19時から翌4時までを夜として扱う</summary>
    /// <param name="seconds">累積ゲーム秒</param><returns>夜の時間帯ならtrue</returns>
    /// <example>睡眠中に網が動いた時刻を渡す</example>
    private static bool NightAt(float seconds) => GameProgress.GetTimeOfDay((int)(seconds % 86400 / 3600)) == TimeOfDay.Night;

    /// <summary>週初めの朝から数えた七夜目かを調べる</summary>
    /// <param name="seconds">累積ゲーム秒</param><returns>赤い月が出ている間だけtrue</returns>
    /// <example>夜中の0時に日数が変わっても継続する</example>
    private bool BloodMoonAt(float seconds) => Is(RuleType.BloodMoon) && NightAt(seconds)
        && Mathf.FloorToInt((seconds - 25200) / 86400) == _state.firstMorning + 6;

    /// <summary>夜更けの海の強化率を算出する</summary>
    /// <param name="seconds">累積ゲーム秒</param><returns>19時に0、翌4時直前にほぼ1</returns>
    /// <example>スポーンと敵の強化に共通で使う</example>
    private float NightDepth(float seconds) => Is(RuleType.DeepNight) && NightAt(seconds)
        ? (seconds + 18000) % 86400 / 32400 * (Selected.rewardMultiplier - 1) : 0;

    /// <summary>出現の禁止期間を調べる</summary>
    /// <param name="seconds">判定時刻</param><returns>魚を出現させない時間ならtrue</returns>
    /// <example>時刻を進めて網を処理するときに渡す</example>
    public bool NoFishAt(float seconds) => NightAt(seconds)
        ? ActiveItemAt(WeeklyRuleEffect.SkipNight, seconds).HasValue
        : seconds % 86400 >= 25200 && ActiveItemAt(WeeklyRuleEffect.EmptyDay, seconds).HasValue;

    /// <summary>昼間の極夜を含めて夜魚の出現を判定する</summary>
    /// <param name="seconds">判定時刻</param><returns>夜魚を抽選できる場合true</returns>
    /// <example>自動網の抽選時刻を渡す</example>
    public bool NightFishAt(float seconds) => NightAt(seconds) || Is(RuleType.EndlessNight);

    /// <summary>レア度補正を求める</summary>
    /// <param name="seconds">判定時刻</param><returns>通常は1</returns>
    /// <example>魚の抽選時に使用する</example>
    public float RarityMultiplierAt(float seconds) => BloodMoonAt(seconds) ? Selected.rewardMultiplier : 1 + NightDepth(seconds);

    /// <summary>竿以外の収集倍率を求める</summary>
    /// <param name="seconds">判定時刻</param><returns>通常は1</returns>
    /// <example>集魚灯に魚が入る時刻を渡す</example>
    public int PassiveMultiplierAt(float seconds) => Is(RuleType.NoRod) || Is(RuleType.NetsOnly) || BloodMoonAt(seconds)
        ? Mathf.Max(1, Mathf.RoundToInt(Selected.rewardMultiplier)) : 1;

    /// <summary>網または分身の損失を獲得時に抽選する</summary>
    /// <param name="seconds">判定時刻</param><returns>今回の釣果を失う場合true</returns>
    /// <example>睡眠中の網の各抽選から呼ぶ</example>
    public bool RollPassiveLossAt(float seconds) => ActiveItemAt(WeeklyRuleEffect.HelperLoss, seconds) is int percent
        && Random.Range(0, 100) < percent;

    /// <summary>現在時刻の補助釣果の損失を抽選する</summary>
    /// <returns>失う場合true</returns><example>分身の釣果確定時に呼ぶ</example>
    public bool RollPassiveLoss() => RollPassiveLossAt(Seconds);

    /// <summary>竿の獲得一回につき一度だけ追加の現金を抽選する</summary>
    /// <returns>当選した場合true</returns><example>竿の釣果と同時に保存する</example>
    public bool RollMoney() => Is(RuleType.Treasure) && Random.value < Selected.chance;

    /// <summary>魚種ごとに売却禁止を確認する</summary>
    /// <param name="fish">売却する魚</param><returns>夜魚の禁売中ならtrue</returns>
    /// <example>交換所で一括売却の前にチェックする</example>
    public bool SaleBlocked(FishDefinition fish) => fish != null && fish.IsAbnormal && ActiveItem(WeeklyRuleEffect.NightEmbargo).HasValue;

    /// <summary>基準額へ掟の補正を一度だけ適用する</summary>
    /// <param name="fish">売る魚</param><returns>一匹の売却額</returns>
    /// <example>価格表示と取引確定の両方から呼ぶ</example>
    public int SalePrice(FishDefinition fish)
    {
        if (fish == null) return 0;
        float rate = 1;
        if (ActiveItem(WeeklyRuleEffect.HalfPrice).HasValue
            || (!fish.IsAbnormal && ActiveItem(WeeklyRuleEffect.CheapDayFish).HasValue)) rate = 0.5f;
        else if (Is(RuleType.Market)) rate = Day.marketPercent / 100f;
        else if (Is(RuleType.CatchLimit) || Is(RuleType.FastEnemy) || Is(RuleType.Treasure)
            || (fish.IsAbnormal && (Is(RuleType.NightDuty) || Is(RuleType.NightBan) || Is(RuleType.SeekEnemy))))
            rate = Selected.rewardMultiplier;
        return Mathf.Max(1, Mathf.RoundToInt(fish.SellPrice * rate));
    }

    /// <summary>所持金制限による強化料金を計算する</summary>
    /// <param name="baseCost">元の費用</param><returns>割引または割増後の額</returns>
    /// <example>強化メニューの見積りで使う</example>
    public int UpgradeCost(int baseCost)
    {
        if (ActiveItem(WeeklyRuleEffect.ExpensiveUpgrades).HasValue) return (int)System.Math.Min(int.MaxValue, baseCost * 2L);
        return Is(RuleType.PurseLimit) && baseCost > 0 ? Mathf.Max(1, Mathf.RoundToInt(baseCost * Selected.rewardMultiplier)) : baseCost;
    }

    public string ProgressText
    {
        get
        {
            string progress = Selected?.ruleType switch
            {
                RuleType.NightDuty or RuleType.NightBan => Day.castAtNight ? "夜の投竿あり" : "夜の投竿なし",
                RuleType.CatchLimit => $"今日の釣果　{Day.fishCount} / {Selected.requireCount}匹",
                RuleType.PurseLimit => $"所持金　{_inventory?.Balance} / {Selected.requireCount}",
                RuleType.SeekEnemy => Day.detected ? "発見済み" : "未発見",
                RuleType.RedBait => Day.usedBait ? "使用済み" : "未使用",
                RuleType.NoRod => Day.usedRod ? "竿で獲得済み" : "竿の釣果なし",
                RuleType.NightVariety => $"今夜の種類　{GameCount} / {Selected.requireCount}",
                RuleType.HalfNight => $"活動時間　{(int)Day.activeSeconds / 60} / {Selected.requireCount / 60}分",
                RuleType.NoHelpers => Day.usedHelpers ? "補助を使用済み" : "補助は未使用",
                RuleType.Market => $"本日の相場　{Day.marketPercent}％",
                RuleType.Feast => $"危険度　{HungerRisk} / 100",
                RuleType.BloodMoon => IsBloodMoon ? "赤い月が昇っている" : $"今週の{MorningId - _state.firstMorning + 1}日目",
                _ => ""
            };

            string result = progress.Length == 0 ? "" : "\n" + progress;
            foreach (var e in _state.effects)
            {
                if (MorningId < e.startMorning || MorningId >= e.endMorning) continue;
                string label = e.kind switch
                {
                    WeeklyRuleEffect.NightEmbargo => "夜魚の売却不可",
                    WeeklyRuleEffect.CheapDayFish => "昼魚が半額",
                    WeeklyRuleEffect.HalfPrice => "魚が半額",
                    WeeklyRuleEffect.ExpensiveUpgrades => "強化費用2倍",
                    WeeklyRuleEffect.EmptyDay => "昼の魚なし",
                    WeeklyRuleEffect.RodBan => "竿の使用不可",
                    WeeklyRuleEffect.EasyFishing => "釣りが簡単",
                    WeeklyRuleEffect.HardFishing => "釣りが高難度",
                    WeeklyRuleEffect.LongNight => "夜の長さ2倍",
                    WeeklyRuleEffect.SkipNight => "夜なし",
                    WeeklyRuleEffect.HelperLoss => "補助釣果の損失あり",
                    _ => ""
                };
                if (label.Length > 0) result += "\n翌朝7時まで　" + label;
            }
            return result;
        }
    }
}
