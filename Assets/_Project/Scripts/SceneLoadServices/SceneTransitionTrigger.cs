using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;

namespace SceneLoadServices
{
    /// <summary>Playerが触れると指定Sceneへ移動する出口</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider), typeof(Rigidbody))]
    public sealed class SceneTransitionTrigger : MonoBehaviour
    {
        [SerializeField, Tooltip("Addressablesに登録済みの遷移先Scene")]
        private SceneReference _destination = new();

        private SceneLoadService _sceneLoader;
        private bool _isTransitioning;
        private BoxCollider _entryTrigger;
        private BoxCollider _accessBarrier;
        private Action _onAccessBlocked;
        private PlayerInputReader _warnedPlayer;

        private Controller.DayStartController _dayStart;
        private Controller.TutorialController _tutorialController;
        private Dialogue.GameplayDialogueController _dialogueController;
        private Dialogue.DialogueData _morningReminder;

        /// <summary>共通のScene読み込みサービスを受け取る</summary>
        /// <param name="sceneLoader">RootのLifetimeScopeが管理するサービス</param>
        /// <example>出口のLifetimeScopeが登録したときに自動注入される</example>
        [Inject]
        public void Construct(SceneLoadService sceneLoader) => _sceneLoader = sceneLoader;

        /// <summary>CampStageの釣り場行き出口に初回と毎朝のラジオ確認を接続する</summary>
        /// <param name="tutorialController">初回ラジオ案内の進行状態</param>
        /// <param name="dayStart">共有の朝のラジオ確認状態</param>
        /// <param name="dialogue">同じシーンの会話と入力制限</param>
        /// <param name="reminder">ラジオ未確認時に表示する会話</param>
        /// <example>GameplayDialogueLifetimeScopeのBuildCallbackから呼ぶ</example>
        public void ConfigureRadioGate(Controller.TutorialController tutorialController,
            Controller.DayStartController dayStart,
            Dialogue.GameplayDialogueController dialogue, Dialogue.DialogueData reminder)
        {
            _tutorialController = tutorialController;
            _dayStart = dayStart;
            _dialogueController = dialogue;
            _morningReminder = reminder;
        }

        /// <summary>Playerを押し返さない接触判定を設定する</summary>
        /// <example>PrefabをSceneへ配置して再生すると自動実行される</example>
        private void Awake()
        {
            _entryTrigger = GetComponent<BoxCollider>();
            _entryTrigger.isTrigger = true;
            var body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        /// <summary>出口が閉じているときの接触処理を登録し、進入を止める壁を作る</summary>
        /// <param name="onAccessBlocked">閉じた出口に触れたときに呼ぶ案内処理</param>
        /// <example>Campの会話Scopeからラジオへ誘導するDialogueを登録する</example>
        public void ConfigureAccessBlock(Action onAccessBlocked)
        {
            _onAccessBlocked = onAccessBlocked;
            if (_accessBarrier != null) return;

            // 接触判定の内側に壁を置き、プレイヤーが壁に当たる前に案内を開始する
            _entryTrigger = GetComponent<BoxCollider>();
            var size = _entryTrigger.size;
            size.x *= 0.25f;
            _accessBarrier = gameObject.AddComponent<BoxCollider>();
            _accessBarrier.enabled = false;
            _accessBarrier.center = _entryTrigger.center;
            _accessBarrier.size = size;
        }

        /// <summary>案内を設定済みの出口に通行制限を反映する</summary>
        /// <param name="blocked">出口を閉じる場合はtrue、移動を許可する場合はfalse</param>
        /// <example>チュートリアルの段階が変化したときに呼ぶ</example>
        public void SetAccessBlocked(bool blocked)
        {
            if (_accessBarrier != null) _accessBarrier.enabled = blocked;
            if (!blocked) _warnedPlayer = null;
        }

        /// <summary>出口から十分離れたら、次に接近したときに案内を出せるようにする</summary>
        private void LateUpdate()
        {
            if (_warnedPlayer == null) return;

            // 接触の境界でColliderが出入りしても、同じ場所では会話を繰り返さない
            var bounds = _entryTrigger.bounds;
            bounds.Expand(1.5f);
            var position = _warnedPlayer.transform.position;
            position.y = bounds.center.y;
            if (!bounds.Contains(position)) _warnedPlayer = null;
        }

        /// <summary>有効なPlayerが接触したときだけ遷移を開始する</summary>
        /// <param name="other">出口へ入ったCollider</param>
        /// <example>PlayerのCharacterControllerが出口へ入るとUnityが呼ぶ</example>
        private void OnTriggerEnter(Collider other)
        {
            if (!isActiveAndEnabled || _isTransitioning) return;

            // Player PrefabはUntaggedなので入力コンポーネントで識別する
            var player = other.GetComponentInParent<PlayerInputReader>();
            if (player == null || !player.CanStartGameplayAction) return;

            if (_accessBarrier != null && _accessBarrier.enabled)
            {
                if (_warnedPlayer != player && player.CanStartGameplayAction)
                {
                    _warnedPlayer = player;
                    _onAccessBlocked?.Invoke();
                }
                return;
            }

            if (_sceneLoader == null || _destination == null || !_destination.IsAssigned)
            {
                Debug.LogError("出口のLifetimeScopeと遷移先Sceneを設定してください", this);
                return;
            }

            if (_sceneLoader.IsLoading) return;
            TransitionAsync(player).Forget();
        }

        /// <summary>ロード中の歩行と重複接触を止め、失敗時は再接触を許可する</summary>
        /// <param name="player">出口へ接触したPlayer</param>
        /// <returns>Sceneのロードが終わるまで待機する処理</returns>
        /// <example>OnTriggerEnterから呼び、失敗した場合は出口へ入り直す</example>
        private async UniTask TransitionAsync(PlayerInputReader player)
        {
            _isTransitioning = true;

            // 会話が終わっても出口の中では移動せず、ラジオへ戻る操作を待つ
            if (_tutorialController?.IsFirstRadioPending == true || _dayStart?.NeedsMorningRadio == true)
            {
                try
                {
                    if (_dialogueController != null && _morningReminder != null)
                        await _dialogueController.PlayAsync(_morningReminder, destroyCancellationToken);
                }
                finally
                {
                    if (this != null) _isTransitioning = false;
                }
                return;
            }

            // 読み込み待ちの間に背景の外へ歩いてしまうことを防ぐ
            using (player.BlockMovement())
            {
                bool loaded = await _sceneLoader.LoadSceneAsync(_destination);
                if (this != null && !loaded) _isTransitioning = false;
            }
        }
    }
}
