using System;

namespace SaveSettings
{
    [Serializable]
    public class GameData
    {
        public bool hasEconomy;
        public int balance;
        public AutoNetState autoNets;
        public System.Collections.Generic.List<OwnedItemData> ownedItems = new();
        public System.Collections.Generic.List<UpgradeLevelData> upgradeLevels = new();
        public AudioSettingsData audioSettings = new();
        // 会話履歴だけを初回保存した場合は、FMOD側の既定音量を維持する
        public bool useDefaultAudioSettings;
        public System.Collections.Generic.List<string> shownDialogueIds = new();
        public bool hasGameplay;
        public bool hasWeekStart;
        public GameplaySaveData gameplay;
        public GameplaySaveData weekStart;
    }

    [Serializable]
    public sealed class AutoNetState
    {
        public int level;
        // 一覧の順番が設置アンカーの番号に対応する
        public System.Collections.Generic.List<AutoNetData> nets = new();
    }

    [Serializable]
    public sealed class AutoNetData
    {
        public double origin;
        public double lastProcessed;
        public System.Collections.Generic.List<OwnedItemData> fish = new();
    }

    [Serializable]
    public class UpgradeLevelData
    {
        public int upgradeId;
        public int level;
    }

    [Serializable]
    public class OwnedItemData
    {
        public int itemId;
        public int count;
    }

    [Serializable]
    public class AudioSettingsData
    {
        public float masterVolume;
        public float bgmVolume;
        public float seVolume;
        public float environmentVolume;
    }

    [Serializable]
    public class GameplaySaveData
    {
        public int specialQuotaVersion;
        public bool gameCleared;
        public float seabirdNextSeconds;
        public bool hasSeabirdCooldown;
        public float seabirdCooldownRemaining;
        public bool hasFishLamp;
        public FishLampSaveData fishLamp;
        public System.Collections.Generic.List<FishLampSaveData> fishLamps;
        public WeeklyRuleSaveData weeklyRules;
        public GameProgressSaveData progress = new();
        public TutorialSaveData tutorial = new();
        public EconomySnapshotData economy = new();
        public int confirmedMorning = int.MinValue;
        public bool hasQuota;
        public int quotaWeek = -1;
        public int quotaProgress;
        public float quotaDeadlineSeconds;
        public bool pendingFishingResult;
        public float torchRemaining;
        public float cloakUntil;
        public float ajiBaitUntil;
    }

    [Serializable]
    public class FishLampSaveData
    {
        public string spotId;
        public float[] position;
        public float yaw;
        public float[] waterPosition;
        public System.Collections.Generic.List<int> candidateIds = new();
        public System.Collections.Generic.List<int> fishIds = new();
        public float nextSeconds;
    }

    [Serializable]
    public class GameProgressSaveData
    {
        public float gameSeconds;
        public bool hasMainStartDay;
        public int mainStartDay;
        public System.Collections.Generic.List<int> storyFlags = new();
        public int lastCaughtFishId = -1;
        public System.Collections.Generic.List<int> discoveredFishIds = new();
        public bool captureReturnPending;
    }

    [Serializable]
    public class TutorialSaveData
    {
        public int step;
        public bool firstCollectionAccessed;
        public int nightFishingQuotaProgress;
        public int nightFishingQuotaTarget;
    }

    [Serializable]
    public class EconomySnapshotData
    {
        public int balance;
        public bool hasAutoNets;
        public AutoNetState autoNets;
        public System.Collections.Generic.List<OwnedItemData> ownedItems = new();
        public System.Collections.Generic.List<UpgradeLevelData> upgradeLevels = new();
    }
}
