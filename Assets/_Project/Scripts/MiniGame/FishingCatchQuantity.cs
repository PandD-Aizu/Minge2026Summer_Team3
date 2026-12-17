using MiniGame;

/// <summary>釣りの成績と初回昼の制限から獲得匹数を決める</summary>
public static class FishingCatchQuantity
{
    /// <summary>成績に応じた獲得数を返す</summary>
    /// <param name="result">ミニゲームの成績</param>
    /// <param name="firstDayCatch">初回昼の案内中ならtrue</param>
    /// <returns>失敗は0匹、Goodは1匹、Greatは2匹　初回昼は最大1匹</returns>
    /// <example>FromResult(MiniGameResult.Great, false) は2を返す</example>
    public static int FromResult(MiniGameResult result, bool firstDayCatch)
    {
        int count = result switch
        {
            MiniGameResult.Good => 1,
            MiniGameResult.Great => 2,
            _ => 0
        };

        return firstDayCatch ? System.Math.Min(count, 1) : count;
    }

    /// <summary>所持品の保存が成功した後だけ、獲得数を進行へ通知する</summary>
    /// <param name="inventory">共有所持品</param>
    /// <param name="progress">釣果の通知先</param>
    /// <param name="fishId">釣り上げた魚のID</param>
    /// <param name="quantity">獲得匹数</param>
    /// <param name="error">保存できなかった理由</param>
    /// <returns>獲得を確定できた場合はtrue</returns>
    /// <example>TryAward(inventory, progress, fish.ItemId, 2, out error)</example>
    public static bool TryAward(InventoryData.Inventory inventory, _Project.Scripts.Core.GameProgress progress,
        int fishId, int quantity, out string error)
    {
        error = "獲得数が無効";
        if (quantity <= 0 || !inventory.TryChange(fishId, quantity, 0, 0, 0, out error)) return false;

        for (int i = 0; i < quantity; i++) progress.RecordFishCaught(fishId);
        return true;
    }
}
