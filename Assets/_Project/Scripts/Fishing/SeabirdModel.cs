using UnityEngine;

namespace _Project.Scripts.Fishing
{
    /// <summary>海鳥の仮モデルと羽ばたきを表示する</summary>
    public sealed class SeabirdModel : MonoBehaviour
    {
        private Transform _left, _right, _cargo;
        private Quaternion _leftRest, _rightRest;
        private Vector3 _leftAxis = Vector3.forward, _rightAxis = Vector3.forward;

        /// <summary>差し替え用モデルまたはプリミティブで一羽を作る</summary>
        public static SeabirdModel Create(GameObject prefab)
        {
            var root = new GameObject("Seabird");
            var bird = root.AddComponent<SeabirdModel>();
            if (prefab != null)
            {
                var instance = Object.Instantiate(prefab, root.transform);
                Transform anchor = null;
                foreach (var child in instance.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == "FishAnchor") anchor = child;
                    if (child.name == "Wing_L") bird._left = child;
                    if (child.name == "Wing_R") bird._right = child;
                }
                bird.SetWingRest();
                bird._cargo = CreateFish(anchor != null ? anchor : root.transform, anchor == null);
                return bird;
            }
            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);
            Shape(model, PrimitiveType.Sphere, new Vector3(0,0,0), new Vector3(.24f,.22f,.55f), Color.white);
            Shape(model, PrimitiveType.Sphere, new Vector3(0,.07f,.23f), Vector3.one * .21f, Color.white);
            Shape(model, PrimitiveType.Cube, new Vector3(0,.05f,.37f), new Vector3(.09f,.06f,.19f), new Color(1,.65f,.1f));
            bird._left = new GameObject("LeftWing").transform;
            bird._right = new GameObject("RightWing").transform;
            bird._left.SetParent(model, false);
            bird._right.SetParent(model, false);
            Shape(bird._left, PrimitiveType.Cube, new Vector3(-.38f,0,0), new Vector3(.65f,.045f,.22f), Color.white);
            Shape(bird._right, PrimitiveType.Cube, new Vector3(.38f,0,0), new Vector3(.65f,.045f,.22f), Color.white);
            bird._cargo = CreateFish(root.transform, true);
            bird.SetWingRest();
            return bird;
        }

        /// <summary>翼の初期姿勢と親座標での羽ばたき軸を記録する</summary>
        private void SetWingRest()
        {
            if (_left != null)
            {
                _leftRest = _left.localRotation;
                _leftAxis = _left.parent.InverseTransformDirection(transform.forward);
            }
            if (_right != null)
            {
                _rightRest = _right.localRotation;
                _rightAxis = _right.parent.InverseTransformDirection(transform.forward);
            }
        }

        /// <summary>くちばし付近に表示する仮の魚を作る</summary>
        /// <param name="parent">魚を配置する親またはFishAnchor</param>
        /// <param name="useDefaultPosition">既定のくちばし位置を使う場合はtrue</param>
        /// <returns>表示を切り替える魚のTransform</returns>
        /// <example>モデル生成時にCreateFish(root.transform, true)で作る</example>
        private static Transform CreateFish(Transform parent, bool useDefaultPosition)
        {
            var cargo = new GameObject("CarriedFish").transform;
            cargo.SetParent(parent, false);
            if (useDefaultPosition) cargo.localPosition = new Vector3(0f, -0.12f, 0.4f);
            var silver = new Color(0.42f, 0.75f, 0.85f);
            Shape(cargo, PrimitiveType.Sphere, Vector3.zero, new Vector3(.12f, .14f, .36f), silver);
            var tail = Shape(cargo, PrimitiveType.Sphere, new Vector3(0f, 0f, -.2f),
                new Vector3(.035f, .17f, .13f), silver);
            tail.transform.localRotation = Quaternion.Euler(0f, 0f, 12f);
            cargo.gameObject.SetActive(false);
            return cargo;
        }

        /// <summary>仮モデルの形状を親のローカル座標に配置する</summary>
        /// <param name="parent">配置先の親</param>
        /// <param name="type">プリミティブの種類</param>
        /// <param name="position">親からの位置</param>
        /// <param name="scale">ローカルスケール</param>
        /// <param name="color">描画色</param>
        /// <returns>生成した形状</returns>
        /// <example>魚の胴体を球で配置するときに呼ぶ</example>
        private static GameObject Shape(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Color color)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            Object.Destroy(obj.GetComponent<Collider>());
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            properties.SetColor("_Color", color);
            obj.GetComponent<Renderer>().SetPropertyBlock(properties);
            return obj;
        }

        /// <summary>抽選された素材に合わせてくちばしの運搬物を切り替える</summary>
        /// <param name="itemId">魚または素材のアイテムID</param>
        public void SetMaterialCargo(int itemId)
        {
            if (_cargo == null) return;
            if (itemId != SeabirdFlight.EmptyCanId && itemId != AutoNets.AutoNetSettings.WoodId
                && itemId != AutoNets.AutoNetSettings.StoneId) return;

            foreach (Transform part in _cargo) part.gameObject.SetActive(false);

            if (itemId == SeabirdFlight.EmptyCanId)
            {
                var silver = new Color(0.65f, 0.72f, 0.76f);
                var body = Shape(_cargo, PrimitiveType.Cylinder, Vector3.zero, new Vector3(.15f, .12f, .15f), silver);
                body.transform.localRotation = Quaternion.Euler(0f, 0f, 65f);
            }
            else if (itemId == AutoNets.AutoNetSettings.WoodId)
            {
                var wood = Shape(_cargo, PrimitiveType.Cylinder, Vector3.zero,
                    new Vector3(.12f, .17f, .12f), new Color(.48f, .28f, .12f));
                wood.transform.localRotation = Quaternion.Euler(0f, 0f, 80f);
            }
            else
            {
                var stone = Shape(_cargo, PrimitiveType.Sphere, Vector3.zero,
                    new Vector3(.18f, .14f, .19f), new Color(.48f, .5f, .52f));
                stone.transform.localRotation = Quaternion.Euler(15f, 20f, 10f);
            }
        }
        /// <summary>羽を動かし、運搬物の表示を切り替える</summary>
        public void Animate(float time, int index, bool carrying, Sprite fish)
        {
            float angle = Mathf.Sin(time * 11f + index) * 30f;
            if (_left != null) _left.localRotation = Quaternion.AngleAxis(angle, _leftAxis) * _leftRest;
            if (_right != null) _right.localRotation = Quaternion.AngleAxis(-angle, _rightAxis) * _rightRest;
            if (_cargo != null) _cargo.gameObject.SetActive(carrying);
        }
    }
}
