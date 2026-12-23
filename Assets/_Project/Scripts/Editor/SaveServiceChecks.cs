using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExchangePoint;
using InventoryData;
using SaveSettings;
using UnityEditor;
using UnityEngine;

/// <summary>実セーブを使わず、履歴保存の一時ロックと失敗時のデータ保持を確認する</summary>
public static class SaveServiceChecks
{
    /// <summary>読み取りが20ミリ秒で終わる状況でも会話履歴を保存できるか確認する</summary>
    /// <returns>一時ロックから回復できた場合の結果文字列</returns>
    /// <example>修正前の再現確認ではRunTransientLock()を単独で実行する</example>
    public static string RunTransientLock()
    {
        using var fixture = new Fixture();
        var reader = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(() => { Thread.Sleep(20); reader.Dispose(); });
        bool saved;
        try { saved = fixture.Save.MarkDialogueShown("short-lock"); }
        finally { release.GetAwaiter().GetResult(); reader.Dispose(); }
        Check(saved && new SaveService(fixture.Path).HasShownDialogue("short-lock"),
            "短時間の読み取りで会話履歴の保存に失敗した");
        fixture.CheckContents();
        fixture.CheckTemporaryFiles();
        return "PASS: 20msの読み取りロック解放後に会話履歴を保存し、再読込できる";
    }

    /// <summary>初回・連続保存、履歴保持、一時ロック、永久失敗、売却失敗の原子性を検証する</summary>
    /// <returns>合格した検証範囲の説明</returns>
    /// <example>Tools/Validation/Save Serviceから実行する</example>
    [MenuItem("Tools/Validation/Save Service")]
    public static string Run()
    {
        RunTransientLock();
        using (var fixture = new Fixture())
        {
            Check(fixture.Save.MarkDialogueShown("history"), "会話履歴の追加に失敗した");
            Check(fixture.Save.MarkDialogueShown("history"), "同じ会話の保存に失敗した");
            Check(fixture.Save.LoadSaveData().shownDialogueIds.Count(id => id == "history") == 1, "履歴IDが重複した");
            fixture.CheckContents();

            // 連続書き込みでも一時的な置き換え失敗で最新のデータを落とさない
            for (int i = 0; i < 300; i++)
            {
                var data = fixture.Save.LoadSaveData();
                data.balance = 1000 + i;
                Check(fixture.Save.WriteSaveData(data), "連続保存に失敗した: " + i);
            }
            var loaded = new SaveService(fixture.Path).LoadSaveData();
            Check(loaded.balance == 1299 && loaded.shownDialogueIds.Contains("history"), "連続保存後に金額または履歴を失った");
            Check(Mathf.Approximately(loaded.audioSettings.masterVolume, .4f)
                && loaded.ownedItems[0].count == 2 && loaded.upgradeLevels[0].level == 3, "連続保存で他項目が変わった");
            fixture.CheckTemporaryFiles();
        }

        using (var fixture = new Fixture())
        {
            byte[] before = File.ReadAllBytes(fixture.Path);
            using (var reader = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!fixture.Save.MarkDialogueShown("long-lock"), "解放されないロックを保存成功として扱った");
                Check(before.SequenceEqual(File.ReadAllBytes(fixture.Path)), "保存失敗で元ファイルを変更した");
                Check(!fixture.Save.HasShownDialogue("long-lock"), "保存失敗した会話を表示済みにした");
                fixture.CheckTemporaryFiles();
            }
            Check(fixture.Save.MarkDialogueShown("long-lock"), "ロック解放後も保存できない");
            fixture.CheckContents();
        }

        using (var fixture = new Fixture())
        {
            var inventory = new Inventory(fixture.Save);
            var catalog = AssetDatabase.LoadAssetAtPath<_Project.Scripts.Data.Item.ItemCatalog>("Assets/_Project/SO/Item/ItemCatalog.asset");
            var trade = new ExchangePointService(inventory, catalog);
            var fish = (_Project.Scripts.Data.Fish.FishDefinition)catalog.FindById(1001);
            using (var reader = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!trade.TrySell(fish, 1, out _), "保存できない売却を確定した");
                Check(inventory.Balance == 12345 && inventory.GetCount(1001) == 2, "保存失敗で所持金か魚が変わった");
            }
            Check(trade.TrySell(fish, 1, out _) && inventory.GetCount(1001) == 1,
                "ロック解放後の売却に失敗した");
            fixture.CheckTemporaryFiles();
        }

        using (var fixture = new Fixture())
        {
            // 読み取り専用の既存ファイルは削除したり上書きしたりしない
            byte[] before = File.ReadAllBytes(fixture.Path);
            var attributes = File.GetAttributes(fixture.Path);
            try
            {
                File.SetAttributes(fixture.Path, attributes | FileAttributes.ReadOnly);
                Check(!fixture.Save.MarkDialogueShown("read-only"), "読み取り専用ファイルを上書きした");
                Check(before.SequenceEqual(File.ReadAllBytes(fixture.Path)), "読み取り専用の元データが変わった");
                fixture.CheckTemporaryFiles();
            }
            finally { File.SetAttributes(fixture.Path, attributes); }
        }

        using (var fixture = new Fixture())
        {
            File.WriteAllText(fixture.Path, "broken-json");
            Check(!fixture.Save.MarkDialogueShown("broken"), "壊れた既存セーブを正常と扱った");
            Check(!fixture.Save.TrySaveAudioSettings(new AudioSettingsData()), "破損データを音量だけで上書きした");
            Check(File.ReadAllText(fixture.Path) == "broken-json", "読めないセーブを初期データで上書きした");
            fixture.CheckTemporaryFiles();
        }

        using (var fixture = new Fixture())
        {
            fixture.Save.DeleteSaveData();
            Check(fixture.Save.MarkDialogueShown("first-history") && fixture.Save.LoadSaveData().useDefaultAudioSettings,
                "履歴だけの初回保存で既定音量を失った");
            fixture.CheckTemporaryFiles();
        }
        return "PASS: 初回・300回連続保存、短時間ロックの回復、履歴再読込・重複なし、所持金・魚・強化・音量の保持、継続ロック時の元ファイル保持と売却拒否、解放後再保存、読み取り専用・破損データの保護、一時ファイル清掃";
    }

    /// <summary>成立しなかった保存契約を検証失敗として通知する</summary>
    /// <param name="condition">成立すべき条件</param>
    /// <param name="message">不成立時の説明</param>
    /// <example>Check(saved, "会話履歴を保存できない")</example>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>プレイヤーの保存先とは別の試験ファイルを所有する</summary>
    private sealed class Fixture : IDisposable
    {
        public readonly string Path;
        public readonly SaveService Save;

        /// <summary>所持金・魚・強化・音量・既存履歴を持つ一時セーブを作る</summary>
        /// <example>using var fixture = new Fixture()</example>
        public Fixture()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "Temp", "SaveServiceChecks");
            Directory.CreateDirectory(directory);
            Path = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
            Save = new SaveService(Path);
            var data = new GameData { hasEconomy = true, balance = 12345,
                audioSettings = new AudioSettingsData { masterVolume = .4f } };
            data.ownedItems.Add(new OwnedItemData { itemId = 1001, count = 2 });
            data.upgradeLevels.Add(new UpgradeLevelData { upgradeId = 1, level = 3 });
            data.shownDialogueIds.Add("keep-history");
            Check(Save.WriteSaveData(data), "試験データを作れない");
        }

        /// <summary>会話履歴の追記で他の保存項目が変わっていないことを確認する</summary>
        /// <example>MarkDialogueShownの検証後に呼ぶ</example>
        public void CheckContents()
        {
            var data = Save.LoadSaveData();
            Check(data.balance == 12345 && data.ownedItems[0].itemId == 1001 && data.ownedItems[0].count == 2
                && data.upgradeLevels[0].level == 3 && Mathf.Approximately(data.audioSettings.masterVolume, .4f)
                && data.shownDialogueIds.Contains("keep-history"), "会話履歴の保存で既存データが変わった");
        }

        /// <summary>成功・失敗のいずれでも作業用ファイルが残らないことを確認する</summary>
        /// <example>保存後や失敗後にCheckTemporaryFiles()を呼ぶ</example>
        public void CheckTemporaryFiles()
        {
            Check(!Directory.GetFiles(System.IO.Path.GetDirectoryName(Path), System.IO.Path.GetFileName(Path) + "*.tmp").Any(),
                "保存の一時ファイルが残った");
        }

        /// <summary>この試験で作ったファイルだけを削除する</summary>
        /// <example>usingを抜けるときに実行する</example>
        public void Dispose()
        {
            File.Delete(Path);
            foreach (var temporary in Directory.GetFiles(System.IO.Path.GetDirectoryName(Path), System.IO.Path.GetFileName(Path) + "*.tmp"))
                File.Delete(temporary);
        }
    }
}
