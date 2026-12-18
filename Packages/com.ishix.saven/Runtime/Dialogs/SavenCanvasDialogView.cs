using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Saven
{
    /// <summary>The dialog view on <see cref="SavenCanvasDialogPresenter"/> prefabs.</summary>
    /// <remarks>Assign the title and message texts, the confirm and cancel <see cref="SavenCanvasDialogButton"/> components,
    /// and their labels in the Inspector.</remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Canvas), typeof(GraphicRaycaster))]
    public sealed class SavenCanvasDialogView : MonoBehaviour
    {
        [SerializeField] Text _title;
        [SerializeField] Text _message;
        [SerializeField] SavenCanvasDialogButton _confirmButton;
        [SerializeField] SavenCanvasDialogButton _cancelButton;
        [SerializeField] Text _confirmLabel;
        [SerializeField] Text _cancelLabel;

        TaskCompletionSource<bool> _completion;
        SavenCanvasRtlText _rtlFormatter;
        (string Title, string Message, string Confirm, string Cancel) _rtlContent;
        Vector4 _rtlWidths;

        internal async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            ISavenRtlTextShaper shaper, EventSystem eventSystem, CancellationToken cancellationToken)
        {
            if (!isActiveAndEnabled || _title == null || _message == null || _confirmButton == null ||
                _cancelButton == null || _confirmLabel == null || _cancelLabel == null)
                throw new InvalidOperationException("The Saven Canvas dialog prefab must be active and have all view references assigned.");

            _title.text = title;
            _title.gameObject.SetActive(!string.IsNullOrEmpty(title));
            _message.text = message;
            _confirmLabel.text = confirmButtonText;
            _cancelLabel.text = cancelButtonText;

            var previousSelection = eventSystem.currentSelectedGameObject;
            var confirmObject = _confirmButton.gameObject;
            var cancelObject = _cancelButton.gameObject;
            var showCancel = !string.IsNullOrEmpty(cancelButtonText);
            cancelObject.SetActive(showCancel);

            var canvas = GetComponent<Canvas>();
            if (!canvas.isActiveAndEnabled || !GetComponent<GraphicRaycaster>().isActiveAndEnabled ||
                !_confirmButton.isActiveAndEnabled || !_confirmButton.IsInteractable() ||
                (showCancel && (!_cancelButton.isActiveAndEnabled || !_cancelButton.IsInteractable())))
                throw new InvalidOperationException("The Saven Canvas dialog needs an enabled Canvas, raycaster and interactable actions.");

            var completion = _completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _confirmButton.Activated += Confirm;
            _cancelButton.Activated += Cancel;
            _confirmButton.Cancelled += Cancel;
            _cancelButton.Cancelled += Cancel;
            using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            try
            {
                if (shaper != null)
                {
                    _rtlFormatter = new SavenCanvasRtlText(shaper);
                    _rtlContent = (title, message, confirmButtonText, cancelButtonText);
                    _rtlWidths = -Vector4.one;
                    ConfigureRightToLeft(_title);
                    ConfigureRightToLeft(_message);
                    ConfigureRightToLeft(_confirmLabel);
                    ConfigureRightToLeft(_cancelLabel);
                    Canvas.ForceUpdateCanvases();
                    UpdateRightToLeft();
                    Canvas.willRenderCanvases += UpdateRightToLeft;
                }

                eventSystem.SetSelectedGameObject(showCancel ? cancelObject : confirmObject);
                return await completion.Task;
            }
            finally
            {
                _completion = null;
                if (_rtlFormatter != null)
                {
                    Canvas.willRenderCanvases -= UpdateRightToLeft;
                    _rtlFormatter.Dispose();
                    _rtlFormatter = null;
                    _rtlContent = default;
                }
                if (_confirmButton != null)
                {
                    _confirmButton.Activated -= Confirm;
                    _confirmButton.Cancelled -= Cancel;
                }
                if (_cancelButton != null)
                {
                    _cancelButton.Activated -= Cancel;
                    _cancelButton.Cancelled -= Cancel;
                }
                if (eventSystem != null && (eventSystem.currentSelectedGameObject == confirmObject ||
                    eventSystem.currentSelectedGameObject == cancelObject))
                    eventSystem.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy
                        ? previousSelection
                        : null);
            }
        }

        static void ConfigureRightToLeft(Text label)
        {
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.supportRichText = false;
        }

        void UpdateRightToLeft()
        {
            var widths = new Vector4(_title.rectTransform.rect.width, _message.rectTransform.rect.width,
                _confirmLabel.rectTransform.rect.width, _cancelLabel.rectTransform.rect.width);
            if (widths == _rtlWidths)
                return;

            _rtlWidths = widths;
            _title.text = _rtlFormatter.Format(_title, _rtlContent.Title);
            _message.text = _rtlFormatter.Format(_message, _rtlContent.Message);
            _confirmLabel.text = _rtlFormatter.Format(_confirmLabel, _rtlContent.Confirm);
            _cancelLabel.text = _rtlFormatter.Format(_cancelLabel, _rtlContent.Cancel);
        }

        void Confirm() => _completion?.TrySetResult(true);

        void Cancel() => _completion?.TrySetResult(false);

        void OnDisable()
        {
            Canvas.willRenderCanvases -= UpdateRightToLeft;
            Cancel();
        }
    }
}
