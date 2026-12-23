using System.Threading;
using Cysharp.Threading.Tasks;
using Fishing;
using R3;
using UnityEngine;
using Controller;
using VContainer;

namespace _Project.Scripts.Fishing
{
    /// <summary>海面の指定範囲にゆっくり動く魚影を1体ずつ出現させる</summary>
    [DisallowMultipleComponent]
    public sealed class FishingSpot : MonoBehaviour
    {
        [Header("魚影")]
        [SerializeField] private FishShadow _shadowPrefab;
        [SerializeField] private Sprite _bigSprite;
        [SerializeField] private Sprite _smallSprite;
        [SerializeField, Range(0f, 1f)] private float _bigProbability = 0.5f;
        [SerializeField, Min(0.01f)] private float _bigWidth = 2f;
        [SerializeField, Min(0.01f)] private float _smallWidth = 1f;
        [SerializeField] private Vector2 _aspectCorrection = new(1f, 1.5f);
        [SerializeField] private Vector2 _headingRange = new(-25f, 25f);

        [Header("出現範囲")]
        [Tooltip("このTransformを中心とするローカルX・Z方向の幅")]
        [SerializeField] private Vector2 _areaSize = new(3f, 0.5f);
        [Tooltip("Y軸方向のオフセット")]
        [SerializeField, Min(0.001f)] private float _surfaceOffset = 0.03f;

        [Header("遊泳と波紋")]
        [Tooltip("次の移動先までの最小距離の目安、出現範囲の半分より短い場合は半分を使う")]
        [SerializeField, Min(0f)] private float _movementDistance = 0.5f;
        [Tooltip("出現範囲の対角線を往復する秒数、広さに応じて遊泳速度を決める")]
        [SerializeField, Min(0.1f)] private float _movementPeriod = 6f;
        [SerializeField, Min(1f), Tooltip("遊泳中に頭を進行方向へ向ける速さ、度毎秒")]
        private float _turnSpeed = 240f;
        [Tooltip("移動中の波紋を発生させる移動距離、ワールド座標の単位")]
        [SerializeField, Min(0.01f)] private float _rippleDistance = 0.12f;

        [Header("出現タイミング（秒）")]
        [SerializeField] private Vector2 _initialDelay = new(0f, 2f);
        [SerializeField, Min(0f)] private float _fadeInDuration = 0.4f;
        [Tooltip("フェードイン完了からフェードアウト開始までの時間")]
        [SerializeField] private Vector2 _visibleDuration = new(6f, 10f);
        [SerializeField, Min(0f)] private float _fadeOutDuration = 0.4f;
        [SerializeField] private bool _respawn = true;
        [SerializeField] private Vector2 _respawnDelay = new(3f, 6f);
        [SerializeField, Tooltip("最初の魚をこのスポットの中央に固定し、獲得するまで消さない")]
        private bool _firstCatchSpot;
        [SerializeField, Tooltip("初回の固定魚を獲得するまで、このスポットの通常出現を待つ")]
        private bool _waitForFirstCatch;
        private TutorialController _tutorial;
        private _Project.Scripts.Core.GameProgress _progress;
        private Upgrades.UpgradeService _upgrades;
        private System.IDisposable _tutorialStepSubscription;

        /// <summary>初回釣果と段階別の釣り可否を受け取り、魚影の出現・接近判定を切り替える</summary>
        /// <param name="tutorial">シーンをまたいで共有する進行状態</param>
        /// <example>FishingSpotLifetimeScopeから注入する</example>
        [Inject]
        public void Construct(TutorialController tutorial, _Project.Scripts.Core.GameProgress progress, Upgrades.UpgradeService upgrades)
        {
            _tutorialStepSubscription?.Dispose();
            _tutorial = tutorial;
            _progress = progress;
            _upgrades = upgrades;
            _tutorialStepSubscription = tutorial.OnStepChanged.Subscribe(_ => UpdateInteractionAvailability());
            UpdateInteractionAvailability();
        }

        private FishShadow _shadow;
        private CancellationTokenSource _spawnCancellation;
        private System.IDisposable _movementSubscription;
        private Vector3 _movementTarget;
        private float _distanceSinceRipple;
        private bool _isMoving;
        private bool _isReserved;
        private bool _isShadowReserved;
        private bool _scooped;
        private bool _isAvailable;
        private int _reservationVersion;
        private bool _fixedPosition;
        private bool _returningToCenter;
        private Vector3 _biteDirection;

        private IInteractableTarget _currentTarget;
        private FishingTargetProvider _targetProvider;

        /// <summary>現在のチュートリアル段階と接近状態から魚影を操作できるかを返す</summary>
        public bool IsFishAvailable => isActiveAndEnabled && _isAvailable && _tutorial != null
            && _tutorial.CanCast && _shadow != null && _shadow.gameObject.activeInHierarchy
            && (_targetProvider == null || _targetProvider.CanSpawn);

        public bool CanInteractShadow => IsFishAvailable && (!_isReserved || _isShadowReserved)
            && _currentTarget != null && _currentTarget.CanInteract;

        public bool CanReserveForScoop => IsFishAvailable && !_targetProvider.IsSpecialSpot && (!_isReserved || _isShadowReserved);

        public FishingTargetProvider TargetProvider => _targetProvider;
        public bool CanReserveForShadow => IsFishAvailable && !_targetProvider.IsSpecialSpot && !_isReserved
            && _targetProvider != null && _targetProvider.FishDefinition != null;

        /// <summary>影の予約が主人公の割り込みやシーン終了で失効したかを確認する</summary>
        public sealed class ShadowReservation : System.IDisposable
        {
            private FishingSpot _spot;
            private readonly int _version;
            public bool IsValid => _spot != null && _spot._isReserved && _spot._reservationVersion == _version;

            internal ShadowReservation(FishingSpot spot, int version)
            {
                _spot = spot;
                _version = version;
            }

            /// <summary>自分の予約だけを解放する</summary>
            public void Dispose()
            {
                if (IsValid) _spot.ReleaseReservation(_version);
                _spot = null;
            }
        }

        /// <summary>岸への到着後に影が出現中の魚影を確保する</summary>
        /// <returns>予約、確保できなければnull</returns>
        public ShadowReservation TryReserveForShadow()
        {
            if (!CanReserveForShadow) return null;
            _isReserved = true;
            _isShadowReserved = true;
            _returningToCenter = false;
            return new ShadowReservation(this, ++_reservationVersion);
        }

        /// <summary>網の対象を主人公の優先予約として確保する</summary>
        /// <returns>確保できた予約、失敗時はnull</returns>
        public ShadowReservation TryReserveForScoop()
        {
            if (!CanReserveForScoop) return null;
            _isReserved = true;
            _isShadowReserved = false;
            _returningToCenter = false;
            _shadow.SetInteractionAvailable(false);
            return new ShadowReservation(this, ++_reservationVersion);
        }

        /// <summary>保存済みの網の釣果に対応する魚影を今回の出現から取り除く</summary>
        /// <param name="reservation">網が確保した予約</param>
        public void ConsumeScoop(ShadowReservation reservation)
        {
            if (reservation == null || !reservation.IsValid || _isShadowReserved) return;
            _scooped = true;
            _isAvailable = false;
        }

        /// <summary>釣り中の魚影を確保し、解放時に現在位置から遊泳を再開する</summary>
        /// <returns>確保を解除するオブジェクト、確保できない場合はnull</returns>
        /// <example>釣り開始時に保持し、共通フローのfinallyでDisposeする</example>
        public System.IDisposable TryReserve()
        {
            if (!CanInteractShadow) return null;
            // 主人公は影の予約を引き継げるため、古い予約の解放を無効にする
            int version = ++_reservationVersion;
            _isReserved = true;
            _isShadowReserved = false;
            _returningToCenter = false;
            _movementTarget = PickSwimTarget();
            _shadow.SetInteractionAvailable(false);
            return Disposable.Create(() => ReleaseReservation(version));
        }

        /// <summary>
        /// デバッグ釣り専用の予約処理。
        /// 魚影の接近判定を必要とせず、現在の魚影を確保する。
        /// </summary>
        public System.IDisposable TryReserveForDebug()
        {
            if (!isActiveAndEnabled)
            {
                Debug.LogWarning("デバッグ予約失敗：FishingSpotが無効です", this);
                return null;
            }

            if (_shadow == null || !_shadow.gameObject.activeInHierarchy)
            {
                Debug.LogWarning("デバッグ予約失敗：魚影が出現していません", this);
                return null;
            }

            if (_isReserved)
            {
                Debug.LogWarning("デバッグ予約失敗：すでに予約されています", this);
                return null;
            }

            int version = ++_reservationVersion;

            _isReserved = true;
            _isShadowReserved = false;
            _returningToCenter = false;

            _movementTarget = PickSwimTarget();
            _shadow.SetInteractionAvailable(false);

            Debug.Log("デバッグ予約成功：魚影を確保しました", this);

            return Disposable.Create(() => ReleaseReservation(version));
        }

        /// <summary>現行の予約だけを解放して魚影の遊泳を再開する</summary>
        /// <param name="version">確保時の世代番号</param>
        private void ReleaseReservation(int version)
        {
            if (this == null || version != _reservationVersion) return;
            _isReserved = false;
            _isShadowReserved = false;
            _targetProvider?.RefreshPendingSelection();
            if (!isActiveAndEnabled || _shadow == null || !_shadow.gameObject.activeSelf) return;
            _returningToCenter = _fixedPosition;
            _movementTarget = _fixedPosition ? Vector3.zero : PickSwimTarget();
            _shadow.SetInteractionAvailable(!_scooped && _tutorial != null && _tutorial.CanCast);
        }

        /// <summary>チュートリアル段階に合わせて魚影の接近判定と操作案内を切り替える</summary>
        /// <example>進行段階の変更後と魚影の生成後に呼ぶ</example>
        private void UpdateInteractionAvailability()
        {
            if (_shadow == null || _isReserved) return;

            _shadow.SetInteractionAvailable(_tutorial != null && _tutorial.CanCast);
        }

        /// <summary>浮きを投げる魚影の現在位置、未出現ならスポットの海面位置</summary>
        public Vector3 CastPosition => _shadow != null ? _shadow.transform.position
            : transform.position + Vector3.up * _surfaceOffset;

        /// <summary>出現範囲を巡回し、初回の魚は中断後に中央へ戻す</summary>
        /// <example>魚影のルートを動かすため、接近判定とアイコンも同じ位置へ追従する</example>
        private void UpdateMovement()
        {
            if (_isReserved || (!_isMoving && !_returningToCenter)) return;
            Swim(Time.deltaTime);
        }

        /// <summary>確保中の魚を食いつき待ちの間も泳がせる</summary>
        /// <param name="deltaTime">今回進めるゲーム時間</param>
        /// <example>食いつきControllerの待機ループでSwimWhileWaiting(Time.deltaTime)を呼ぶ</example>
        public void SwimWhileWaiting(float deltaTime)
        {
            if (_isReserved) Swim(deltaTime);
        }

        /// <summary>次の目的地へ進み、到着後に範囲内の離れた場所を選ぶ</summary>
        /// <param name="deltaTime">今回進めるゲーム時間、0以下なら停止する</param>
        /// <example>通常時と食いつき待ちで同じ遊泳処理を使う</example>
        private void Swim(float deltaTime)
        {
            if (_shadow == null || !_shadow.gameObject.activeInHierarchy || deltaTime <= 0f) return;

            Vector3 target = transform.TransformPoint(_movementTarget) + Vector3.up * _surfaceOffset;
            Vector3 direction = target - _shadow.transform.position;
            direction.y = 0f;
            _shadow.FaceDirection(direction, _turnSpeed * deltaTime);
            float speed = Mathf.Max(0.05f, _areaSize.magnitude * 2f / Mathf.Max(0.1f, _movementPeriod));
            MoveShadow(Vector3.MoveTowards(_shadow.transform.position, target, speed * deltaTime), deltaTime);

            if ((_shadow.transform.position - target).sqrMagnitude > 0.0001f) return;
            if (_returningToCenter) _returningToCenter = false;
            else _movementTarget = PickSwimTarget();
        }

        /// <summary>位置を反映し、実際に移動した距離に応じて波紋を出す</summary>
        /// <param name="next">魚影ルートの次のワールド座標</param>
        /// <param name="deltaTime">速度計算に使うゲーム時間</param>
        /// <example>遊泳、浮きへの接近、突っつきで共用する</example>
        private void MoveShadow(Vector3 next, float deltaTime)
        {
            Vector3 displacement = next - _shadow.transform.position;
            _shadow.transform.position = next;

            // 海面上の実変位から速度を求め、停止や高さの変化だけで波紋を増やさない
            Vector2 planarDisplacement = new(displacement.x, displacement.z);
            float distance = planarDisplacement.magnitude;
            if (distance <= 0f || deltaTime <= 0f) return;
            _distanceSinceRipple += distance;

            // 発生間隔で待つ間も移動距離を保持し、登録後は余った距離だけを次へ引き継ぐ
            float rippleDistance = Mathf.Max(0.01f, _rippleDistance);
            if (_distanceSinceRipple >= rippleDistance &&
                _shadow.EmitRipple(false, planarDisplacement / deltaTime))
            {
                _distanceSinceRipple %= rippleDistance;
            }
        }

        /// <summary>出現範囲全体から離れた目的地を選び、同じ短区間の往復を避ける</summary>
        /// <returns>スポットのローカルX・Z範囲内の目的地</returns>
        /// <example>魚影の準備時と目的地への到着時に呼ぶ</example>
        private Vector3 PickSwimTarget()
        {
            Vector3 current = transform.InverseTransformPoint(_shadow.transform.position - Vector3.up * _surfaceOffset);
            float desiredDistance = Mathf.Max(_movementDistance, _areaSize.magnitude * 0.5f);
            Vector3 best = current;
            float bestDistance = -1f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 candidate = new(Random.Range(-0.5f, 0.5f) * Mathf.Abs(_areaSize.x), 0f,
                    Random.Range(-0.5f, 0.5f) * Mathf.Abs(_areaSize.y));
                float distance = (candidate - current).sqrMagnitude;
                if (distance > bestDistance) { best = candidate; bestDistance = distance; }
                if (distance >= desiredDistance * desiredDistance) break;
            }
            return best;
        }

        /// <summary>魚影を浮きへ向け、頭が接触する位置まで泳がせる</summary>
        /// <param name="bobberPosition">着水先のワールド座標</param>
        /// <param name="duration">接近にかけるゲーム時間</param>
        /// <param name="cancellation">釣りの中断トークン</param>
        /// <returns>頭が浮きの位置に到着するまでの待機</returns>
        /// <example>await spot.ApproachBobberAsync(view.WaterPosition, settings.ApproachSeconds, token)</example>
        public async UniTask ApproachBobberAsync(Vector3 bobberPosition, float duration, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_isReserved || _shadow == null) throw new System.InvalidOperationException("浮きへ近づく魚影が確保されていない");

            Vector3 start = _shadow.transform.position;
            _biteDirection = bobberPosition - _shadow.VisualCenter;
            _biteDirection.y = 0f;
            _biteDirection = _biteDirection.sqrMagnitude > 0.0001f ? _biteDirection.normalized : _shadow.HeadDirection;
            float elapsed = 0f;
            duration = Mathf.Max(0.1f, duration);
            while (elapsed < duration)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellation);
                if (_shadow == null || !_shadow.gameObject.activeInHierarchy)
                    throw new System.InvalidOperationException("浮きへ近づく魚影が無効になった");
                if (Time.deltaTime <= 0f) continue;
                elapsed += Time.deltaTime;

                // 最後までに必ず頭が浮きへ向き、中心ではなく頭の座標が一致するよう補正する
                _shadow.FaceDirection(_biteDirection, 180f * Time.deltaTime / duration);
                Vector3 target = _shadow.RootPositionForHead(bobberPosition);
                MoveShadow(Vector3.Lerp(start, target, Mathf.SmoothStep(0f, 1f, elapsed / duration)), Time.deltaTime);
            }
            PokeBobber(bobberPosition, 0f);
        }

        /// <summary>頭を浮きに合わせた位置と少し後退した位置を往復する</summary>
        /// <param name="bobberPosition">着水先のワールド座標</param>
        /// <param name="retreatDistance">浮きから頭を離す距離、0なら接触する</param>
        /// <example>浮きの上下動と同じ位相でPokeBobber(position, distance)を呼ぶ</example>
        public void PokeBobber(Vector3 bobberPosition, float retreatDistance)
        {
            if (!_isReserved || _shadow == null || !_shadow.gameObject.activeInHierarchy) return;
            _shadow.FaceDirection(_biteDirection, 180f);
            Vector3 head = bobberPosition - _biteDirection * Mathf.Max(0f, retreatDistance);
            MoveShadow(_shadow.RootPositionForHead(head), Time.deltaTime);
        }

        /// <summary>参照を確認して出現サイクルを開始する</summary>
        /// <example>スポットを再有効化した場合も初回待機から再開する</example>
        private void OnEnable()
        {
            _targetProvider = GetComponent<FishingTargetProvider>();
            if (_targetProvider != null)
            {
                _targetProvider.SelectionLocked = () => _isReserved;
                _targetProvider.FishChanged += UpdateFishVisual;
            }

            if (_shadowPrefab == null || _bigSprite == null || _smallSprite == null || _targetProvider == null)
            {
                Debug.LogError("FishingSpotに魚影Prefab、大小のSprite、FishingTargetProviderを設定してください", this);
                return;
            }

            _spawnCancellation = new CancellationTokenSource();
            _movementSubscription = Observable.EveryUpdate().Subscribe(_ => UpdateMovement());
            SpawnCycleAsync(_spawnCancellation.Token).Forget();
        }

        /// <summary>待機、出現、消滅を繰り返し、各スポットの魚影を1体に保つ</summary>
        /// <param name="cancellationToken">有効期間が終了したときに待機を中断するトークン</param>
        /// <returns>ゲーム時間で進行する出現サイクル</returns>
        /// <example>再出現を無効にすると最初の魚影が消えた時点で終了する</example>
        private async UniTask SpawnCycleAsync(CancellationToken cancellationToken)
        {
            // OnEnableより後のDI注入を待ち、最初の一匹は指定スポットだけに出す
            await UniTask.WaitUntil(() => _tutorial != null, cancellationToken: cancellationToken);
            await UniTask.WaitUntil(() => _firstCatchSpot || !_waitForFirstCatch || !_tutorial.IsFirstFishingPending,
                cancellationToken: cancellationToken);
            if (!_firstCatchSpot || !_tutorial.IsFirstFishingPending)
                await WaitAsync(_initialDelay, 0f, cancellationToken);

            do
            {
                // 掟で魚が消える時間帯は、既存の待ち時間を終えても出現を見送る
                if (!_targetProvider.CanSpawn)
                    await UniTask.WaitUntil(() => _targetProvider.CanSpawn, cancellationToken: cancellationToken);
                bool isFirstCatch = _firstCatchSpot && _tutorial.IsFirstFishingPending;
                _scooped = false;
                PrepareShadow(isFirstCatch);

                // 透明な状態から表示し、十分に見えるようになってから操作を受け付ける
                _shadow.SetOpacity(0f);
                _shadow.SetInteractionAvailable(false);
                _shadow.gameObject.SetActive(true);
                _shadow.EmitRipple(true);
                await _shadow.FadeToAsync(1f, _fadeInDuration, cancellationToken);
                _isAvailable = true;
                _shadow.SetInteractionAvailable(_tutorial.CanCast);
                _isMoving = !isFirstCatch;

                // ミスやキャンセルでは進行が変わらないので、同じ位置で何度でも挑戦できる
                if (isFirstCatch)
                    await UniTask.WaitUntil(() => !_tutorial.IsFirstFishingPending, cancellationToken: cancellationToken);
                else if (_targetProvider.IsSpecialSpot)
                    await UniTask.WaitUntil(() => !_targetProvider.IsSpecialAvailable, cancellationToken: cancellationToken);
                else
                {
                    float remaining = SampleSeconds(_visibleDuration, 0.01f);
                    while (remaining > 0f && !_scooped && _targetProvider.CanSpawn)
                    {
                        await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                        remaining -= Time.deltaTime;
                    }
                }

                // 釣り中は同じ魚影を維持し、別の魚へ入れ替えない
                await UniTask.WaitUntil(() => !_isReserved, cancellationToken: cancellationToken);

                // プロンプトを閉じながら魚影を薄くし、完了後にインスタンスを無効化する
                _isMoving = false;
                _returningToCenter = false;
                _isAvailable = false;
                if (_shadow != null)
                {
                    _shadow.SetInteractionAvailable(false);
                    await _shadow.FadeToAsync(0f, _fadeOutDuration, cancellationToken);
                    _shadow.gameObject.SetActive(false);
                }
                if (!_respawn) break;

                await WaitAsync(_respawnDelay / _targetProvider.SpawnMultiplier, 0.01f, cancellationToken);
            } while (isActiveAndEnabled);
        }

        /// <summary>購入状態と発見履歴に応じて現在の魚の表示を更新する</summary>
        private void UpdateFishVisual()
        {
            if (_shadow == null) return;
            var fish = _targetProvider != null ? _targetProvider.FishDefinition : null;
            Sprite image = _targetProvider != null && _targetProvider.IsSpecialSpot ? fish?.ItemImage
                : fish != null && _upgrades != null && _upgrades.FishVisibilityEnabled
                && _progress != null && _progress.IsFishDiscovered(fish.ItemId) ? fish.ItemImage : null;
            _shadow.SetFishImage(image);
        }

        /// <summary>獲得後や購入後も出現中の魚の表示を更新する</summary>
        private void LateUpdate() => UpdateFishVisual();

        /// <summary>再利用する魚影の外観と範囲内の遊泳経路を準備する</summary>
        /// <param name="fixedPosition">初回の魚をスポット中央へ固定する場合はtrue</param>
        /// <example>各出現サイクルのフェードイン前に呼ぶ</example>
        private void PrepareShadow(bool fixedPosition)
        {
            // 同じインスタンスを再利用し、待機中はプロンプトと判定も無効にする
            if (_shadow == null)
            {
                _shadow = Instantiate(_shadowPrefab, transform);
                _currentTarget = _shadow.GetComponent<IInteractableTarget>();
                _shadow.gameObject.SetActive(false);
            }

            _targetProvider.SelectFish();

            bool isBig = Random.value < _bigProbability;
            Vector3 localPoint = new(
                Random.Range(-Mathf.Abs(_areaSize.x), Mathf.Abs(_areaSize.x)) * 0.5f,
                0f,
                Random.Range(-Mathf.Abs(_areaSize.y), Mathf.Abs(_areaSize.y)) * 0.5f);
            if (fixedPosition) localPoint = Vector3.zero;

            // 全範囲を遊泳に使い、初回の魚だけキャストまで中央で待機する
            _fixedPosition = fixedPosition;
            _returningToCenter = false;
            _distanceSinceRipple = 0f;
            _shadow.transform.position = transform.TransformPoint(localPoint) + Vector3.up * _surfaceOffset;
            _shadow.Configure(isBig ? _bigSprite : _smallSprite,
                (isBig ? _bigWidth : _smallWidth) * (_targetProvider.IsSpecialSpot ? 10f : 1f), _aspectCorrection,
                Random.Range(Mathf.Min(_headingRange.x, _headingRange.y), Mathf.Max(_headingRange.x, _headingRange.y)));
            UpdateFishVisual();
            _movementTarget = PickSwimTarget();
        }

        /// <summary>抽選した秒数だけゲーム時間で待機する</summary>
        /// <param name="range">待機秒数の上下限</param>
        /// <param name="minimum">許容する最小秒数</param>
        /// <param name="cancellationToken">無効化時の中断に使用するトークン</param>
        /// <returns>待機完了を表す処理</returns>
        /// <example>await WaitAsync(_respawnDelay, 0.01f, cancellationToken)</example>
        private static UniTask WaitAsync(Vector2 range, float minimum, CancellationToken cancellationToken)
        {
            return UniTask.Delay(System.TimeSpan.FromSeconds(SampleSeconds(range, minimum)),
                cancellationToken: cancellationToken);
        }

        /// <summary>上下限の逆転や負数を補正して待機秒数を抽選する</summary>
        /// <param name="range">最小値と最大値の組</param>
        /// <param name="minimum">許容する最小秒数</param>
        /// <returns>補正後の範囲内の秒数</returns>
        /// <example>SampleSeconds(_visibleDuration, 0.01f)で表示時間を取得する</example>
        private static float SampleSeconds(Vector2 range, float minimum)
        {
            float lower = Mathf.Max(minimum, Mathf.Min(range.x, range.y));
            float upper = Mathf.Max(lower, Mathf.Max(range.x, range.y));
            return Random.Range(lower, upper);
        }

        /// <summary>待機処理を停止し、魚影と子の接近判定を非表示にする</summary>
        /// <example>シーン切り替えやスポットの無効化時に呼ばれる</example>
        private void OnDisable()
        {
            // 再有効化後に以前の待機や購読が動作しないよう終了する
            _movementSubscription?.Dispose();
            _movementSubscription = null;
            _spawnCancellation?.Cancel();
            _spawnCancellation?.Dispose();
            _spawnCancellation = null;

            _isMoving = false;
            _returningToCenter = false;
            _isAvailable = false;
            _isReserved = false;
            _isShadowReserved = false;
            _reservationVersion++;
            if (_shadow != null) _shadow.gameObject.SetActive(false);
        }

        /// <summary>チュートリアル進行段階の購読を解放する</summary>
        /// <example>釣り場シーンを破棄するときにUnityが呼ぶ</example>
        private void OnDestroy()
        {
            _tutorialStepSubscription?.Dispose();
            _tutorialStepSubscription = null;
            if (_targetProvider != null)
            {
                _targetProvider.FishChanged -= UpdateFishVisual;
                _targetProvider.SelectionLocked = null;
            }
        }

        /// <summary>選択中のスポットの出現範囲をSceneビューに表示する</summary>
        /// <example>岸から届く範囲に収まるよう水色の枠を配置する</example>
        private void OnDrawGizmosSelected()
        {
            Matrix4x4 previousMatrix = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(Mathf.Abs(_areaSize.x), 0.02f, Mathf.Abs(_areaSize.y)));
            Gizmos.matrix = previousMatrix;
        }
    }
}
