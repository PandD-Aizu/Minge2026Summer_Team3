
namespace MiniGame
{
    public sealed class MashingMiniGameModel
    {
        public enum InputKey
        {
            J,
            F
        }

        private readonly int _requiredCount;

        public int CurrentCount { get; private set; }
        public int RequiredCount => _requiredCount;

        public float Progress =>
            _requiredCount <= 0
                ? 1f
                : (float)CurrentCount / _requiredCount;

        public InputKey NextKey { get; private set; } = InputKey.J;

        public bool IsFinished => CurrentCount >= _requiredCount;

        public MiniGameResult Result =>
            IsFinished ? MiniGameResult.Great : MiniGameResult.Miss;

        public MashingMiniGameModel(int requiredCount)
        {
            _requiredCount = UnityEngine.Mathf.Max(1, requiredCount);
        }

        /// <summary>入力が正しければカウントを進める</summary>
        public bool TryInput(InputKey input)
        {
            if (IsFinished || input != NextKey)
                return false;

            CurrentCount++;

            NextKey = NextKey == InputKey.J
                ? InputKey.F
                : InputKey.J;

            return true;
        }
    }
}
