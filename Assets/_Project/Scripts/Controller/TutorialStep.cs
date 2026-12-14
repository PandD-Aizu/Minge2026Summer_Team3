namespace Controller
{
    /// <summary>チュートリアルの現在位置</summary>
    public enum TutorialStep
    {
        None = -1,
        TalkToRadioFirst = 0,
        CatchDayFish = 2,
        ReturnToCollectionAtNight = 3,
        // 既存のInspector設定に保存されたEnum値をずらさずに段階を追加する
        TalkToRadioBeforeFirstExchange = 12,
        ExchangeFirstFish = 4,
        TalkToRadioAfterFirstExchange = 5,
        GoNightFishing = 6,
        SeeUpperBeing = 7, // 初回夜のキャストから上位存在との遭遇を待つ
        CatchNightFish = 8,
        ReturnFromNightFishing = 9,
        TalkToRadioAfterNightFishing = 10,
        Completed = 11,
        // 既存のInspector設定に保存されたEnum値をずらさずに初回撤退の段階を追加する
        RetreatFromFirstNightEncounter = 13,
        FirstNightEncounterReturned = 14,
        ChooseFirstNightRule = 15,
        TalkToRadioAfterFirstNightPreparation = 16
    }
}
