using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>保存処理と、それを使う会話・取引・強化・再挑戦の回帰をまとめて実行する</summary>
public static class CheckSaveService
{
    /// <summary>一時保存先だけを使う既存検証と新しい保存テストを実行して結果を保存する</summary>
    /// <returns>合格した検証と実行時間</returns>
    /// <example>Edit Modeのrun_scriptからCheckSaveService.Runを呼ぶ</example>
    public static async Task<string> Run()
    {
        string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Artifacts", "SaveReplacement");
        Directory.CreateDirectory(directory);
        var report = new List<string>();
        var timer = Stopwatch.StartNew();
        try
        {
            report.Add(SaveServiceChecks.Run());
            DialogueValidation.Run();
            report.Add("PASS: DialogueValidation 会話履歴と表示済み会話のスキップ");
            EconomyChecks.Run();
            report.Add("PASS: EconomyChecks 売買・交換・保存失敗時の状態保持");
            UpgradeChecks.Run();
            report.Add("PASS: UpgradeChecks 強化・消耗品・保存データ保持");
            report.Add(TutorialRetryChecks.Run());
            report.Add(await TutorialRetryChecks.RunAsync());
            report.Add("ElapsedMilliseconds=" + timer.ElapsedMilliseconds);
            report.Add("継続ロック・読み取り専用・破損JSONの試験では失敗ログを意図的に発生させる　実セーブは未使用");
            string result = string.Join("\n", report);
            File.WriteAllText(Path.Combine(directory, "UnitValidation.txt"), result);
            return result;
        }
        catch (Exception exception)
        {
            report.Add("FAIL: " + exception);
            File.WriteAllText(Path.Combine(directory, "UnitValidation.txt"), string.Join("\n", report));
            throw;
        }
    }
}
