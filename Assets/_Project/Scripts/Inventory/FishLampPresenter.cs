using System.Collections.Generic;
using Controller;
using SaveSettings;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Unity;
using _Project.Scripts.Data;
using _Project.Scripts.Core;

namespace InventoryData
{
    /// <summary>釣り場に保存済みの灯りと魚影を表示し、近くの回収操作を受け付ける</summary>
    public sealed class FishLampPresenter : IStartable, ITickable, System.IDisposable
    {
        private readonly FishLampService _lamp;
        private readonly PlayerInputReader _player;
        private readonly GameSaveCoordinator _save;
        private readonly GameProgress _progress;
        private readonly ClockController _clock;
        private readonly EconomyAssets _assets;
        private readonly List<GameObject> _fish = new();
        private GameObject _root;
        private GameObject _prompt;
        private TextMeshProUGUI _label;
        private Material _glow;
        private Material _silhouette;
        private Mesh _fishMesh;
        private Vector3 _position;
        private Vector3 _water;
        private string _message;
        private float _messageUntil;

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

        /// <summary>釣り場の寿命に合わせて設置状態と入力を接続する</summary>
        public void Start()
        {
            _lamp.Changed += Refresh;
            _player.SetFishLampInteraction(CollectNearby);
            Refresh();
        }

        /// <summary>保存された姿勢と匹数から灯りの表示を更新する</summary>
        private void Refresh()
        {
            var state = _lamp.Capture();
            if (state == null) { ClearDisplay(); return; }
            var position = new Vector3(state.position[0], state.position[1], state.position[2]);
            if (_root != null && Vector3.Distance(position, _position) > 0.01f) ClearDisplay();
            if (_root == null)
            {
                _position = new Vector3(state.position[0], state.position[1], state.position[2]);
                _water = new Vector3(state.waterPosition[0], state.waterPosition[1], state.waterPosition[2]);
                if (_assets.FishLampPrefab == null) { Debug.LogError("集魚灯のプレハブが未設定"); return; }
                _root = Object.Instantiate(_assets.FishLampPrefab);
                _root.name = "集魚灯";
                SceneManager.MoveGameObjectToScene(_root, _player.gameObject.scene);
                _root.transform.SetPositionAndRotation(_position, Quaternion.Euler(0, state.yaw, 0));
                _glow = MakeMaterial(new Color(0.15f, 1f, 0.83f));
                _silhouette = MakeMaterial(new Color(0.12f, 0.53f, 0.56f));
                var ring = new GameObject("集魚範囲", typeof(LineRenderer)).GetComponent<LineRenderer>();
                ring.transform.SetParent(_root.transform, true);
                ring.useWorldSpace = true;
                ring.loop = true;
                ring.positionCount = 48;
                ring.widthMultiplier = 0.045f;
                ring.sharedMaterial = _glow;
                for (int i = 0; i < 48; i++)
                {
                    float angle = i * Mathf.PI * 2f / 48;
                    ring.SetPosition(i, _water + new Vector3(Mathf.Cos(angle), 0.04f, Mathf.Sin(angle)) * 1.2f);
                }
                _fishMesh = MakeFishMesh();
                CreatePrompt();
            }

            while (_fish.Count > state.fishIds.Count)
            {
                int last = _fish.Count - 1;
                Object.Destroy(_fish[last]);
                _fish.RemoveAt(last);
            }
            while (_fish.Count < state.fishIds.Count)
            {
                var fish = new GameObject("集まった魚", typeof(MeshFilter), typeof(MeshRenderer));
                fish.transform.SetParent(_root.transform, true);
                // 時計が停止中でも復元した魚影を別々の位置に表示する
                int index = _fish.Count;
                float angle = index * Mathf.PI * 2f / FishLampService.Capacity;
                fish.transform.position = _water + new Vector3(Mathf.Cos(angle), 0.06f, Mathf.Sin(angle)) * (0.8f + index * 0.35f);
                fish.transform.rotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle)));
                fish.GetComponent<MeshFilter>().sharedMesh = _fishMesh;
                fish.GetComponent<MeshRenderer>().sharedMaterial = _silhouette;
                _fish.Add(fish);
            }
        }

        /// <summary>灯りの近くで未回収数を示し、魚影を水面で動かす</summary>
        public void Tick()
        {
            if (_root == null) return;
            bool nearby = Vector3.Distance(_player.transform.position, _position) <= 2.5f;
            bool message = Time.unscaledTime < _messageUntil;
            _prompt.SetActive(nearby || message);
            _label.text = message ? _message : _lamp.Count > 0
                ? $"J：魚を回収する（{_lamp.Count}匹）" : "魚が集まるのを待っている";
            if (_clock.IsPaused || _player.IsMenuOpen || _player.IsGameplayInputBlocked) return;
            float time = _progress.GameSeconds.CurrentValue / 60f;
            for (int i = 0; i < _fish.Count; i++)
            {
                float angle = time * 0.7f + i * 2.1f;
                var target = _water + new Vector3(Mathf.Cos(angle), 0.06f, Mathf.Sin(angle)) * (0.8f + i * 0.35f);
                var tr = _fish[i].transform;
                Vector3 direction = target - tr.position;
                if (direction.sqrMagnitude > 0.001f)
                    tr.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                tr.position = Vector3.MoveTowards(tr.position, target, Time.deltaTime * 1.8f);
            }
        }

        /// <summary>近距離の回収を優先し、同じ入力で釣りが始まるのを防ぐ</summary>
        /// <returns>回収操作として入力を消費した場合true</returns>
        private bool CollectNearby()
        {
            if (_root == null || _lamp.Count == 0 || Vector3.Distance(_player.transform.position, _position) > 2.5f) return false;
            int count = _lamp.Count;
            if (_save.TryCollectFishLamp())
            {
                _message = $"魚を{count}匹回収した";
                _messageUntil = Time.unscaledTime + 3f;
            }
            return true;
        }

        /// <summary>発光表示に使う実行時マテリアルを作る</summary>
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

        /// <summary>既存フォントで近距離の回収案内を表示する</summary>
        private void CreatePrompt()
        {
            _prompt = new GameObject("集魚灯の回収案内", typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            _prompt.transform.SetParent(_root.transform, false);
            var canvas = _prompt.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30;
            var text = new GameObject("案内", typeof(RectTransform), typeof(TextMeshProUGUI));
            text.transform.SetParent(_prompt.transform, false);
            _label = text.GetComponent<TextMeshProUGUI>();
            _label.font = _assets.Font;
            _label.fontSize = 28;
            _label.alignment = TextAlignmentOptions.Center;
            _label.raycastTarget = false;
            var rect = _label.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.2f);
            rect.sizeDelta = new Vector2(480, 60);
            _prompt.SetActive(false);
        }

        /// <summary>シーンの表示と実行時に作った描画資源を解放する</summary>
        private void ClearDisplay()
        {
            if (_root != null) Object.Destroy(_root);
            if (_glow != null) Object.Destroy(_glow);
            if (_silhouette != null) Object.Destroy(_silhouette);
            if (_fishMesh != null) Object.Destroy(_fishMesh);
            _root = null;
            _prompt = null;
            _fish.Clear();
        }

        /// <summary>共有状態への購読と入力の優先処理を解除する</summary>
        public void Dispose()
        {
            _lamp.Changed -= Refresh;
            if (_player != null) _player.SetFishLampInteraction(null);
            ClearDisplay();
        }
    }
}
