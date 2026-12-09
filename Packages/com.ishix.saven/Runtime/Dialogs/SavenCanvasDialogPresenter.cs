using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace Saven
{
    [Serializable]
    public sealed class SavenCanvasDialogPresenter : ISavenDialogPresenter
    {
        [SerializeField] SavenCanvasDialogView _prefab;

        public SavenCanvasDialogPresenter() { }

        public SavenCanvasDialogPresenter(SavenCanvasDialogView prefab) => _prefab = prefab;

        public Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            CancellationToken cancellationToken = default)
            => ConfirmAsync(title, message, confirmButtonText, cancelButtonText, rightToLeft: false, cancellationToken);

        internal async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            bool rightToLeft, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_prefab == null)
                throw new InvalidOperationException("Assign a Canvas dialog prefab to the Saven dialog presenter.");

            var eventSystem = EventSystem.current;
            if (eventSystem == null || !eventSystem.isActiveAndEnabled)
                throw new InvalidOperationException("The Saven Canvas dialog requires an active EventSystem with a UI input module.");

            var view = Object.Instantiate(_prefab);
            try
            {
                return await view.ConfirmAsync(title, message, confirmButtonText, cancelButtonText, rightToLeft, eventSystem, cancellationToken);
            }
            finally
            {
                if (view != null)
                {
                    view.gameObject.SetActive(false);
                    Object.Destroy(view.gameObject);
                }
            }
        }
    }
}
