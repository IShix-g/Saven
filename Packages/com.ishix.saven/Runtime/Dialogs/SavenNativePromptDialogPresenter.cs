#if NATIVE_PROMPT_ENABLED
using System;
using System.Threading;
using System.Threading.Tasks;
using NativePrompt;

namespace Saven
{
    /// <summary>Shows Saven dialogs as native dialogs through the NativePrompt package.</summary>
    /// <remarks>Available when the <c>com.ishix.nativeprompt</c> package is installed. Shows an alert when there is no
    /// cancel button, and otherwise a bottom sheet with the confirm action.</remarks>
    [Serializable]
    public sealed class SavenNativePromptDialogPresenter : ISavenDialogPresenter
    {
        const string _confirmActionId = "confirm";

        public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(cancelButtonText))
            {
                var confirmation = await NP.ShowAlertAsync(new AlertOptions
                {
                    Title = title,
                    Content = message,
                    YesButtonText = confirmButtonText
                }, cancellationToken);
                return confirmation == AlertResult.Yes;
            }

            var result = await NP.ShowBottomSheetAsync(new BottomSheetOptions
            {
                Title = title,
                Content = message,
                Actions = new[] { new BottomSheetAction { Id = _confirmActionId, Text = confirmButtonText } },
                CancelButtonText = cancelButtonText
            }, cancellationToken);

            return !result.IsCancelled && result.ActionId == _confirmActionId;
        }
    }
}
#endif
