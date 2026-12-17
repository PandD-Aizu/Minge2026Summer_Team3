using System;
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

/// <summary>ゲーム種類に依存せず、成績の表示と魚の獲得を行う</summary>
public class MiniGameResultPresenter
{
    private readonly MiniGameResultView _view;
    private readonly Inventory _inventory;
    private readonly FMODSEService _se;
    private readonly IPlayerPosition _player;
    private readonly PlayerInputReader _input;
    private readonly GameProgress _progress;
    private readonly WeeklyRuleService _rules;

    /// <summary>釣果の表示、所持品、効果音に必要な依存関係を受け取る</summary>
    /// <param name="view">結果の表示先</param>
    /// <param name="inventory">魚の追加先</param>
    /// <param name="se">結果音</param>
    /// <param name="player">頭上表示の基準</param>
    /// <param name="input">外部イベントの操作制限</param>
    /// <param name="progress">釣果の記録先</param>
    /// <example>FishingSceneLifetimeScopeから生成する</example>
    public MiniGameResultPresenter(MiniGameResultView view, Inventory inventory, FMODSEService se,
        IPlayerPosition player, PlayerInputReader input, GameProgress progress, WeeklyRuleService rules = null)
    { _view = view; _inventory = inventory; _se = se; _player = player; _input = input; _progress = progress; _rules = rules; }

    /// <summary>成績に応じて魚を一括追加し、演出中断後も獲得の有無を返す</summary>
    /// <param name="result">ゲームの成績</param>
    /// <param name="fish">キャスト時に確定した魚</param>
    /// <param name="cancellation">釣り全体の中断トークン</param>
    /// <param name="retrieve">獲得確定後に実行する引き上げ演出、省略時は従来の結果表示だけを行う</param>
    /// <param name="firstDayCatch">初回昼の案内中なら獲得を1匹に制限する</param>
    /// <returns>所持品へ魚を追加した場合はtrue</returns>
    /// <example>await presenter.PlayResultAsync(result, fish, token)</example>
    public async UniTask<bool> PlayResultAsync(MiniGameResult result, FishDefinition fish, CancellationToken cancellation,
        Func<CancellationToken, UniTask> retrieve = null, bool firstDayCatch = false)
    {
        bool fishAdded = false;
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
                // 保存に成功した匹数だけを進行と掟へ通知する
                if (FishingCatchQuantity.TryAward(_inventory, _progress, fish.ItemId, quantity, out var error))
                    fishAdded = true;
                else Debug.LogWarning("釣果を保存できなかった: " + error);
            }

            // 獲得済みの魚を演出中のキャンセルで失わないよう、このtry内で待機する
            if (retrieve != null) await retrieve(linked.Token);
            await UniTask.Delay(delay, cancellationToken: linked.Token);
            _view.HideResult();
            if (fishAdded && !_input.IsGameplayInputBlocked)
                await _view.ShowFishAsync(fish, _player.PlayerPosition, quantity, linked.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { Debug.LogException(exception); }
        finally { if (_view != null) _view.HideResult(); }
        return fishAdded;
    }
}
