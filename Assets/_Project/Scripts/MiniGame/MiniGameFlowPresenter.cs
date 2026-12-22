using System.Threading;
using _Project.Scripts.Data.Fish;
using Cysharp.Threading.Tasks;

namespace MiniGame
{
    /// <summary>個別ゲームの抽選と実行を担当し、釣り道具や入力モードには依存しない</summary>
    public sealed class MiniGameFlowPresenter
    {
        private readonly MiniGameRegistry _registry;
        private readonly MiniGameSelector _selector;
        private readonly WeeklyRuleService _rules;

        /// <summary>登録済みゲームと抽選器を受け取る</summary>
        /// <param name="registry">ゲームの登録一覧</param>
        /// <param name="selector">魚ごとの抽選器</param>
        /// <param name="rules">一夜に完了したゲームの種類を記録する掟</param>
        /// <example>VContainerから生成する</example>
        public MiniGameFlowPresenter(MiniGameRegistry registry, MiniGameSelector selector, WeeklyRuleService rules = null)
        { _registry = registry; _selector = selector; _rules = rules; }

        /// <summary>合わせ成功後にゲームを一度抽選して実行する</summary>
        /// <param name="fish">確保した対象魚</param>
        /// <param name="cancellation">釣り全体の中断トークン</param>
        /// <returns>ゲームの成績</returns>
        /// <example>await flow.PlayAsync(fish, token)</example>
        public async UniTask<MiniGameResult> PlayAsync(FishDefinition fish, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var settings = _selector.Select(fish, () => UnityEngine.Random.value);
            return await PlayConfiguredAsync(settings, fish, cancellation);
        }

        /// <summary>専用釣りの固定ゲームを登録一覧から確認する</summary>
        /// <param name="settings">実行するゲーム設定</param>
        /// <returns>実行元が登録されていればtrue</returns>
        public bool CanPlay(MiniGameSettings settings) => _registry.TryGet(settings, out _);

        /// <summary>指定された設定でゲームを一戦実行する</summary>
        /// <param name="settings">登録済みのゲーム設定</param>
        /// <param name="fish">確保中の魚</param>
        /// <param name="cancellation">釣り全体の中断</param>
        /// <returns>一戦の成績</returns>
        public async UniTask<MiniGameResult> PlayConfiguredAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_registry.TryGet(settings, out var controller)) throw new System.InvalidOperationException("専用ゲームの設定が無効");
            var result = await controller.PlayAsync(settings, fish, cancellation);

            // 中断と食いつき失敗を除き、専用釣りの連戦も一戦ずつ記録する
            cancellation.ThrowIfCancellationRequested();
            _rules?.RecordMiniGame(result == MiniGameResult.Miss);
            _rules?.RecordGameType(settings.GameType);
            return result;
        }
    }
}
