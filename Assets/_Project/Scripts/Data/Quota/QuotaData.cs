using System;
using _Project.Scripts.Data.Fish;
using UnityEngine;

[CreateAssetMenu(fileName = "QuotaData", menuName = "Scriptable Objects/QuotaData")]
public class QuotaData : ScriptableObject
{
    public enum QuotaType
    {
        Tutorial,
        CatchFish,
        EarnMoney,
        CatchSpecialFish,
    }

    [SerializeField] private QuotaType _type;
    [SerializeField] private int _quotaAmount;
    [Tooltip("CatchSpecialFishの対象となる魚　未設定の場合は釣果を加算しない")]
    [SerializeField] private FishDefinition _fishDefinition;
    [SerializeField] private string _quotaExplain;
    [SerializeField] private Dialogue.DialogueData _firstDayRadio;
    [SerializeField] private Dialogue.DialogueData _endingDialogue;


    public QuotaType Type => _type;
    public int QuotaAmount => _quotaAmount;
    public string QuotaExplain => _quotaExplain;
    public FishDefinition FishDefinition => _fishDefinition;
    public Dialogue.DialogueData FirstDayRadio => _firstDayRadio;
    public Dialogue.DialogueData EndingDialogue => _endingDialogue;

}
