using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace _Project.Scripts.Fishing
{
    public sealed partial class FishingSpot
    {
        [Header("大型アカエイの横断")]
        [Tooltip("スポットからのローカル座標、水面の高さは水面オブジェクトから取得する")]
        [SerializeField] private Vector3[] _largeRayRoute =
        {
            new(-54f, 0f, -37f), new(-22f, 0f, -41f),
            new(8f, 0f, -41f), new(41f, 0f, -37f)
        };
        [SerializeField, Min(0.1f)] private float _largeRaySpeed = 3f;
        [SerializeField, Min(0.1f)] private float _largeRayApproachSpeed = 7f;
        [SerializeField, Min(0.1f)] private float _largeRayWidth = 25f;
        [SerializeField, Min(0.1f)] private float _largeRayRespawnDelay = 2f;
        [SerializeField] private Renderer _largeRayWaterSurface;

        private LargeRayWater _largeWater;
        private readonly List<Vector3> _largeRoutePath = new();
        private readonly List<Vector3> _largeReturnPath = new();
        private bool _largeNeedsReturn;

        /// <summary>引き上げモデルと魚影で共有する横幅を返す</summary>
        public float LargeRayWidth => Mathf.Max(0.1f, _largeRayWidth * Mathf.Max(0.01f, _aspectCorrection.x));
        public bool CanOfferLargeRay => _targetProvider != null && _targetProvider.IsSpecialAvailable
            && IsFishAvailable && !_isReserved && _largeWater != null;

        /// <summary>専用魚が見えている間、主人公の近くの水面から受付位置を探す</summary>
        public bool TryGetLargeRayCast(PlayerInputReader player, out Vector3 position)
        {
            position = default;
            return CanOfferLargeRay && _shadow != null
                && _largeWater.TryFindCast(player, CanApproachLargeRay, out position);
        }

        /// <summary>着水候補へ赤ゑいの頭を寄せられる水面経路があるか調べる</summary>
        private bool CanApproachLargeRay(Vector3 bobber)
        {
            return TryFindLargeApproach(bobber, _largeApproachPath, out _, true);
        }

        private readonly List<Vector3> _largeApproachPath = new();

        /// <summary>岸を避けて頭を浮きへ接触させられる向きと経路を探す</summary>
        private bool TryFindLargeApproach(Vector3 bobber, List<Vector3> path, out Vector3 heading, bool directOnly = false)
        {
            heading = default;
            if (_shadow == null || _largeWater == null) return false;
            Vector3 direction = bobber - _shadow.VisualCenter;
            direction.y = 0f;
            Vector3 preferred = direction.sqrMagnitude > 0.001f ? direction.normalized : _shadow.HeadDirection;
            for (int i = 0; i < 12; i++)
            {
                float angle = ((i + 1) / 2) * 30f * (i % 2 == 0 ? -1f : 1f);
                Vector3 candidate = Quaternion.AngleAxis(angle, Vector3.up) * preferred;
                Vector3 end = _shadow.RootPositionForHeadFacing(bobber, candidate);
                end.y = _largeWater.Height + 0.03f;
                if (!_largeWater.IsWater(end)) continue;
                if (directOnly)
                {
                    if (!_largeWater.ClearSegment(_shadow.transform.position, end)) continue;
                }
                else if (!_largeWater.TryPath(_shadow.transform.position, end, path)) continue;
                heading = candidate;
                return true;
            }
            return false;
        }

        /// <summary>受付位置を再検証して専用魚一体を確保する</summary>
        public System.IDisposable TryReserveLargeRay(PlayerInputReader player, out Vector3 castPosition)
        {
            if (!TryGetLargeRayCast(player, out castPosition)) return null;
            _isReserved = true;
            _isShadowReserved = false;
            _largeNeedsReturn = true;
            _shadow.SetInteractionAvailable(false);
            int version = ++_reservationVersion;
            return Disposable.Create(() => ReleaseReservation(version));
        }

        /// <summary>引き上げモデルへ表示を切り替える</summary>
        public void HideLargeRayForPresentation()
        {
            if (_targetProvider != null && _targetProvider.IsSpecialSpot && _shadow != null)
                _shadow.SetOpacity(0f);
        }

        /// <summary>専用魚を水面の経路に沿って一体ずつ出現させる</summary>
        private async UniTask RunLargeRayRouteAsync(CancellationToken token)
        {
            await UniTask.WaitUntil(() => _tutorial != null, cancellationToken: token);
            if (_largeRayWaterSurface == null)
            {
                foreach (var root in gameObject.scene.GetRootGameObjects())
                {
                    foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (renderer.name != "Water Surface") continue;
                        _largeRayWaterSurface = renderer;
                        break;
                    }
                    if (_largeRayWaterSurface != null) break;
                }
            }
            if (_largeRayWaterSurface == null || _largeRayRoute == null || _largeRayRoute.Length < 2)
            {
                Debug.LogError("大型アカエイの水面または横断経路が未設定", this);
                return;
            }
            _largeWater = new LargeRayWater(_largeRayWaterSurface);
            _largeRoutePath.Clear();
            var segment = new List<Vector3>();
            Vector3 previous = transform.TransformPoint(_largeRayRoute[0]);
            previous.y = _largeWater.Height + 0.03f;
            if (!_largeWater.IsWater(previous))
            {
                Debug.LogError("大型アカエイの横断入口が水面にない", this);
                return;
            }
            _largeRoutePath.Add(previous);
            for (int i = 1; i < _largeRayRoute.Length; i++)
            {
                Vector3 next = transform.TransformPoint(_largeRayRoute[i]);
                next.y = _largeWater.Height + 0.03f;
                if (!_largeWater.TryPath(previous, next, segment))
                {
                    Debug.LogError("大型アカエイの横断経路が地形で遮られている", this);
                    return;
                }
                _largeRoutePath.AddRange(segment);
                previous = next;
            }

            while (!token.IsCancellationRequested)
            {
                await UniTask.WaitUntil(() => _targetProvider.IsSpecialAvailable, cancellationToken: token);
                PrepareShadow(false);
                _shadow.transform.position = _largeRoutePath[0];
                _shadow.Configure(_bigSprite, _largeRayWidth, _aspectCorrection, 0f);
                _shadow.SetUnderwater(true);
                UpdateFishVisual();
                _shadow.SetOpacity(0f);
                _shadow.SetInteractionAvailable(false);
                _shadow.gameObject.SetActive(true);
                _shadow.EmitRipple(true);
                await _shadow.FadeToAsync(1f, _fadeInDuration, token);
                _isAvailable = true;
                _isMoving = false;
                _largeNeedsReturn = false;
                int index = 1;
                while (index < _largeRoutePath.Count && _targetProvider.IsSpecialAvailable)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    if (_isReserved || Time.deltaTime <= 0f) continue;

                    // 釣りを中断した魚は現在位置から最寄りの横断経路へ戻す
                    if (_largeNeedsReturn)
                    {
                        if (!BuildLargeReturnPath(out int resumeIndex)) continue;
                        index = resumeIndex;
                        _largeNeedsReturn = false;
                    }
                    if (_largeReturnPath.Count > 0)
                    {
                        if (MoveLargeAlong(_largeReturnPath, ref _largeReturnIndex, _largeRaySpeed, Time.deltaTime))
                        {
                            _largeReturnPath.Clear();
                            _largeReturnIndex = 0;
                        }
                        continue;
                    }
                    if (MoveLargeAlong(_largeRoutePath, ref index, _largeRaySpeed, Time.deltaTime)) break;
                }

                _isAvailable = false;
                _largeReturnPath.Clear();
                _largeReturnIndex = 0;
                if (_shadow != null)
                {
                    await _shadow.FadeToAsync(0f, _fadeOutDuration, token);
                    _shadow.gameObject.SetActive(false);
                }
                await UniTask.Delay(System.TimeSpan.FromSeconds(_largeRayRespawnDelay), cancellationToken: token);
            }
        }

        private int _largeReturnIndex;

        /// <summary>現在位置から横断経路の最寄りの区間へ戻る道を作る</summary>
        private bool BuildLargeReturnPath(out int resumeIndex)
        {
            resumeIndex = 1;
            Vector3 current = _shadow.transform.position;
            Vector3 nearest = _largeRoutePath[0];
            float best = float.PositiveInfinity;
            for (int i = 1; i < _largeRoutePath.Count; i++)
            {
                Vector3 a = _largeRoutePath[i - 1], b = _largeRoutePath[i];
                Vector3 delta = b - a;
                float t = delta.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(current - a, delta) / delta.sqrMagnitude) : 0f;
                Vector3 p = a + delta * t;
                float distance = (current - p).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = p;
                resumeIndex = i;
            }
            _largeReturnIndex = 0;
            return _largeWater.TryPath(current, nearest, _largeReturnPath);
        }

        /// <summary>経路上を進み、頭と波紋を実際の移動方向に合わせる</summary>
        private bool MoveLargeAlong(List<Vector3> path, ref int index, float speed, float deltaTime)
        {
            if (index >= path.Count) return true;
            Vector3 target = path[index];
            Vector3 direction = target - _shadow.transform.position;
            _shadow.FaceDirection(direction, _turnSpeed * deltaTime);
            MoveShadow(Vector3.MoveTowards(_shadow.transform.position, target, speed * deltaTime), deltaTime);
            if ((_shadow.transform.position - target).sqrMagnitude < 0.0001f) index++;
            return index >= path.Count;
        }

        /// <summary>予約した赤ゑいを岸や壁を避けて浮きへ寄せる</summary>
        private async UniTask ApproachLargeRayAsync(Vector3 bobber, CancellationToken token)
        {
            var path = new List<Vector3>();
            if (!TryFindLargeApproach(bobber, path, out _biteDirection))
            {
                Debug.LogWarning("赤ゑいが着水位置へ戻る水面経路を見つけられなかった", this);
                throw new System.OperationCanceledException(token);
            }
            _shadow.FaceDirection(_biteDirection, 360f);
            int index = 0;
            while (index < path.Count)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                if (!_isReserved || _shadow == null || !_shadow.gameObject.activeInHierarchy)
                    throw new System.OperationCanceledException(token);
                if (Time.deltaTime <= 0f) continue;
                MoveLargeAlong(path, ref index, _largeRayApproachSpeed, Time.deltaTime);
            }
            _shadow.FaceDirection(_biteDirection, 360f);
            PokeBobber(bobber, 0f);
        }
    }
}
