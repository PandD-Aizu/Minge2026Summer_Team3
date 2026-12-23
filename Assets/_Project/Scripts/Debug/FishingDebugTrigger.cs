
using _Project.Scripts.Data.Fish;
using _Project.Scripts.Fishing;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;

public sealed class FishingDebugTrigger : MonoBehaviour
{
    [Header("テスト設定")]
    [SerializeField] private FishDefinition _testFish;
    [SerializeField] private FishingSpot _testSpot;

    private FishingFlowPresenter _fishing;

    [Inject]
    public void Construct(FishingFlowPresenter fishing)
    {
        _fishing = fishing;
    }

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (Keyboard.current == null) return;

        if (Keyboard.current.f8Key.wasPressedThisFrame)
        {
            StartTestFishing();
        }
#endif
    }

    private void StartTestFishing()
    {
        if (_fishing == null)
        {
            Debug.LogError("FishingFlowPresenterが取得できていません");
            return;
        }

        if (_testFish == null || _testSpot == null)
        {
            Debug.LogError("テスト用の魚または釣り場が設定されていません");
            return;
        }

        if (_fishing.IsFishing)
        {
            Debug.LogWarning("現在、釣りが進行中です");
            return;
        }

        Debug.Log($"デバッグ釣り開始：{_testFish.name}");

        _fishing.StartFishingForDebug(_testFish, _testSpot);
    }
}
