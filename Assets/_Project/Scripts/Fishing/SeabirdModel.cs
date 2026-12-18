using UnityEngine;

namespace _Project.Scripts.Fishing
{
    /// <summary>海鳥の仮モデルと羽ばたきを表示する</summary>
    public sealed class SeabirdModel : MonoBehaviour
    {
        private Transform _left, _right, _cargo;

        /// <summary>差し替え用モデルまたはプリミティブで一羽を作る</summary>
        public static SeabirdModel Create(GameObject prefab)
        {
            var root = new GameObject("Seabird");
            var bird = root.AddComponent<SeabirdModel>();
            if (prefab != null)
            {
                Object.Instantiate(prefab, root.transform);
                bird._cargo = new GameObject("FishAnchor").transform;
                bird._cargo.SetParent(root.transform, false);
                bird._cargo.localPosition = Vector3.forward * 0.4f;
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
            bird._cargo = new GameObject("FishAnchor").transform;
            bird._cargo.SetParent(root.transform, false);
            bird._cargo.localPosition = new Vector3(0,-.12f,.35f);
            Shape(bird._cargo, PrimitiveType.Sphere, Vector3.zero, new Vector3(.1f,.12f,.35f), Color.cyan);
            return bird;
        }

        private static void Shape(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Color color)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            Object.Destroy(obj.GetComponent<Collider>());
            obj.GetComponent<Renderer>().material.color = color;
        }

        /// <summary>羽を動かし、魚の表示を切り替える</summary>
        public void Animate(float time, int index, bool carrying, Sprite fish)
        {
            float angle = Mathf.Sin(time * 11f + index) * 30f;
            if (_left != null) _left.localRotation = Quaternion.Euler(0, 0, angle);
            if (_right != null) _right.localRotation = Quaternion.Euler(0, 0, -angle);
            if (_cargo != null) _cargo.gameObject.SetActive(carrying);
        }
    }
}
