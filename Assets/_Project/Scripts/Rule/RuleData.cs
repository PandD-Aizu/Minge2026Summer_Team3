using UnityEngine;

using _Project.Scripts.Data.Item;

public enum RuleType
{
    CatchExactCount,
    MustCatchFish,
    DontSellFish,
    HardMinigame,
    TutorialNarrative = 4
}

[CreateAssetMenu(fileName = "NewRule", menuName = "FishingGame/Rule")]
public class RuleData : ScriptableObject
{
    [SerializeField] private string ruleId;
    public string RuleId => ruleId;
    public string ruleName;
    public string description;

    public RuleType ruleType;

    public ItemDefinition targetFish;
    //public string targetFish;
    public int requireCount;

    public int reward;
    public float rewardMultiplier;

    public string DisplayDescription => targetFish != null
        ? description + "\n対象　" + targetFish.ItemName : description;

    /// <summary>新しい掟に保存用の識別子を一度だけ割り当てる</summary>
    /// <example>掟アセットの作成時にUnityが呼ぶ</example>
    private void OnValidate()
    {
        if (string.IsNullOrEmpty(ruleId))
            ruleId = System.Guid.NewGuid().ToString("N");
    }

#if UNITY_EDITOR
    /// <summary>複製したアセットに新しい識別子を割り当てる</summary>
    /// <example>複製後、Inspectorのメニューから実行する</example>
    [ContextMenu("保存用IDを新しくする")]
    private void AssignNewId()
    {
        ruleId = System.Guid.NewGuid().ToString("N");
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
