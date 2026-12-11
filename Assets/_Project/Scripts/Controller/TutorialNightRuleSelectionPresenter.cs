using System;
using Controller;
using R3;
using UnityEngine;
using VContainer.Unity;

namespace Controller
{
    /// <summary>初回夜の掟選択入力とRuleManagerへの確定を制御する</summary>
    public sealed class TutorialNightRuleSelectionPresenter : IInitializable, ITickable, IDisposable
    {
        private const float SelectionDeadZone = 0.25f;
        private const float ConfirmationDisplaySeconds = 2.5f;

        private readonly RuleManager _ruleManager;
        private readonly TutorialRuleSelectionPanel _selectionPanel;
        private readonly PlayerInputReader _inputReader;
        private readonly TutorialController _tutorialController;
        private IDisposable _stepSubscription;
        private IDisposable _interactSubscription;
        private IDisposable _movementBlock;
        private bool _selectionActive;
        private bool _verticalInputArmed;
        private bool _movementReleasePending;
        private int _selectedIndex;
        private float _confirmationTimeRemaining;

        /// <summary>掟Manager、選択専用パネル、入力、進行状態を受け取る</summary>
        /// <param name="ruleManager">候補と選択済みの掟を保持するManager</param>
        /// <param name="selectionPanel">候補を表示する専用パネル</param>
        /// <param name="inputReader">上下移動と決定を読むプレイヤー入力</param>
        /// <param name="tutorialController">初回進行と選択済みRuleDataを保持するController</param>
        /// <example>CampStageとFishingStageのLifetimeScopeから登録する</example>
        public TutorialNightRuleSelectionPresenter(RuleManager ruleManager,
            TutorialRuleSelectionPanel selectionPanel, PlayerInputReader inputReader,
            TutorialController tutorialController)
        {
            _ruleManager = ruleManager;
            _selectionPanel = selectionPanel;
            _inputReader = inputReader;
            _tutorialController = tutorialController;
        }

        /// <summary>段階変更と決定入力を購読し、現在の進行に合う表示を行う</summary>
        /// <example>VContainerがシーン開始時に呼ぶ</example>
        public void Initialize()
        {
            _stepSubscription = _tutorialController.OnStepChanged.Subscribe(HandleStepChanged);
            _interactSubscription = _inputReader.OnInteractPressed.Subscribe(_ => ConfirmSelection());
            HandleStepChanged(_tutorialController.CurrentStep);
        }

        /// <summary>上下入力の立ち上がりと確定表示の時間を更新する</summary>
        /// <example>VContainerが毎フレーム呼ぶ</example>
        public void Tick()
        {
            if (!_selectionActive && _movementReleasePending)
            {
                _movementBlock?.Dispose();
                _movementBlock = null;
                _movementReleasePending = false;
            }

            if (_selectionActive)
            {
                UpdateSelectionFromMovement();
                return;
            }

            if (_confirmationTimeRemaining <= 0f) return;

            _confirmationTimeRemaining -= Time.unscaledDeltaTime;
            if (_confirmationTimeRemaining <= 0f)
                _selectionPanel.Hide();
        }

        /// <summary>段階変更に合わせて専用選択パネルを開閉する</summary>
        /// <param name="step">変更後のチュートリアル段階</param>
        /// <example>初期化時とTutorialControllerの段階変更通知で呼ぶ</example>
        private void HandleStepChanged(TutorialStep step)
        {
            if (step == TutorialStep.ChooseFirstNightRule)
            {
                BeginSelection();
                return;
            }

            var selectionWasActive = _selectionActive;
            EndSelection(selectionWasActive);
            RuleData selectedRule = _tutorialController.SelectedFirstNightRule;

            if (step == TutorialStep.TalkToRadioAfterFirstNightPreparation && selectedRule != null)
            {
                if (!selectionWasActive)
                    ApplySelectedRule();

                if (selectionWasActive)
                {
                    _selectionPanel.ShowSelectionResult(selectedRule);
                    _confirmationTimeRemaining = ConfirmationDisplaySeconds;
                }
                else
                {
                    _selectionPanel.Hide();
                }

                return;
            }

            if (step == TutorialStep.GoNightFishing)
                _selectionPanel.Hide();

            if ((step == TutorialStep.GoNightFishing || step == TutorialStep.CatchNightFish)
                && selectedRule != null)
                ApplySelectedRule();
        }

        /// <summary>候補表示に成功した場合だけ移動を止めて選択を始める</summary>
        /// <example>ChooseFirstNightRuleに入ったときに呼ぶ</example>
        private void BeginSelection()
        {
            if (_selectionActive) return;

            var choices = _ruleManager.FirstNightTutorialRules;
            if (choices == null || choices.Count == 0)
            {
                Debug.LogError("RuleManagerに初回夜の掟候補が設定されていません");
                return;
            }

            _selectedIndex = 0;
            if (!_selectionPanel.ShowChoices(choices, _selectedIndex)) return;

            _selectionActive = true;
            _movementBlock = _inputReader.BlockMovement();
            _verticalInputArmed = Mathf.Abs(_inputReader.NavigationInput.y) < SelectionDeadZone;
            _confirmationTimeRemaining = 0f;
        }

        /// <summary>選択中だけの歩行制限を解除する</summary>
        /// <param name="deferMovementRelease">決定に使った入力が終わるまで解除を遅らせる場合はtrue</param>
        /// <example>掟確定時またはLifetimeScopeの破棄時に呼ぶ</example>
        private void EndSelection(bool deferMovementRelease = false)
        {
            var wasActive = _selectionActive;
            _selectionActive = false;
            if (deferMovementRelease && wasActive)
            {
                _movementReleasePending = true;
                return;
            }

            _movementBlock?.Dispose();
            _movementBlock = null;
            _movementReleasePending = false;
        }

        /// <summary>上下入力を一段ずつ候補移動へ変換する</summary>
        /// <example>Tickから毎フレーム呼ぶ</example>
        private void UpdateSelectionFromMovement()
        {
            var vertical = _inputReader.NavigationInput.y;
            if (Mathf.Abs(vertical) < SelectionDeadZone)
            {
                _verticalInputArmed = true;
                return;
            }

            if (!_verticalInputArmed) return;

            _verticalInputArmed = false;
            MoveSelection(vertical > 0f ? -1 : 1);
        }

        /// <summary>候補位置を循環させて選択専用パネルを更新する</summary>
        /// <param name="direction">上なら-1、下なら1</param>
        /// <example>上下入力の立ち上がり時に呼ぶ</example>
        private void MoveSelection(int direction)
        {
            var choices = _ruleManager.FirstNightTutorialRules;
            if (choices == null || choices.Count == 0) return;

            _selectedIndex = (_selectedIndex + direction + choices.Count) % choices.Count;
            _selectionPanel.ShowChoices(choices, _selectedIndex);
        }

        /// <summary>選択中のRuleDataをRuleManagerへ確定し、進行を進める</summary>
        /// <example>掟選択中にJキーを押したときに呼ぶ</example>
        private void ConfirmSelection()
        {
            if (!_selectionActive || _tutorialController.CurrentStep != TutorialStep.ChooseFirstNightRule)
                return;

            var choices = _ruleManager.FirstNightTutorialRules;
            if (choices == null || _selectedIndex < 0 || _selectedIndex >= choices.Count) return;

            RuleData rule = choices[_selectedIndex];
            if (!_ruleManager.SelectTutorialRule(rule))
            {
                Debug.LogError("RuleManagerが初回夜の候補を確定できませんでした");
                return;
            }

            if (!_tutorialController.SelectFirstNightRule(rule))
            {
                _ruleManager.EndRule();
                Debug.LogError("初回夜の掟をTutorialControllerへ保存できませんでした");
            }
        }

        /// <summary>TutorialControllerに保存した掟をシーン内RuleManagerへ反映する</summary>
        /// <returns>Managerが候補として受け入れた場合はtrue</returns>
        /// <example>FishingStageへ到着したときに同じRuleDataを復元する</example>
        private bool ApplySelectedRule()
        {
            RuleData rule = _tutorialController.SelectedFirstNightRule;
            if (rule == null) return false;

            if (_ruleManager.SelectTutorialRule(rule)) return true;

            Debug.LogError("このシーンのRuleManagerに選択済みの初回夜RuleDataがありません");
            return false;
        }

        /// <summary>段階通知、決定入力、歩行制限を解放する</summary>
        /// <example>CampStageまたはFishingStageが破棄されるときに呼ぶ</example>
        public void Dispose()
        {
            EndSelection();
            _stepSubscription?.Dispose();
            _stepSubscription = null;
            _interactSubscription?.Dispose();
            _interactSubscription = null;
            _selectionPanel.Hide();
        }
    }
}
