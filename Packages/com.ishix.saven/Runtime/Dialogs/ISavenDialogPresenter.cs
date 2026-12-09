using System.Threading;
using System.Threading.Tasks;

namespace Saven
{
    /// <summary>Presents confirmation dialogs for Saven on the Unity main thread.</summary>
    public interface ISavenDialogPresenter
    {
        /// <summary>Returns true only when the player explicitly confirms the action.</summary>
        /// <param name="cancelButtonText">Label for the cancel action, or null to show only confirmation.</param>
        Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            CancellationToken cancellationToken = default);
    }
}
