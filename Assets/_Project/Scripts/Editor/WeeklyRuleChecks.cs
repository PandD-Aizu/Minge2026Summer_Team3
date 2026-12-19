using System;
using Controller;
using Input;
using _Project.Scripts.Core;
using UnityEditor;
using UnityEngine;

/// <summary>週の掟の抽選、違反、翌日効果、保存復元を検査する</summary>
public static class WeeklyRuleChecks
{
    /// <summary>実アセットを使い、各掟の判定を一時的な進行状態で確認する</summary>
    /// <example>Unity EditorのメニューまたはCLIから呼ぶ</example>
    [MenuItem("Tools/Checks/Weekly Rules")]
    public static void Run()
    {
        var rules = new[]
        {
            Load("Rule_CatchExactCount"), Load("Rule_DontSellFish"),
            Load("Rule_MustCatchFish"), Load("Rule_HardMinigame")
        };
        foreach (var rule in rules)
        {
            var catalog = new[] { rule, rules[(Array.IndexOf(rules, rule) + 1) % 4],
                rules[(Array.IndexOf(rules, rule) + 2) % 4] };
            using var progress = new GameProgress();
            using var menus = new MenuInputService();
            using var service = new WeeklyRuleService(catalog, progress, menus, new ClockController(), null);
            service.BeginWeek(1);
            Check(service.Candidates.Count == 3, "候補が3件ない");
            Check(service.Select(rule.RuleId) && !service.Select(rule.RuleId), "選択が重複する");

            WeeklyRuleEffect expected;
            switch (rule.ruleType)
            {
                case RuleType.CatchExactCount:
                    for (int i = 0; i <= rule.requireCount; i++) progress.RecordFishCaught(rule.targetFish.ItemId);
                    expected = WeeklyRuleEffect.ExcludeFish;
                    break;
                case RuleType.DontSellFish:
                    service.RecordFishSold(rule.targetFish.ItemId);
                    service.RecordFishSold(rule.targetFish.ItemId);
                    expected = WeeklyRuleEffect.BlockSale;
                    break;
                case RuleType.MustCatchFish:
                    service.EndWeek();
                    expected = WeeklyRuleEffect.OnlyFish;
                    break;
                default:
                    for (int i = 0; i < WeeklyRuleService.MiniGameMissLimit; i++) service.RecordMiniGame(true);
                    expected = WeeklyRuleEffect.GrassShop;
                    break;
            }

            var saved = service.Capture();
            Check(saved.violated && saved.effects.Count == 1, "違反効果が一度だけ記録されない");
            Check(service.ActiveItem(expected) == null, "翌日より前に効果が出た");
            Check(service.Restore(saved) && service.Capture().selectedId == rule.RuleId, "選択状態を復元できない");
            var removed = service.Capture();
            int index = removed.candidates.IndexOf(removed.selectedId);
            removed.candidates[index] = "removed-rule";
            removed.selectedId = "removed-rule";
            Check(service.Restore(removed) && service.NeedsSelection
                && service.Capture().effects.Count == 1, "削除された掟から安全に復元できない");
            Check(service.Restore(saved), "元の保存へ戻せない");
            progress.AdvanceGameTimeSeconds(86400);
            Check(service.ActiveItem(expected) != null, "翌日の効果がない");
            progress.AdvanceGameTimeSeconds(86400);
            Check(service.ActiveItem(expected) == null, "翌々朝に効果が残る");
            service.BeginWeek(2);
            Check(service.NeedsSelection && service.Capture().fishCount == 0, "次週へ進めない");
            service.Reset();
            Check(!service.NeedsSelection && service.Capture().effects.Count == 0, "新規開始に効果が残る");
        }
        Debug.Log("WeeklyRuleChecks PASS");
    }

    /// <summary>指定名の掟を取得し、参照切れを検出する</summary>
    /// <param name="name">アセット名</param>
    /// <returns>登録された掟</returns>
    /// <example>Load("Rule_MustCatchFish")</example>
    private static RuleData Load(string name)
    {
        var rule = AssetDatabase.LoadAssetAtPath<RuleData>("Assets/_Project/Scripts/Rule/" + name + ".asset");
        Check(rule != null && !string.IsNullOrEmpty(rule.RuleId), "掟の参照またはIDがない");
        return rule;
    }

    /// <summary>条件が満たされなければ検査を失敗させる</summary>
    /// <param name="condition">検査条件</param><param name="message">失敗理由</param>
    /// <example>保存状態の一致を検査する</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}


