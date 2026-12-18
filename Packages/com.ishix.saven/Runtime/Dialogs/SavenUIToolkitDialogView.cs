using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven
{
    /// <summary>The dialog view on <see cref="SavenUIToolkitDialogPresenter"/> prefabs.</summary>
    /// <remarks>The <see cref="UIDocument"/> needs Panel Settings, labels named <c>dialog-title</c> and <c>dialog-message</c>,
    /// and buttons named <c>dialog-confirm</c> and <c>dialog-cancel</c>. Escape or disabling the view cancels the dialog.</remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class SavenUIToolkitDialogView : MonoBehaviour
    {
        TaskCompletionSource<bool> _completion;

        internal async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            bool rightToLeft, CancellationToken cancellationToken)
        {
            var document = GetComponent<UIDocument>();
            var root = document.rootVisualElement;
            var titleLabel = root?.Q<Label>("dialog-title");
            var messageLabel = root?.Q<Label>("dialog-message");
            var confirmButton = root?.Q<Button>("dialog-confirm");
            var cancelButton = root?.Q<Button>("dialog-cancel");

            var showCancel = !string.IsNullOrEmpty(cancelButtonText);
            if (!isActiveAndEnabled || !document.isActiveAndEnabled || document.panelSettings == null ||
                root?.panel == null || titleLabel == null || messageLabel == null || confirmButton == null ||
                cancelButton == null || !confirmButton.enabledInHierarchy || (showCancel && !cancelButton.enabledInHierarchy))
                throw new InvalidOperationException("The Saven UI Toolkit dialog prefab must be active and have Panel Settings and all required UXML elements.");

            if (rightToLeft)
            {
                root.languageDirection = LanguageDirection.RTL;
                root.style.unityTextGenerator = TextGeneratorType.Advanced;
            }

            titleLabel.enableRichText = false;
            messageLabel.enableRichText = false;
            titleLabel.text = title;
            titleLabel.style.display = string.IsNullOrEmpty(title) ? DisplayStyle.None : DisplayStyle.Flex;
            messageLabel.text = message;
            confirmButton.text = confirmButtonText;
            cancelButton.text = cancelButtonText;
            cancelButton.style.display = showCancel ? DisplayStyle.Flex : DisplayStyle.None;

            var completion = _completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            confirmButton.clicked += Confirm;
            cancelButton.clicked += Cancel;
            root.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            try
            {
                (showCancel ? cancelButton : confirmButton).Focus();
                return await completion.Task;
            }
            finally
            {
                _completion = null;
                root.UnregisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
                confirmButton.clicked -= Confirm;
                cancelButton.clicked -= Cancel;
            }
        }

        void Confirm() => _completion?.TrySetResult(true);

        void Cancel() => _completion?.TrySetResult(false);

        void OnDisable() => Cancel();

        void OnKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode != KeyCode.Escape)
                return;

            evt.StopImmediatePropagation();
            Cancel();
        }
    }
}
