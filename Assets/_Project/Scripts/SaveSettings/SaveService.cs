using System;
using System.IO;
using System.Threading;
using VContainer;
using UnityEngine;

namespace SaveSettings
{
    public class SaveService
    {
        private const string SaveFileName = "GameData.json";
        private const int SaveAttempts = 4;
        private const int SaveRetryMilliseconds = 10;
        private readonly string _savePath;
        public bool Exists => File.Exists(_savePath);

        /// <summary>通常のゲーム用セーブ先を使用する</summary>
        /// <example>VContainerがRoot Scopeで生成する</example>
        [Inject]
        public SaveService() : this(Path.Combine(Application.persistentDataPath, SaveFileName)) { }

        /// <summary>指定したファイルをセーブ先として使用する</summary>
        /// <param name="savePath">検証などに使用する保存ファイルのパス</param>
        /// <example>テストでは一時フォルダー内のファイルを指定する</example>
        public SaveService(string savePath) => _savePath = savePath;

        /// <summary>
        /// セーブデータを保存する
        /// </summary>
        /// <param name="data">保存するデータ</param>
        /// <returns>保存できた場合はtrue</returns>
        public bool WriteSaveData(GameData data)
        {
            if (data is null)
                return false;

            string temporaryPath = null;
            bool keepTemporaryFile = false;
            try
            {
                var saveDirectory = Path.GetDirectoryName(_savePath);
                if (!string.IsNullOrEmpty(saveDirectory))
                {
                    Directory.CreateDirectory(saveDirectory);
                }

                var json = JsonUtility.ToJson(data, true);
                // 保存ごとに分け、自分が書いた作業ファイルだけを片付ける
                temporaryPath = $"{_savePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(temporaryPath, json);
                CommitTemporaryFile(temporaryPath);
                return true;
            }
            catch (Exception ex)
            {
                // Windowsの途中失敗では元ファイルの名前が変わることがあるため、復旧用を消さない
                int errorCode = ex.HResult & 0xffff;
                keepTemporaryFile = ex is IOException && errorCode is 1176 or 1177;
                Debug.LogError($"Failed to save data: {ex.Message}");
                Debug.LogException(ex);
                return false;
            }
            finally
            {
                if (!keepTemporaryFile) DeleteTemporaryFile(temporaryPath);
            }
        }

        /// <summary>元データを先に削除せず、短時間のファイル競合だけ再試行して保存を確定する</summary>
        /// <param name="temporaryPath">同じディレクトリに書き終えた作業ファイル</param>
        /// <example>WriteSaveDataから一度だけ呼ぶ</example>
        private void CommitTemporaryFile(string temporaryPath)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(_savePath)) File.Replace(temporaryPath, _savePath, null);
                    else File.Move(temporaryPath, _savePath);
                    return;
                }
                catch (IOException exception) when (attempt < SaveAttempts - 1 && IsTemporaryReplaceFailure(exception))
                {
                    // 共有違反などで両ファイルが残る場合だけ待つ　合計待機は最大30ms
                    Thread.Sleep(SaveRetryMilliseconds);
                }
            }
        }

        /// <summary>ファイル名が変わらず、短時間の競合で起きる置き換えエラーを判別する</summary>
        /// <param name="exception">保存確定時のIO例外</param>
        /// <returns>共有違反・ロック違反・元ファイルの一時的な削除拒否ならtrue</returns>
        /// <example>CommitTemporaryFileの再試行条件として使う</example>
        private static bool IsTemporaryReplaceFailure(IOException exception)
        {
            int errorCode = exception.HResult & 0xffff;
            return errorCode is 32 or 33 or 1175;
        }

        /// <summary>成功時または通常の保存失敗時に、この保存で使った作業ファイルだけを削除する</summary>
        /// <param name="temporaryPath">作成前ならnull、作成後なら所有する作業ファイルのパス</param>
        /// <example>WriteSaveDataのfinallyから呼ぶ</example>
        private static void DeleteTemporaryFile(string temporaryPath)
        {
            if (temporaryPath == null) return;
            try { File.Delete(temporaryPath); }
            catch (IOException exception) { Debug.LogWarning($"セーブの作業ファイルを削除できない: {exception.Message}"); }
            catch (UnauthorizedAccessException exception) { Debug.LogWarning($"セーブの作業ファイルを削除できない: {exception.Message}"); }
        }

        /// <summary>現在のセーブに会話の表示履歴があるか確認する</summary>
        /// <param name="dialogueId">会話アセット固有の保存ID</param>
        /// <returns>表示済みならtrue、旧形式や未保存ならfalse</returns>
        /// <example>会話開始前にHasShownDialogue(data.SaveId)を呼ぶ</example>
        public bool HasShownDialogue(string dialogueId)
        {
            return !string.IsNullOrEmpty(dialogueId)
                && LoadSaveData()?.shownDialogueIds?.Contains(dialogueId) == true;
        }

        /// <summary>ほかの保存項目を維持して会話の表示履歴を保存する</summary>
        /// <param name="dialogueId">表示が始まった会話の保存ID</param>
        /// <returns>保存済みまたは保存に成功した場合はtrue</returns>
        /// <example>会話の開始成功後にMarkDialogueShown(data.SaveId)を呼ぶ</example>
        public bool MarkDialogueShown(string dialogueId)
        {
            if (string.IsNullOrEmpty(dialogueId)) return false;
            var data = LoadSaveData();

            // 読めない既存ファイルを初期データで上書きしない
            if (data == null && File.Exists(_savePath)) return false;

            // 会話だけの初回保存で、未設定の音量をゼロとして保存しない
            data ??= new GameData { useDefaultAudioSettings = true };
            data.shownDialogueIds ??= new System.Collections.Generic.List<string>();
            if (data.shownDialogueIds.Contains(dialogueId)) return true;
            data.shownDialogueIds.Add(dialogueId);
            return WriteSaveData(data);
        }

        /// <summary>
        /// セーブデータを読み込む
        /// </summary>
        /// <returns>読み込んだセーブデータ</returns>
        public GameData LoadSaveData()
        {
            if (!File.Exists(_savePath))
                return null;

            try
            {
                var json = File.ReadAllText(_savePath);
                return JsonUtility.FromJson<GameData>(json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to load data: {ex.Message}");
                Debug.LogException(ex);
                return null;
            }
        }

        /// <summary>既存の進行を保持したまま音量だけを更新する</summary>
        /// <param name="settings">各音量の現在値</param>
        /// <returns>既存データを読み込めない場合や保存失敗時はfalse</returns>
        /// <example>設定画面とポーズ画面から音量変更時に呼ぶ</example>
        public bool TrySaveAudioSettings(AudioSettingsData settings)
        {
            var data = LoadSaveData();
            if (data == null && Exists) return false;

            data ??= new GameData();
            data.useDefaultAudioSettings = false;
            data.audioSettings = settings;
            return WriteSaveData(data);
        }

        /// <summary>
        /// セーブデータを削除する
        /// </summary>
        public void DeleteSaveData()
        {
            try
            {
                if (File.Exists(_savePath))
                {
                    File.Delete(_savePath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to delete save data: {ex.Message}");
                Debug.LogException(ex);
            }
        }
    }
}
