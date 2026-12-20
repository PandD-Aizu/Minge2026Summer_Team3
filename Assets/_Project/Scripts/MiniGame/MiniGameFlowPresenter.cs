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

        /// <summary>登録済みゲームと抽選器を受け取る</summary>
        /// <param name="registry">ゲームの登録一覧</param>
        /// <param name="selector">魚ごとの抽選器</param>
        /// <example>VContainerから生成する</example>
        public MiniGameFlowPresenter(MiniGameRegistry registry, MiniGameSelector selector)
        { _registry = registry; _selector = selector; }

        /// <summary>合わせ成功後にゲームを一度抽選して実行する</summary>
        /// <param name="fish">確保した対象魚</param>
        /// <param name="cancellation">釣り全体の中断トークン</param>
        /// <returns>ゲームの成績</returns>
        /// <example>await flow.PlayAsync(fish, token)</example>
        public async UniTask<MiniGameResult> PlayAsync(FishDefinition fish, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var settings = _selector.Select(fish, () => UnityEngine.Random.value);
            _registry.TryGet(settings, out var controller);
            return await controller.PlayAsync(settings, fish, cancellation);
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
        public UniTask<MiniGameResult> PlayConfiguredAsync(MiniGameSettings settings, FishDefinition fish, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_registry.TryGet(settings, out var controller)) throw new System.InvalidOperationException("専用ゲームの設定が無効");
            return controller.PlayAsync(settings, fish, cancellation);
        }

        /// <summary>専用戦の潮路と波紋にHardを適用して一戦を実行する</summary>
        /// <param name="settings">専用戦の設定</param><param name="fish">対象魚</param>
        /// <param name="hard">潮路と波紋をHardにする場合true</param><param name="cancellation">中断トークン</param>
        /// <returns>一戦の成績</returns><example>最終ノルマの第3戦でhardをtrueにする</example>
        public UniTask<MiniGameResult> PlaySpecialAsync(MiniGameSettings settings, FishDefinition fish,
            bool hard, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_registry.TryGet(settings, out var controller))
                throw new System.InvalidOperationException("専用ゲームの設定が無効");
            if (hard && controller is RouteMiniGameController route)
                return route.PlayWithDifficultyAsync(settings, fish, _Project.Scripts.MiniGame.Difficulty.Hard, cancellation);
            if (hard && controller is RippleMiniGameController ripple)
                return ripple.PlayWithDifficultyAsync(settings, fish, _Project.Scripts.MiniGame.Difficulty.Hard, cancellation);
            return controller.PlayAsync(settings, fish, cancellation);
        }
    }
}
