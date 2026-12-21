using _Project.Scripts.Core;
using Controller;
using VContainer.Unity;
using UnityEngine;

public class GameClock : ITickable
{
    private const float GameSecondsPerRealSecond = 24f * 60f * 60f / (5f * 60f);
    private readonly GameProgress _gameProgress;
    private readonly ClockController _clockController;

    /// <summary>共有の進行データと時計の停止管理を受け取る</summary>
    /// <param name="gameProgress">累積ゲーム時間の更新先</param>
    /// <param name="clockController">タイトルや会話などによる停止要求の共有先</param>
    /// <example>GameLifetimeScopeのEntryPointとして生成する</example>
    public GameClock(GameProgress gameProgress, ClockController clockController)
    {
        _gameProgress = gameProgress;
        _clockController = clockController;
    }

    /// <summary>停止要求がなければ、timeScale適用後の経過秒数に時計の進行倍率を掛けて進める</summary>
    /// <example>VContainerが毎フレーム呼ぶ ポーズ中はTime.deltaTimeが0になる</example>
    public void Tick() => AdvanceFrame(Time.deltaTime);

    /// <summary>次の時間帯の境界まで自然進行を適用して、夜の活動分を集計する</summary>
    /// <param name="deltaTime">ポーズと時間倍率を反映したフレーム秒数</param>
    /// <example>60fpsの検証ではAdvanceFrame(1f / 60f)を呼ぶ</example>
    public void AdvanceFrame(float deltaTime)
    {
        // 自動進行だけを止め、チュートリアルなどからの明示的な時刻変更は許可する
        if (_clockController.IsPaused) return;

        float elapsed = deltaTime * GameSecondsPerRealSecond;
        if (elapsed <= 0f) return;

        var rules = _gameProgress.Rules;
        if (rules != null)
        {
            if (rules.NeedsSelection) return;

            float current = _gameProgress.GameSeconds.CurrentValue;
            float local = current % 86400f;
            bool night = _gameProgress.CurrentTimeOfDay == TimeOfDay.Night;

            // 冬は昼を通常の3/4、夜を4/3にする。翌夜延長は通常時刻を保ったまま重ねる
            if (rules.Is(RuleType.Winter)) elapsed *= night ? 0.75f : 4f / 3f;
            if (night)
            {
                if (rules.NightSkipped)
                {
                    _gameProgress.StartDawn();
                    return;
                }

                // 自然進行で実際に進んだ夜の秒数だけを記録し、休憩や早送りを除外する
                elapsed /= rules.NightDurationMultiplier;
                float untilDawn = (local < 4 * 3600f ? 4 : 28) * 3600f - local;
                elapsed = Mathf.Min(elapsed, untilDawn);
                rules.RecordNightActivity((current + elapsed) - current);
            }
            else if (local < 7 * 3600f)
            {
                // 朝の精算と掟選びを7時ちょうどから始める
                elapsed = Mathf.Min(elapsed, 7 * 3600f - local);
            }
            else if (local < 19 * 3600f && current + elapsed >= current - local + 19 * 3600f)
            {
                // 夜がない日は19時を経由せず明け方へ進め、敵や夜魚を出現させない
                elapsed = 19 * 3600f - local + (rules.NightSkipped ? 9 * 3600f : 0f);
            }
        }

        _gameProgress.AdvanceGameTimeSeconds(elapsed);
    }


}
