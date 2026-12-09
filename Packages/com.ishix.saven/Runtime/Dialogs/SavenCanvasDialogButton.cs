using System;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Saven
{
    /// <summary>A Canvas dialog button that reports activation and cancellation through C# events.</summary>
    public sealed class SavenCanvasDialogButton : Button, ICancelHandler
    {
        internal event Action Activated;
        internal event Action Cancelled;

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable())
                Activated?.Invoke();
        }

        public override void OnSubmit(BaseEventData eventData)
        {
            if (IsActive() && IsInteractable())
                Activated?.Invoke();
        }

        public void OnCancel(BaseEventData eventData)
        {
            if (IsActive())
                Cancelled?.Invoke();
        }
    }
}
