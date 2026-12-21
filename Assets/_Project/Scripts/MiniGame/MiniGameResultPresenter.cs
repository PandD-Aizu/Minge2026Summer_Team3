using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Scripts.Data.Fish;
using _Project.Scripts.View;
using Cysharp.Threading.Tasks;
using InventoryData;
using _Project.Scripts.Core;
using FMODServices;
using FMODSettings;
using MiniGame;
using UnityEngine;
using Fishing;
using Upgrades;

/// <summary>ゲーム種類に依存せず、成績の表示と魚の獲得を行う</summary>
public class MiniGameResultPresenter
{
    private readonly MiniGameResultView _view;
    private readonly SaveSettings.GameSaveCoordinator _save;
    private readonly FMODSEService _se;
    private readonly IPlayerPosition _player;
    private readonly PlayerInputReader _input;
    private readonly UpgradeService _upgrades;
    private readonly WeeklyRuleService _rules;

    /// <summary>釣果の表示、所持品、効果音に必要な依存関係を受け取る</summary>
    /// <param name="view">結果の表示先</param>
    /// <param name="inventory">魚の追加先</param>
    /// <param name="se">結果音</param>
    /// <param name="player">頭上表示の基準</param>
    /// <param name="input">外部イベントの操作制限</param>
    /// <param name="upgrades">針と分裂竿の購入段階</param>
    /// <param name="save">釣果と発見履歴の保存先</param>
    /// <example>FishingSceneLifetimeScopeから生成する</example>
    public MiniGameResultPresenter(MiniGameResultView view, Inventory inventory, FMODSEService se,
        IPlayerPosition player, PlayerInputReader input, UpgradeService upgrades, SaveSettings.GameSaveCoordinator save, WeeklyRuleService rules = null)
    { _view = view; _save = save; _se = se; _player = player; _input = input; _upgrades = upgrades; _rules = rules; }

    /// <summary>成績と針の段階からメイン魚の匹数を求める</summary>
    /// <param name="result">釣りの成績</param>
    /// <param name="level">針の購入段階</param>
    /// <returns>獲得するメイン魚の匹数</returns>
    /// <example>GetMainCount(MiniGameResult.Great, 1)は5</example>
    public static int GetMainCount(MiniGameResult result, int level)
    {
        level = Mathf.Clamp(level, 0, UpgradeDefinition.MaximumLevel);
        if (result == MiniGameResult.Great) return level == 0 ? 2 : 4 + level;
        if (result == MiniGameResult.Good) return level == 0 ? 1 : 2 + level;
        return 0;
    }

    /// <summary>成績に応じて魚を一括追加し、演出中断後も獲得の有無を返す</summary>
    /// <param name="result">ゲームの成績</param>
    /// <param name="fish">キャスト時に確定した魚</param>
    /// <param name="cancellation">釣り全体の中断トークン</param>
    /// <param name="retrieve">獲得確定後に実行する引き上げ演出、省略時は従来の結果表示だけを行う</param>
    /// <param name="firstDayCatch">初回昼の案内中なら獲得を1匹に制限する</param>
    /// <returns>所持品へ魚を追加した場合はtrue</returns>
    /// <example>await presenter.PlayResultAsync(result, fish, token)</example>
    public async UniTask<bool> PlayResultAsync(MiniGameResult result, FishDefinition fish, CancellationToken cancellation,
        Func<int, IReadOnlyList<FishDefinition>, CancellationToken, UniTask> retrieve = null,
        FishingTargetProvider targets = null, bool firstDayCatch = false)
    {
        bool fishAdded = false;
        var extras = new List<FishDefinition>();
        int mainCount = 0;
        int bonus = 0;
        int multiplier = firstDayCatch ? 1 : _rules?.RodMultiplier ?? 1;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _view.GetCancellationTokenOnDestroy());
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (_input.IsGameplayInputBlocked) return false;
            _rules?.RecordMiniGame(result == MiniGameResult.Miss);
            int delay;
            switch (result)
            {
                case MiniGameResult.Great:
                    _view.GreatResult();
                    _se.PlayOneShot(FMODEventPath.SE_FISSHING_GREAT.Reference);
                    delay = 500;
                    break;
                case MiniGameResult.Good:
                    _view.GoodResult();
                    _se.PlayOneShot(FMODEventPath.SE_FISSHING_OK.Reference);
                    delay = 1000;
                    break;
                default:
                    _view.MissResult();
                    _se.PlayOneShot(FMODEventPath.SE_FISSHING_MISS.Reference);
                    delay = 1500;
                    break;
            }

            // 演出の前に獲得を確定し、演出の中断によって二重追加や進行の不一致を起こさない
            int quantity = FishingCatchQuantity.FromResult(result, firstDayCatch);
            if (quantity > 0 && fish != null)
            {
                // 初回昼は案内どおり1匹に制限し、追加魚も出さない
                mainCount = firstDayCatch ? quantity : GetMainCount(result, _upgrades.MultiHookLevel) * multiplier;
                if (mainCount > 0)
                {
                    if (!firstDayCatch && targets != null) extras = targets.SelectExtras(fish, _upgrades.SplitRodLevel);
                    var items = new Dictionary<int, int> { [fish.ItemId] = mainCount };
                    foreach (var extra in extras) items.Add(extra.ItemId, multiplier);
                    if (_save.TrySaveRodCatch(items, fish.ItemId, extras.ConvertAll(extra => extra.ItemId), out bonus))
                    {
                        // 保存と進行通知は共通の保存処理で確定済み
                        fishAdded = true;
                    }
                    else
                    {
                        mainCount = 0;
                        extras.Clear();
                        Debug.LogWarning("釣果を保存できなかった");
                    }
                }
            }

            // 獲得済みの魚を演出中のキャンセルで失わないよう、このtry内で待機する
            if (retrieve != null) await retrieve(mainCount, extras, linked.Token);
            await UniTask.Delay(delay, cancellationToken: linked.Token);
            _view.HideResult();
            if (fishAdded && !_input.IsGameplayInputBlocked)
                await _view.ShowFishAsync(fish, _player.PlayerPosition, linked.Token, mainCount, extras, multiplier, bonus);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { Debug.LogException(exception); }
        finally { if (_view != null) _view.HideResult(); }
        return fishAdded;
    }
}
