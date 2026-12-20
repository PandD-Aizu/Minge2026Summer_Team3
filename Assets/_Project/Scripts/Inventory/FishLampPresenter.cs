using System.Collections.Generic;
using Controller;
using SaveSettings;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Unity;
using _Project.Scripts.Data;
using _Project.Scripts.Core;
using AutoNets.Visual;

namespace InventoryData
{
    /// <summary>設置灯ごとの魚影と最寄りの回収操作を管理する</summary>
    public sealed class FishLampPresenter : IStartable, ITickable, System.IDisposable
    {
        private sealed class LampView
        {
            public GameObject Root;
            public Vector3 Position;
            public Vector3 Water;
            public FishLampCountTag Tag;
            public Transform Illustration;
            public readonly List<GameObject> Fish = new();
        }

        private readonly FishLampService _lamp;
        private readonly PlayerInputReader _player;
        private readonly GameSaveCoordinator _save;
        private readonly GameProgress _progress;
        private readonly ClockController _clock;
        private readonly EconomyAssets _assets;
        private readonly List<LampView> _views = new();
        private Canvas _tagCanvas;
        private Material _glow;
        private Material _silhouette;
        private Mesh _fishMesh;
        private GameObject _preview;
        private SpriteRenderer _previewSprite;
        private GameObject _placementGuide;

        /// <summary>共有状態と回収先を受け取る</summary>
        public FishLampPresenter(FishLampService lamp, PlayerInputReader player, GameSaveCoordinator save,
            GameProgress progress, ClockController clock, EconomyAssets assets)
        {
            _lamp = lamp;
            _player = player;
            _save = save;
            _progress = progress;
            _clock = clock;
            _assets = assets;
        }

        /// <summary>釣り場の寿命に合わせて表示と入力を接続する</summary>
        public void Start()
        {
            if (_assets.FishLampCountTag != null)
            {
                var root = new GameObject("FishLampLabelHud", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
                SceneManager.MoveGameObjectToScene(root, _player.gameObject.scene);
                _tagCanvas = root.GetComponent<Canvas>();
                _tagCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _tagCanvas.sortingOrder = -1;
                var scaler = root.GetComponent<UnityEngine.UI.CanvasScaler>();
                scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }
            _lamp.Changed += Refresh;
            _player.SetFishLampInteraction(CollectNearby);
            Refresh();
        }

        /// <summary>保存状態に合わせて各灯りと魚影を更新する</summary>
        private void Refresh()
        {
            var states = _lamp.CaptureAll();
            while (_views.Count > states.Count)
            {
                int last = _views.Count - 1;
                if (_views[last].Tag != null) Object.Destroy(_views[last].Tag.gameObject);
                Object.Destroy(_views[last].Root);
                _views.RemoveAt(last);
            }

            for (int i = 0; i < states.Count; i++)
            {
                var state = states[i];
                var position = new Vector3(state.position[0], state.position[1], state.position[2]);
                if (i < _views.Count && (_views[i].Position - position).sqrMagnitude > 0.001f)
                {
                    for (int j = _views.Count - 1; j >= i; j--)
                    {
                        if (_views[j].Tag != null) Object.Destroy(_views[j].Tag.gameObject);
                        Object.Destroy(_views[j].Root);
                        _views.RemoveAt(j);
                    }
                }
                if (i == _views.Count)
                {
                    if (_assets.FishLampPrefab == null) return;
                    EnsureResources();
                    var view = new LampView();
                    view.Position = new Vector3(state.position[0], state.position[1], state.position[2]);
                    view.Water = new Vector3(state.waterPosition[0], state.waterPosition[1], state.waterPosition[2]);
                    view.Root = Object.Instantiate(_assets.FishLampPrefab);
                    view.Root.name = "集魚灯";
                    SceneManager.MoveGameObjectToScene(view.Root, _player.gameObject.scene);
                    view.Root.transform.SetPositionAndRotation(view.Position, Quaternion.Euler(0, state.yaw, 0));
                    view.Illustration = view.Root.transform.Find("松明の絵");
                    if (_tagCanvas != null)
                    {
                        view.Tag = Object.Instantiate(_assets.FishLampCountTag, _tagCanvas.transform, false)
                            .GetComponent<FishLampCountTag>();
                        view.Tag.gameObject.SetActive(false);
                    }
                    CreateRing(view);
                    _views.Add(view);
                }

                var current = _views[i];
                if (current.Tag != null) current.Tag.SetCount(state.fishIds.Count);
                while (current.Fish.Count > state.fishIds.Count)
                {
                    int last = current.Fish.Count - 1;
                    Object.Destroy(current.Fish[last]);
                    current.Fish.RemoveAt(last);
                }

                while (current.Fish.Count < state.fishIds.Count)
                {
                    var fish = new GameObject("集まった魚", typeof(MeshFilter), typeof(MeshRenderer));
                    fish.transform.SetParent(current.Root.transform, true);
                    fish.GetComponent<MeshFilter>().sharedMesh = _fishMesh;
                    fish.GetComponent<MeshRenderer>().sharedMaterial = _silhouette;
                    fish.transform.position = current.Water;
                    current.Fish.Add(fish);
                }
            }
        }

        /// <summary>共有描画資源を必要になった時点で作る</summary>
        private void EnsureResources()
        {
            if (_glow != null) return;
            _glow = MakeMaterial(new Color(1f, 0.53f, 0.13f));
            _silhouette = MakeMaterial(new Color(0.55f, 0.31f, 0.12f));
            _fishMesh = MakeFishMesh();
        }

        /// <summary>水面に集魚範囲を表示する</summary>
        private void CreateRing(LampView view)
        {
            var ring = new GameObject("集魚範囲", typeof(LineRenderer)).GetComponent<LineRenderer>();
            ring.transform.SetParent(view.Root.transform, true);
            ring.useWorldSpace = true;
            ring.loop = true;
            ring.positionCount = 48;
            ring.widthMultiplier = 0.045f;
            ring.sharedMaterial = _glow;
            for (int i = 0; i < 48; i++)
            {
                float angle = i * Mathf.PI * 2f / 48;
                ring.SetPosition(i, view.Water + new Vector3(Mathf.Cos(angle), 0.04f, Mathf.Sin(angle)) * 1.2f);
            }
        }

        /// <summary>操作対象を最寄りの灯りに絞る</summary>
        /// <returns>操作距離内の灯りの番号、なければ-1</returns>
        private int Nearby()
        {
            int index = -1;
            float best = 2.5f * 2.5f;
            for (int i = 0; i < _views.Count; i++)
            {
                float distance = (_player.transform.position - _views[i].Position).sqrMagnitude;
                if (distance <= best) { best = distance; index = i; }
            }
            return index;
        }

        /// <summary>回収案内と水面の魚影を更新する</summary>
        public void Tick()
        {
            UpdatePlacementPreview();
            int nearby = !_clock.IsPaused && !_player.IsMenuOpen && !_player.IsGameplayInputBlocked && !_lamp.Armed ? Nearby() : -1;
            var camera = Camera.main;
            for (int i = 0; i < _views.Count; i++)
            {
                var view = _views[i];
                if (view.Tag != null)
                {
                    if (i == nearby && _tagCanvas != null)
                        view.Tag.Place(camera, (RectTransform)_tagCanvas.transform, view.Position + Vector3.up * 1.8f);
                    else view.Tag.gameObject.SetActive(false);
                }
                if (view.Illustration != null && camera != null)
                {
                    var forward = camera.transform.forward;
                    forward.y = 0f;
                    if (forward.sqrMagnitude > 0.001f)
                        view.Illustration.rotation = Quaternion.LookRotation(forward, Vector3.up);
                }
            }
            if (_clock.IsPaused || _player.IsMenuOpen || _player.IsGameplayInputBlocked) return;
            float time = _progress.GameSeconds.CurrentValue / 60f;
            foreach (var view in _views)
            {
                for (int i = 0; i < view.Fish.Count; i++)
                {
                    float angle = time * 0.7f + i * 2.1f;
                    var target = view.Water + new Vector3(Mathf.Cos(angle), 0.06f, Mathf.Sin(angle)) * (0.8f + i * 0.35f);
                    var tr = view.Fish[i].transform;
                    Vector3 direction = target - tr.position;
                    if (direction.sqrMagnitude > 0.001f) tr.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                    tr.position = Vector3.MoveTowards(tr.position, target, Time.deltaTime * 1.8f);
                }
            }
        }

        /// <summary>装備中は足元に設置予定の絵と操作案内を出す</summary>
        private void UpdatePlacementPreview()
        {
            if (!_lamp.Armed)
            {
                if (_preview != null) _preview.SetActive(false);
                if (_placementGuide != null) _placementGuide.SetActive(false);
                return;
            }

            if (_preview == null)
            {
                var sprite = _assets.FishLampPrefab != null
                    ? _assets.FishLampPrefab.GetComponentInChildren<SpriteRenderer>(true) : null;
                if (sprite == null) return;
                _preview = new GameObject("集魚灯の設置予告", typeof(SpriteRenderer));
                SceneManager.MoveGameObjectToScene(_preview, _player.gameObject.scene);
                _previewSprite = _preview.GetComponent<SpriteRenderer>();
                _previewSprite.sprite = sprite.sprite;
                _previewSprite.color = new Color(1f, 1f, 1f, 0.55f);
                _preview.transform.localScale = Vector3.one * (1.6f / sprite.sprite.bounds.size.y);
                _placementGuide = new GameObject("集魚灯の設置案内", typeof(Canvas));
                SceneManager.MoveGameObjectToScene(_placementGuide, _player.gameObject.scene);
                _placementGuide.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var text = new GameObject("案内", typeof(RectTransform), typeof(TextMeshProUGUI));
                text.transform.SetParent(_placementGuide.transform, false);
                var label = text.GetComponent<TextMeshProUGUI>();
                label.font = _assets.Font;
                label.fontSize = 28;
                label.alignment = TextAlignmentOptions.Center;
                label.text = "[J] 集魚灯を足元に設置";
                label.raycastTarget = false;
                label.rectTransform.anchorMin = new Vector2(0.25f, 0.12f);
                label.rectTransform.anchorMax = new Vector2(0.75f, 0.19f);
                label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            }

            var controller = _player.GetComponent<CharacterController>();
            Pose ground = default;
            bool valid = !_player.IsMenuOpen && !_player.IsGameplayInputBlocked
                && controller != null && controller.isGrounded
                && StagePlacements.TryGetGroundPose(controller, out ground)
                && _lamp.IsPositionAvailable(ground.position);
            _preview.SetActive(valid);
            _placementGuide.SetActive(valid);
            if (!valid) return;
            _preview.transform.position = ground.position + Vector3.up * 0.8f;
            var camera = Camera.main;
            if (camera != null)
            {
                var forward = camera.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude > 0.001f)
                    _preview.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            }
        }

        /// <summary>最寄りの灯りだけから魚を回収する</summary>
        /// <returns>回収操作として入力を消費した場合true</returns>
        private bool CollectNearby()
        {
            int index = Nearby();
            if (index < 0 || _views[index].Fish.Count == 0) return false;
            _save.TryCollectFishLamp(index);
            return true;
        }

        /// <summary>発光表示用のマテリアルを作る</summary>
        private static Material MakeMaterial(Color color)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            material.SetInt("_Cull", 0);
            return material;
        }

        /// <summary>水面に平行な魚の輪郭を作る</summary>
        private static Mesh MakeFishMesh()
        {
            var mesh = new Mesh { name = "集魚灯の魚影" };
            mesh.vertices = new[]
            {
                new Vector3(0,0,0.5f), new Vector3(-0.22f,0,0.12f), new Vector3(-0.14f,0,-0.25f),
                new Vector3(0,0,-0.32f), new Vector3(0.14f,0,-0.25f), new Vector3(0.22f,0,0.12f),
                new Vector3(-0.22f,0,-0.55f), new Vector3(0.22f,0,-0.55f)
            };
            mesh.triangles = new[] { 0,1,5, 1,2,4, 1,4,5, 2,3,4, 3,6,7 };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>購読と実行時の描画資源を解放する</summary>
        public void Dispose()
        {
            _lamp.Changed -= Refresh;
            if (_player != null) _player.SetFishLampInteraction(null);
            foreach (var view in _views)
            {
                if (view.Tag != null) Object.Destroy(view.Tag.gameObject);
                if (view.Root != null) Object.Destroy(view.Root);
            }
            if (_glow != null) Object.Destroy(_glow);
            if (_silhouette != null) Object.Destroy(_silhouette);
            if (_fishMesh != null) Object.Destroy(_fishMesh);
            if (_preview != null) Object.Destroy(_preview);
            if (_placementGuide != null) Object.Destroy(_placementGuide);
            if (_tagCanvas != null) Object.Destroy(_tagCanvas.gameObject);
            _views.Clear();
        }
    }
}
