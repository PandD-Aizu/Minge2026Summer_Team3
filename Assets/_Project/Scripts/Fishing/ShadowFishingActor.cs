using System.Threading;
using _Project.Scripts.Data.Fish;
using Controller;
using Cysharp.Threading.Tasks;
using SaveSettings;
using UnityEngine;
using UnityEngine.AI;
using Upgrades;

namespace _Project.Scripts.Fishing
{
    /// <summary>岸を歩いて魚影を釣り、主人公と共通の進行へ釣果を渡す</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NavMeshAgent), typeof(FishingCastView))]
    public sealed class ShadowFishingActor : MonoBehaviour
    {
        private enum Phase { Waiting, Walking, Fishing, Retrieving }

        // 通常カメラでの見た目確認に使う暫定の水平距離上限
        private const float MaxCastDistance = 4f;
        [SerializeField, Min(0f)] private float _biteWaitDuration = 2.25f;
        [SerializeField, Min(0.1f)] private float _searchInterval = 1f;
        [SerializeField, Min(0.1f)] private float _arrivalDistance = 0.5f;
        [SerializeField] private float _minimumShoreHeight = 0.1f;
        private NavMeshAgent _agent;
        private FishingCastView _cast;
        private PlayerInputReader _player;
        private TutorialController _tutorial;
        private ClockController _clock;
        private GameSaveCoordinator _save;
        private UpgradeService _upgrades;
        private WeeklyRuleService _rules;
        private float WaitSeconds => _upgrades.ShadowFishingWaitSeconds /
            (_rules?.Is(RuleType.NoRod) == true ? _rules.PassiveMultiplier : 1);
        private FishingSpot[] _spots;
        private FishingSpot _target;
        private FishingSpot.ShadowReservation _reservation;
        private CancellationTokenSource _retrieveCancellation;
        private FishDefinition _fish;
        private Phase _phase;
        private float _remaining;
        private Vector3 _destination;
        private float _spawnRetry;
        private Vector3 _lastDryPosition;

        /// <summary>釣り場の依存先を受け取り、主人公の近くの歩行可能地点から開始する</summary>
        /// <param name="player">主人公の入力と位置</param>
        /// <param name="tutorial">本編の進行状態</param>
        /// <param name="clock">停止中の時計</param>
        /// <param name="save">進行の保存先</param>
        /// <param name="upgrades">待機時間と成功確率を取得する強化サービス</param>
        /// <param name="rules">分身の使用判定と獲得率を変更する掟</param>
        /// <example>ShadowFishingPresenterが分身を生成してから呼ぶ</example>
        public void Initialize(PlayerInputReader player, TutorialController tutorial, ClockController clock,
            GameSaveCoordinator save, UpgradeService upgrades, WeeklyRuleService rules = null)
        {
            _player = player;
            _tutorial = tutorial;
            _clock = clock;
            _save = save;
            _upgrades = upgrades;
            _rules = rules;
            _agent = GetComponent<NavMeshAgent>();
            _agent.enabled = false;
            _cast = GetComponent<FishingCastView>();
            _spots = System.Array.FindAll(FindObjectsByType<FishingSpot>(FindObjectsSortMode.None),
                spot => spot.gameObject.scene == gameObject.scene);
            _remaining = WaitSeconds;
        }

        /// <summary>停止条件と歩行・釣りの状態を毎フレーム進める</summary>
        private void Update()
        {
            if (_agent == null) return;
            bool paused = !_tutorial.IsCompleted || _clock.IsPaused || _player == null
                || _player.IsMenuOpen || _player.IsGameplayInputBlocked || Time.deltaTime <= 0f;
            _cast.IsPaused = paused;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.isStopped = paused;

            // 主人公が魚影を引き継いだ場合は、停止中も道具と予約を片付ける
            if (_reservation != null && (!_reservation.IsValid || !_cast.IsConfigured)) EndFishing();
            if (paused) return;
            if (!_agent.enabled)
            {
                _spawnRetry -= Time.deltaTime;
                if (_spawnRetry > 0f) return;
                if (!TrySpawn()) { _spawnRetry = _searchInterval; return; }
            }

            // 焼き込み済みNavMeshに水際の低い三角形があっても水面へ進ませない
            if (_agent.isOnNavMesh)
            {
                if (transform.position.y < _minimumShoreHeight)
                {
                    _agent.Warp(_lastDryPosition);
                    if (_reservation != null) EndFishing();
                    else WaitForSearch();
                    return;
                }
                _lastDryPosition = transform.position;
            }

            float delta = Time.deltaTime;
            switch (_phase)
            {
                case Phase.Waiting:
                    _remaining -= delta;
                    if (_remaining <= 0f) Search();
                    break;
                case Phase.Walking:
                    if (_target == null || !_target.CanReserveForShadow || !_agent.isOnNavMesh
                        || _agent.pathStatus != NavMeshPathStatus.PathComplete)
                    {
                        WaitForSearch();
                        break;
                    }
                    if (!_agent.pathPending && Vector3.Distance(transform.position, _destination) <= _arrivalDistance)
                        BeginFishing();
                    else if (!_agent.hasPath && !_agent.pathPending)
                        WaitForSearch();
                    break;
                case Phase.Fishing:
                    if (!_cast.HasLanded) break;
                    _remaining -= delta;
                    if (_remaining <= 0f) RetrieveAsync().Forget();
                    break;
            }
        }

        /// <summary>主人公と同じNavMesh上の近い地点に影を配置する</summary>
        /// <returns>配置できた場合true</returns>
        private bool TrySpawn()
        {
            Vector3 player = _player.transform.position;
            if (!NavMesh.SamplePosition(player, out var origin, 3f, NavMesh.AllAreas)
                || origin.position.y < _minimumShoreHeight) return false;
            var path = new NavMeshPath();
            for (int i = 0; i < 12; i++)
            {
                float angle = i * Mathf.PI * 2f / 12f;
                Vector3 candidate = origin.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2f;
                if (!NavMesh.SamplePosition(candidate, out var hit, 0.75f, NavMesh.AllAreas)
                    || hit.position.y < _minimumShoreHeight
                    || !NavMesh.CalculatePath(origin.position, hit.position, NavMesh.AllAreas, path)
                    || !IsDryPath(path)) continue;
                transform.position = hit.position;
                _lastDryPosition = hit.position;
                _agent.enabled = true;
                if (_agent.isOnNavMesh) return true;
                _agent.enabled = false;
            }
            return false;
        }

        /// <summary>魚影ごとに最も近い岸を探し、その中から歩行経路が最短の魚影を選ぶ</summary>
        private void Search()
        {
            var path = new NavMeshPath();
            float best = float.PositiveInfinity;
            FishingSpot chosen = null;
            Vector3 destination = default;
            foreach (var spot in _spots)
            {
                if (spot == null || !spot.CanReserveForShadow) continue;
                Vector3 water = spot.CastPosition;
                Vector3 toward = transform.position - water;
                toward.y = 0f;
                if (toward.sqrMagnitude < 0.01f) toward = Vector3.forward;
                toward.Normalize();
                float shoreDistance = float.PositiveInfinity;
                float shorePathLength = float.PositiveInfinity;
                Vector3 shore = default;
                for (int radius = 2; radius <= 10; radius += 2)
                for (int direction = 0; direction < 8; direction++)
                {
                    Vector3 offset = Quaternion.Euler(0f, direction * 45f, 0f) * toward * radius;
                    if (!NavMesh.SamplePosition(water + offset, out var hit, 0.8f, _agent.areaMask)
                        || hit.position.y < _minimumShoreHeight
                        || Mathf.Abs(hit.position.y - water.y) > 2f
                        || !NavMesh.CalculatePath(transform.position, hit.position, _agent.areaMask, path)
                        || path.status != NavMeshPathStatus.PathComplete) continue;
                    float distance = HorizontalDistance(hit.position, water);
                    // 到着判定の手前でも上限内になる岸だけを候補にする
                    if (distance + _arrivalDistance > MaxCastDistance) continue;
                    if (distance > shoreDistance) continue;
                    var corners = path.corners;
                    float length = 0f;
                    for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
                    if (distance == shoreDistance && length >= shorePathLength || !IsDryPath(path)) continue;
                    shoreDistance = distance;
                    shorePathLength = length;
                    shore = hit.position;
                }

                if (shorePathLength < best)
                {
                    best = shorePathLength;
                    chosen = spot;
                    destination = shore;
                }
            }
            if (chosen == null || !NavMesh.CalculatePath(transform.position, destination, _agent.areaMask, path)
                || !IsDryPath(path) || !_agent.SetPath(path))
            {
                _remaining = _searchInterval;
                return;
            }
            _target = chosen;
            _destination = destination;
            _phase = Phase.Walking;
        }

        /// <summary>高さを除いた岸と着水先の距離を返す</summary>
        /// <param name="shore">足元または岸の座標</param><param name="water">着水先</param>
        /// <returns>XZ平面の距離</returns><example>探索と投げる直前の判定に使う</example>
        private static float HorizontalDistance(Vector3 shore, Vector3 water)
        {
            return Vector2.Distance(new Vector2(shore.x, shore.z), new Vector2(water.x, water.z));
        }

        /// <summary>完全な経路上に水際の低い領域が含まれないか調べる</summary>
        /// <param name="path">NavMeshで計算した経路</param>
        /// <returns>岸の高さを保って歩ける場合true</returns>
        private bool IsDryPath(NavMeshPath path)
        {
            if (path.status != NavMeshPathStatus.PathComplete) return false;
            var corners = path.corners;
            if (corners.Length == 0) return false;
            for (int i = 0; i < corners.Length; i++)
            {
                if (corners[i].y < _minimumShoreHeight) return false;
                if (i == 0) continue;
                int steps = Mathf.CeilToInt(Vector3.Distance(corners[i - 1], corners[i]) / 0.75f);
                for (int step = 1; step < steps; step++)
                {
                    var point = Vector3.Lerp(corners[i - 1], corners[i], (float)step / steps);
                    if (!NavMesh.SamplePosition(point, out var hit, 0.35f, _agent.areaMask)
                        || hit.position.y < _minimumShoreHeight) return false;
                }
            }
            return true;
        }

        /// <summary>消えた魚影や到達できない経路から次の探索へ戻る</summary>
        private void WaitForSearch()
        {
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
            _target = null;
            _phase = Phase.Waiting;
            _remaining = _searchInterval;
        }

        /// <summary>到着時に魚影を再確認して予約し、キャストを始める</summary>
        private void BeginFishing()
        {
            if (!_cast.IsConfigured) { WaitForSearch(); return; }
            Vector3 castPosition = _target.CastPosition;
            if (HorizontalDistance(transform.position, castPosition) > MaxCastDistance)
            {
                WaitForSearch();
                return;
            }
            _reservation = _target.TryReserveForShadow();
            if (_reservation == null) { WaitForSearch(); return; }
            _fish = _target.TargetProvider.GetFishForCatch();
            if (_fish == null) { EndFishing(); return; }

            _agent.ResetPath();
            Vector3 direction = castPosition - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f) transform.forward = direction;

            _phase = Phase.Fishing;
            _remaining = _biteWaitDuration;
            _cast.BeginCast(castPosition);
            _rules?.RecordPassiveUse();
        }

        /// <summary>一度だけ成否を抽選し、魚影を確保したまま引き上げた場合に釣果を保存する</summary>
        /// <returns>引き上げと後片付けが完了するまでの待機</returns>
        /// <example>着水後の待機が終わったらRetrieveAsync().Forget()を呼ぶ</example>
        private async UniTask RetrieveAsync()
        {
            _phase = Phase.Retrieving;
            using var cancellation = new CancellationTokenSource();
            _retrieveCancellation = cancellation;
            var fish = _fish;
            float rate = _upgrades.ShadowFishingSuccessRate;
            bool caught = (rate >= 1f || Random.value < rate) && _rules?.RollPassiveLoss() != true;

            try
            {
                await _cast.PlayRetrieveAsync(caught ? fish.ItemImage : null, cancellation.Token);
                if (caught && !cancellation.IsCancellationRequested && _reservation?.IsValid == true)
                    _save.TrySaveShadowCatch(fish.ItemId);
            }
            catch (System.OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            finally
            {
                if (_retrieveCancellation == cancellation)
                {
                    _retrieveCancellation = null;
                    EndFishing();
                }
            }
        }

        /// <summary>道具を片付けて魚影を解放し、次の自動釣りまで待つ</summary>
        /// <example>引き上げ完了時や予約が無効になったときに呼ぶ</example>
        private void EndFishing()
        {
            var cancellation = _retrieveCancellation;
            _retrieveCancellation = null;
            cancellation?.Cancel();
            if (_cast != null) _cast.Hide();
            _reservation?.Dispose();
            _reservation = null;
            _fish = null;
            _target = null;
            _phase = Phase.Waiting;
            _remaining = WaitSeconds;
        }

        /// <summary>無効化されたときに移動と釣りを終了する</summary>
        private void OnDisable()
        {
            if (_agent == null) return;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
            EndFishing();
        }
    }
}
