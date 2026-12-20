using TMPro;
using UnityEngine;

namespace InventoryData
{
    /// <summary>集魚灯の魚数と回収案内を画面上に表示する札</summary>
    public sealed class FishLampCountTag : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _count;
        [SerializeField] private GameObject _promptRow;
        [SerializeField] private GameObject _key;
        [SerializeField] private TextMeshProUGUI _prompt;
        [SerializeField] private GameObject _empty;

        /// <summary>魚数に応じて回収案内と空の案内を切り替える</summary>
        /// <param name="count">灯りにかかった魚の数</param>
        public void SetCount(int count)
        {
            bool hasFish = count > 0;
            _count.gameObject.SetActive(hasFish);
            _promptRow.SetActive(hasFish);
            _key.SetActive(hasFish);
            _prompt.gameObject.SetActive(hasFish);
            _empty.SetActive(!hasFish);
            if (hasFish) _count.text = $"魚 ×{count}";
        }

        /// <summary>カメラから見える範囲に札を配置する</summary>
        /// <param name="camera">投影に使うカメラ</param>
        /// <param name="canvas">札の親Canvasの矩形</param>
        /// <param name="world">灯りの頭上の座標</param>
        public void Place(Camera camera, RectTransform canvas, Vector3 world)
        {
            if (camera == null) { gameObject.SetActive(false); return; }
            var screen = camera.WorldToScreenPoint(world);
            bool visible = screen.z > 0f && screen.x >= 0f && screen.x <= Screen.width
                && screen.y >= 0f && screen.y <= Screen.height;
            gameObject.SetActive(visible);
            if (visible && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, screen, null, out var local))
                ((RectTransform)transform).anchoredPosition = local;
        }
    }
}
