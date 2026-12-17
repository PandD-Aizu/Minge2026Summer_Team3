using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace AutoNets.Visual
{
    /// <summary>杭・浮きロープ・網・浮きで自動網の見た目を組み立て、待機と捕獲の動きを付ける</summary>
    /// <remarks>Prefabのルートは水面の高さに置く前提 Editorの組み立てとランタイムの不足補完の両方で同じ構築処理を使う</remarks>
    [DisallowMultipleComponent]
    public sealed class AutoNetRig : MonoBehaviour
    {
        private const int Columns = 12;
        private const int Rows = 6;
        private const string BuiltRootName = "Rig";

        [Header("形状")]
        [SerializeField, Min(1f), Tooltip("左右の杭の間隔")] private float _span = 3.2f;
        [SerializeField, Min(0.5f), Tooltip("水面から杭の先端までの高さ")] private float _postHeight = 1.7f;
        [SerializeField, Min(0f), Tooltip("網の上端の水面からの高さ　夜でも網だと分かるよう水面より上にも張る")] private float _netAbove = 1.25f;
        [SerializeField, Min(0.2f), Tooltip("網の水中の深さ")] private float _netDepth = 1.4f;
        [SerializeField, Min(2)] private int _buoyCount = 4;

        [Header("材質")]
        [SerializeField] private Material _woodMaterial;
        [SerializeField] private Material _ropeMaterial;
        [SerializeField] private Material _netMaterial;
        [SerializeField] private Material _buoyMaterial;
        [SerializeField] private Material _buoyCapMaterial;
        [SerializeField] private Material _shadowMaterial;
        [SerializeField] private Material _splashMaterial;
        [SerializeField] private TMP_FontAsset _font;

        private readonly List<Transform> _buoys = new();
        private readonly List<float> _buoyDip = new();
        private readonly List<Transform> _shadows = new();
        private Transform _root;
        private LineRenderer _rope;
        private Mesh _netMesh;
        private Vector3[] _netRest;
        private Vector3[] _netWork;
        private ParticleSystem _splash;
        private AutoNetLabelHud.Tag _tag;
        private float _shake;
        private float _phase;
        private int _storedCount;
        private float _labelPulse;
        private bool _promptVisible;
        private Camera _camera;

        public float Span => _span;
        public TMP_FontAsset Font => _font;

        /// <summary>Editorの組み立てで使う材質とフォントをまとめて設定する</summary>
        /// <param name="wood">杭と横木</param><param name="rope">浮きロープ</param><param name="net">網目のテクスチャ付き材質</param>
        /// <param name="buoy">浮きの胴体</param><param name="cap">浮きの白帯</param><param name="shadow">網の中の魚影</param>
        /// <param name="splash">水しぶきの粒子</param><param name="font">頭上の札の日本語フォント</param>
        /// <example>AutoNetVisualBuilderがPrefab生成時に呼ぶ</example>
        public void Configure(Material wood, Material rope, Material net, Material buoy, Material cap,
            Material shadow, Material splash, TMP_FontAsset font)
        {
            _woodMaterial = wood;
            _ropeMaterial = rope;
            _netMaterial = net;
            _buoyMaterial = buoy;
            _buoyCapMaterial = cap;
            _shadowMaterial = shadow;
            _splashMaterial = splash;
            _font = font;
        }

        /// <summary>既存の組み立て結果を破棄して子オブジェクトを作り直す</summary>
        /// <example>Prefabの見た目を更新したいときにEditorから呼ぶ</example>
        public void Rebuild()
        {
            var old = transform.Find(BuiltRootName);
            if (old != null)
            {
                if (Application.isPlaying) Destroy(old.gameObject);
                else DestroyImmediate(old.gameObject);
            }
            Build();
        }

        /// <summary>Prefabに組み立て済みの子があれば参照を拾い、無ければ作る</summary>
        /// <example>Unityが生成直後に呼ぶ</example>
        private void Awake()
        {
            _phase = Random.value * 10f;
            if (!Bind()) Build();
        }

        /// <summary>カメラを取得し、頭上の札を作って現在の状態を反映する</summary>
        /// <example>Unityが最初のフレームの前に呼ぶ</example>
        private void Start()
        {
            _camera = Camera.main;

            // 札は画面空間のUIとしてシーンごとのCanvasに作る
            _tag = AutoNetLabelHud.Get(gameObject.scene, _font).CreateTag();
            SetStoredCount(_storedCount);
            SetPromptVisible(_promptVisible);
        }

        /// <summary>網と一緒に札も片付ける</summary>
        /// <example>Unityが破棄時に呼ぶ</example>
        private void OnDestroy()
        {
            _tag?.Dispose();
            _tag = null;
        }

        /// <summary>網の中にいる魚の総数を魚影と頭上の札へ反映する</summary>
        /// <param name="count">網の中の魚の総数</param>
        /// <example>AutoNetView.SetStoredFishから呼ぶ</example>
        public void SetStoredCount(int count)
        {
            _storedCount = Mathf.Max(0, count);

            // 0匹のときは札の数の行を隠し、溜まっていることを一目で分かるようにする
            _tag?.SetCount(_storedCount);

            // 魚影は最大5つまで表示し、それ以上は数字に任せる
            for (int i = 0; i < _shadows.Count; i++) _shadows[i].gameObject.SetActive(i < Mathf.Min(_storedCount, 5));
        }

        /// <summary>網に魚がかかった瞬間の演出を再生する</summary>
        /// <param name="tint">しぶきの色、異形魚は紫寄りにする</param>
        /// <example>AutoNetView.PlayCatchから呼ぶ</example>
        public void PlayCatch(Color tint)
        {
            // 中央寄りの浮きを沈め、網全体を揺らす
            if (_buoys.Count > 0)
            {
                int center = Random.Range(1, Mathf.Max(2, _buoys.Count - 1));
                _buoyDip[center] = 1f;
                if (center > 0) _buoyDip[center - 1] = Mathf.Max(_buoyDip[center - 1], 0.45f);
                if (center + 1 < _buoys.Count) _buoyDip[center + 1] = Mathf.Max(_buoyDip[center + 1], 0.45f);
            }
            _shake = 1f;
            _labelPulse = 1f;

            // 水面から小さな王冠状のしぶきを出す
            if (_splash == null) return;
            var main = _splash.main;
            main.startColor = new ParticleSystem.MinMaxGradient(tint, Color.white);
            _splash.transform.localPosition = new Vector3(Random.Range(-0.35f, 0.35f) * _span, 0.02f, 0f);
            _splash.Emit(28);
        }

        /// <summary>回収時に網を持ち上げるような大きめの揺れとしぶきを出す</summary>
        /// <example>AutoNetView.PlayCollectedから呼ぶ</example>
        public void PlayCollected()
        {
            _shake = 1.6f;
            for (int i = 0; i < _buoyDip.Count; i++) _buoyDip[i] = -0.6f;
            if (_splash != null)
            {
                var main = _splash.main;
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 0.9f, 1f), Color.white);
                _splash.transform.localPosition = new Vector3(0f, 0.02f, 0f);
                _splash.Emit(60);
            }
            SetStoredCount(0);
        }

        /// <summary>回収できる距離にいるときだけ操作案内を出す</summary>
        /// <param name="visible">trueで「回収する」を表示</param>
        /// <example>AutoNetView.SetPromptVisibleから呼ぶ</example>
        public void SetPromptVisible(bool visible)
        {
            // 生成直後にStartより先に呼ばれても、最後に指定された状態を保つ
            _promptVisible = visible;
            _tag?.SetPromptVisible(visible);
        }

        /// <summary>浮き・網・ラベルを毎フレーム動かす</summary>
        /// <example>Unityが毎フレーム呼ぶ</example>
        private void LateUpdate()
        {
            if (_root == null) return;
            float time = Time.time + _phase;
            float delta = Time.deltaTime;

            // 浮きは波で揺れ、捕獲時は沈んでからばねのように戻る
            for (int i = 0; i < _buoys.Count; i++)
            {
                _buoyDip[i] = Mathf.MoveTowards(_buoyDip[i], 0f, delta * 1.6f);
                float bob = Mathf.Sin(time * 1.7f + i * 1.3f) * 0.035f;
                float dip = _buoyDip[i] > 0f ? -_buoyDip[i] * 0.22f * Mathf.Abs(Mathf.Cos(_buoyDip[i] * 6f))
                    : -_buoyDip[i] * 0.12f * Mathf.Sin(-_buoyDip[i] * 9f);
                var position = _buoys[i].localPosition;
                position.y = bob + dip;
                _buoys[i].localPosition = position;
                _buoys[i].localRotation = Quaternion.Euler(Mathf.Sin(time * 1.3f + i) * 6f, 0f, Mathf.Cos(time * 1.1f + i) * 6f);
            }

            UpdateRope();
            UpdateNet(time, delta);
            UpdateShadows(time);
            UpdateTag(delta);
        }

        /// <summary>浮きを通るように浮きロープの頂点を並べる</summary>
        /// <example>LateUpdateから毎フレーム呼ぶ</example>
        private void UpdateRope()
        {
            if (_rope == null) return;
            float half = _span * 0.5f;
            _rope.positionCount = _buoys.Count + 2;
            _rope.SetPosition(0, new Vector3(-half, _postHeight * 0.55f, 0f));
            for (int i = 0; i < _buoys.Count; i++)
                _rope.SetPosition(i + 1, _buoys[i].localPosition + Vector3.up * 0.06f);
            _rope.SetPosition(_buoys.Count + 1, new Vector3(half, _postHeight * 0.55f, 0f));
        }

        /// <summary>網の頂点を潮の流れで揺らし、捕獲時は大きく波打たせる</summary>
        /// <param name="time">位相込みの時刻</param><param name="delta">経過秒</param>
        /// <example>LateUpdateから毎フレーム呼ぶ</example>
        private void UpdateNet(float time, float delta)
        {
            if (_netMesh == null) return;
            _shake = Mathf.MoveTowards(_shake, 0f, delta * 0.9f);
            for (int i = 0; i < _netRest.Length; i++)
            {
                var rest = _netRest[i];
                float depth = Mathf.Clamp01(-rest.y / _netDepth);
                float sway = Mathf.Sin(time * 0.9f + rest.x * 1.4f) * 0.08f * depth;
                float ripple = Mathf.Sin(time * 11f - rest.x * 3f) * 0.1f * _shake * (0.3f + depth);
                _netWork[i] = rest + new Vector3(0f, ripple * 0.5f, sway + ripple);
            }
            _netMesh.vertices = _netWork;
            _netMesh.RecalculateBounds();
        }

        /// <summary>網の中の魚影をゆっくり泳がせる</summary>
        /// <param name="time">位相込みの時刻</param>
        /// <example>LateUpdateから毎フレーム呼ぶ</example>
        private void UpdateShadows(float time)
        {
            for (int i = 0; i < _shadows.Count; i++)
            {
                if (!_shadows[i].gameObject.activeSelf) continue;
                float t = time * (0.35f + i * 0.07f) + i * 2.1f;
                _shadows[i].localPosition = new Vector3(Mathf.Sin(t) * _span * 0.32f, -0.45f - (i % 3) * 0.25f, 0.15f + Mathf.Cos(t * 1.3f) * 0.12f);
                _shadows[i].localRotation = Quaternion.Euler(90f, Mathf.Cos(t) > 0f ? 0f : 180f, 0f);
            }
        }

        /// <summary>頭上の札を網の真上へ置き、捕獲時に一瞬大きくする</summary>
        /// <param name="delta">経過秒</param>
        /// <example>LateUpdateから毎フレーム呼ぶ</example>
        private void UpdateTag(float delta)
        {
            if (_tag == null) return;
            if (_camera == null) _camera = Camera.main;
            _labelPulse = Mathf.MoveTowards(_labelPulse, 0f, delta * 2.5f);
            _tag.Place(_camera, transform.TransformPoint(new Vector3(0f, _postHeight + 0.45f, 0f)), _labelPulse);
        }

        /// <summary>組み立て済みの子オブジェクトから参照を拾う</summary>
        /// <returns>必要な子が揃っていればtrue</returns>
        /// <example>Prefabに焼き込んだ見た目をそのまま使うときにAwakeから呼ぶ</example>
        private bool Bind()
        {
            _root = transform.Find(BuiltRootName);
            if (_root == null) return false;
            _buoys.Clear();
            _buoyDip.Clear();
            _shadows.Clear();
            foreach (Transform child in _root)
            {
                if (child.name.StartsWith("Buoy")) { _buoys.Add(child); _buoyDip.Add(0f); }
                else if (child.name.StartsWith("FishShadow")) _shadows.Add(child);
            }
            _rope = _root.Find("FloatRope")?.GetComponent<LineRenderer>();
            _splash = _root.Find("Splash")?.GetComponent<ParticleSystem>();
            var net = _root.Find("Net")?.GetComponent<MeshFilter>();
            if (net == null || _rope == null) return false;

            // Prefab内の共有メッシュを書き換えないよう、インスタンスごとに複製する
            _netMesh = Instantiate(net.sharedMesh);
            net.sharedMesh = _netMesh;
            _netRest = _netMesh.vertices;
            _netWork = new Vector3[_netRest.Length];
            return true;
        }

        /// <summary>子オブジェクト一式を生成する</summary>
        /// <example>Editorの組み立て、またはランタイムで子が無いときに呼ぶ</example>
        private void Build()
        {
            _root = new GameObject(BuiltRootName).transform;
            _root.SetParent(transform, false);
            float half = _span * 0.5f;

            // 杭と、杭同士を結ぶ横木
            CreatePost("PostLeft", new Vector3(-half, 0f, 0f));
            CreatePost("PostRight", new Vector3(half, 0f, 0f));
            var beam = CreatePrimitive("Beam", PrimitiveType.Cube, _woodMaterial);
            beam.localPosition = new Vector3(0f, _postHeight - 0.08f, 0f);
            beam.localScale = new Vector3(_span + 0.2f, 0.1f, 0.1f);

            // 浮き　赤い胴体に白い帯を乗せる　既存の釣りの浮きと同じ配色
            for (int i = 0; i < _buoyCount; i++)
            {
                float t = (i + 1f) / (_buoyCount + 1f);
                var buoy = CreatePrimitive("Buoy" + i, PrimitiveType.Sphere, _buoyMaterial);
                buoy.localPosition = new Vector3(Mathf.Lerp(-half, half, t), 0f, 0f);
                buoy.localScale = new Vector3(0.28f, 0.22f, 0.28f);
                var cap = CreatePrimitive("Cap", PrimitiveType.Cylinder, _buoyCapMaterial);
                cap.SetParent(buoy, false);
                cap.localPosition = new Vector3(0f, 0.55f, 0f);
                cap.localScale = new Vector3(0.55f, 0.18f, 0.55f);
            }

            // 浮きロープ
            var ropeObject = new GameObject("FloatRope", typeof(LineRenderer));
            ropeObject.transform.SetParent(_root, false);
            var rope = ropeObject.GetComponent<LineRenderer>();
            rope.useWorldSpace = false;
            rope.widthMultiplier = 0.05f;
            rope.numCapVertices = 2;
            rope.sharedMaterial = _ropeMaterial;
            rope.shadowCastingMode = ShadowCastingMode.Off;

            // 網　両面描画の網目テクスチャを貼った格子
            var netObject = new GameObject("Net", typeof(MeshFilter), typeof(MeshRenderer));
            netObject.transform.SetParent(_root, false);
            netObject.GetComponent<MeshFilter>().sharedMesh = CreateNetMesh();
            var netRenderer = netObject.GetComponent<MeshRenderer>();
            netRenderer.sharedMaterial = _netMaterial;
            netRenderer.shadowCastingMode = ShadowCastingMode.Off;

            // 網の中の魚影　水面下に暗い楕円を泳がせる
            for (int i = 0; i < 5; i++)
            {
                var shadow = CreatePrimitive("FishShadow" + i, PrimitiveType.Quad, _shadowMaterial);
                shadow.localScale = new Vector3(0.42f, 0.16f, 1f);
                shadow.gameObject.SetActive(false);
            }

            CreateSplash();
            Bind();
        }

        /// <summary>水面から突き出た木の杭を作る</summary>
        /// <param name="name">オブジェクト名</param><param name="position">水面上の根元位置</param>
        /// <example>Buildから左右2本分呼ぶ</example>
        private void CreatePost(string name, Vector3 position)
        {
            var post = CreatePrimitive(name, PrimitiveType.Cylinder, _woodMaterial);
            float height = _postHeight + 0.6f;
            post.localPosition = position + Vector3.up * (height * 0.5f - 0.6f);
            post.localScale = new Vector3(0.14f, height * 0.5f, 0.14f);
        }

        /// <summary>Colliderを外した基本形状を子として作る</summary>
        /// <param name="name">オブジェクト名</param><param name="type">形状</param><param name="material">材質</param>
        /// <returns>生成したTransform</returns>
        /// <example>CreatePrimitive("Beam", PrimitiveType.Cube, wood)</example>
        private Transform CreatePrimitive(string name, PrimitiveType type, Material material)
        {
            var primitive = GameObject.CreatePrimitive(type);
            primitive.name = name;
            var collider = primitive.GetComponent<Collider>();
            if (Application.isPlaying) Destroy(collider);
            else DestroyImmediate(collider);
            var renderer = primitive.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = type == PrimitiveType.Quad ? ShadowCastingMode.Off : ShadowCastingMode.On;
            primitive.transform.SetParent(_root, false);
            return primitive.transform;
        }

        /// <summary>横木の下から水中まで張り、下に行くほどすぼまる網の格子メッシュを作る</summary>
        /// <returns>UV付きの網メッシュ</returns>
        /// <example>Buildから一度だけ呼ぶ</example>
        private Mesh CreateNetMesh()
        {
            var mesh = new Mesh { name = "AutoNetMesh" };
            var vertices = new Vector3[(Columns + 1) * (Rows + 1)];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[Columns * Rows * 6];
            float half = _span * 0.5f;
            float height = _netAbove + _netDepth;
            for (int y = 0; y <= Rows; y++)
            for (int x = 0; x <= Columns; x++)
            {
                float u = x / (float)Columns;
                float v = y / (float)Rows;

                // 袋状に見えるよう、深い所ほど幅を狭めて手前へ膨らませる
                float width = Mathf.Lerp(1f, 0.72f, v * v);
                float belly = Mathf.Sin(u * Mathf.PI) * v * 0.35f;
                vertices[y * (Columns + 1) + x] = new Vector3(Mathf.Lerp(-half, half, u) * width * 0.94f, _netAbove - v * height, belly);
                uvs[y * (Columns + 1) + x] = new Vector2(u * _span * 2f, v * height * 2f);
            }
            int index = 0;
            for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns; x++)
            {
                int a = y * (Columns + 1) + x;
                int b = a + Columns + 1;
                triangles[index++] = a; triangles[index++] = b; triangles[index++] = a + 1;
                triangles[index++] = a + 1; triangles[index++] = b; triangles[index++] = b + 1;
            }
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>手動放出の水しぶき粒子を作る</summary>
        /// <example>Buildから一度だけ呼ぶ</example>
        private void CreateSplash()
        {
            var splashObject = new GameObject("Splash", typeof(ParticleSystem));
            splashObject.transform.SetParent(_root, false);
            var particles = splashObject.GetComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            // 上向きに飛んで重力で落ちる短い粒
            var main = particles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
            main.gravityModifier = 0.9f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 120;
            var emission = particles.emission;
            emission.enabled = false;
            var shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 28f;
            shape.radius = 0.12f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            // 寿命の最後に消える
            var color = particles.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;
            var renderer = splashObject.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _splashMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }
}
