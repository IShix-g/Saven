using System;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Saven
{
    /// <summary>A button for confirming or cancelling a Saven Canvas dialog. Assign it to a <see cref="SavenCanvasDialogView"/>.</summary>
    public sealed class SavenCanvasDialogButton : Button, ICancelHandler
    {
        internal event Action Activated;
        internal event Action Cancelled;

        /// <summary>Activates the button in its dialog on a left click while active and interactable. Does not invoke <see cref="Button.onClick"/>.</summary>
        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable())
                Activated?.Invoke();
        }

        /// <summary>Activates the button in its dialog on submit while active and interactable. Does not invoke <see cref="Button.onClick"/>.</summary>
        public override void OnSubmit(BaseEventData eventData)
        {
            if (IsActive() && IsInteractable())
                Activated?.Invoke();
        }

        /// <summary>Cancels the dialog while the button is active.</summary>
        public void OnCancel(BaseEventData eventData)
        {
            if (IsActive())
                Cancelled?.Invoke();
        }
    }
}
