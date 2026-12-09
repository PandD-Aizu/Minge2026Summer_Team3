using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SaveSettings;
using UnityEngine;

/// <summary>実セーブを使わずWindowsのファイル置き換え失敗と元データの保持を調べる</summary>
public static class ProbeSaveReplacement
{
    /// <summary>短時間の読み取りロックと連続した置き換えを一時ファイルで比較する</summary>
    /// <returns>OSエラー番号とファイルの保持状態</returns>
    /// <example>Edit Modeのrun_scriptからProbeSaveReplacement.Runを実行する</example>
    public static string Run()
    {
        string directory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Artifacts", "SaveReplacement", "Probe");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        string temporary = path + ".tmp";
        var results = new List<string>();
        try
        {
            File.WriteAllText(path, "old");
            File.WriteAllText(temporary, "new");
            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { File.Replace(temporary, path, null); results.Add("LOCK: unexpectedly replaced"); }
                catch (IOException exception)
                {
                    results.Add($"LOCK: HResult=0x{exception.HResult:X8}, code={exception.HResult & 0xffff}, old={File.ReadAllText(path)}, tmpExists={File.Exists(temporary)}");
                }
            }

            // 外部の読み取りが短時間で終わる状況を再現する
            var save = new SaveService(path);
            Require(save.WriteSaveData(new GameData { hasEconomy = true, balance = 100 }), "初期データを保存できない");
            var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = Task.Run(() => { Thread.Sleep(20); locked.Dispose(); });
            bool success;
            try { success = save.MarkDialogueShown("probe-dialogue"); }
            finally { release.GetAwaiter().GetResult(); locked.Dispose(); }
            results.Add($"HISTORY: saved={success}, history={save.HasShownDialogue("probe-dialogue")}, balance={save.LoadSaveData()?.balance}, tmpExists={File.Exists(temporary)}");

            int failures = 0;
            for (int i = 0; i < 200; i++)
            {
                File.WriteAllText(temporary, "new-" + i);
                try { File.Replace(temporary, path, null); }
                catch (IOException exception)
                {
                    failures++;
                    if (failures == 1) results.Add($"BURST: HResult=0x{exception.HResult:X8}, code={exception.HResult & 0xffff}");
                }
            }
            results.Add("BURST: failures=" + failures + "/200");
            string report = string.Join("\n", results);
            File.WriteAllText(Path.Combine(directory, "Probe.txt"), report);
            return report;
        }
        finally
        {
            File.Delete(temporary);
            File.Delete(path);
        }
    }

    /// <summary>試験を進められない状態を通知する</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
