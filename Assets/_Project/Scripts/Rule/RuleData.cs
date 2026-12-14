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
    public string ruleName;
    public string description;

    public RuleType ruleType;

    public ItemDefinition targetFish;
    //public string targetFish;
    public int requireCount;

    public int reward;
    public float rewardMultiplier;
}
