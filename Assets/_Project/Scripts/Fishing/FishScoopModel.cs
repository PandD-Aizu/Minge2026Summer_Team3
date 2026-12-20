using UnityEngine;

namespace _Project.Scripts.Fishing
{
    /// <summary>手元を支点として振る仮の網を組み立てる</summary>
    public static class FishScoopModel
    {
        /// <summary>差し替えモデルがあれば使い、なければ柄と輪と網を生成する</summary>
        /// <param name="prefab">原点を手元、+Zを柄の先とするモデル</param>
        /// <returns>振りの支点となるルート</returns>
        public static GameObject Create(GameObject prefab)
        {
            var pivot = new GameObject("FishScoopPivot");
            if (prefab != null)
            {
                Object.Instantiate(prefab, pivot.transform, false);
                return pivot;
            }

            var model = new GameObject("Model").transform;
            model.SetParent(pivot.transform, false);
            Segment(model, Vector3.zero, Vector3.forward, 0.035f, new Color(0.45f, 0.25f, 0.1f));
            var center = Vector3.forward * 1.2f;
            var rim = new Color(0.9f, 0.72f, 0.3f);
            var mesh = new Color(0.65f, 0.9f, 0.85f);
            for (int i = 0; i < 16; i++)
            {
                Vector3 a = RingPoint(center, i * 2f * Mathf.PI / 16f);
                Vector3 b = RingPoint(center, (i + 1) * 2f * Mathf.PI / 16f);
                Segment(model, a, b, 0.018f, rim);
                if (i % 2 == 0) Segment(model, a, center + Vector3.forward * 0.3f, 0.007f, mesh);
            }
            return pivot;
        }

        /// <summary>輪の円周上の点を返す</summary>
        private static Vector3 RingPoint(Vector3 center, float angle) => center +
            new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.27f;

        /// <summary>当たり判定を持たない棒を二点の間に置く</summary>
        private static void Segment(Transform parent, Vector3 a, Vector3 b, float radius, Color color)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = (a + b) * 0.5f;
            obj.transform.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
            obj.transform.localScale = new Vector3(radius * 2f, (b - a).magnitude * 0.5f, radius * 2f);
            Object.Destroy(obj.GetComponent<Collider>());
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            properties.SetColor("_Color", color);
            obj.GetComponent<Renderer>().SetPropertyBlock(properties);
        }
    }
}
