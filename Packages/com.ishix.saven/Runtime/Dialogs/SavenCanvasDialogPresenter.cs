using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace Saven
{
    /// <summary>Shows Saven dialogs by instantiating a uGUI Canvas prefab with a <see cref="SavenCanvasDialogView"/>.</summary>
    /// <remarks>Requires an active <see cref="EventSystem"/>. Each dialog instance is destroyed when it closes.
    /// Right-to-left translations need an <see cref="ISavenRtlTextShaper"/>.</remarks>
    [Serializable]
    public sealed class SavenCanvasDialogPresenter : ISavenDialogPresenter
    {
        [SerializeField] SavenCanvasDialogView _prefab;

        [SerializeReference, HideInInspector] ISavenRtlTextShaper _rtlTextShaper;

        [field: NonSerialized] internal ISavenRtlTextShaper RtlTextShaperOverride { get; set; }

        internal ISavenRtlTextShaper RtlTextShaper => RtlTextShaperOverride ?? _rtlTextShaper;

        internal bool SupportsRightToLeft => RtlTextShaper != null;

        /// <summary>Creates a presenter without a prefab. Assign the prefab in the Inspector before use.</summary>
        public SavenCanvasDialogPresenter() { }

        /// <summary>Creates a presenter that instantiates <paramref name="prefab"/>.</summary>
        public SavenCanvasDialogPresenter(SavenCanvasDialogView prefab) => _prefab = prefab;

        /// <summary>Creates a presenter that instantiates <paramref name="prefab"/> and shapes right-to-left text with <paramref name="rtlTextShaper"/>.</summary>
        public SavenCanvasDialogPresenter(SavenCanvasDialogView prefab, ISavenRtlTextShaper rtlTextShaper)
            : this(prefab) => _rtlTextShaper = rtlTextShaper;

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
            if (eventSystem == null || !eventSystem.isActiveAndEnabled ||
                !SavenRecoveryDialogFallback.HasActiveInputModule(eventSystem))
                throw new InvalidOperationException("The Saven Canvas dialog requires an active EventSystem with a UI input module.");

            var view = Object.Instantiate(_prefab);
            try
            {
                return await view.ConfirmAsync(title, message, confirmButtonText, cancelButtonText,
                    rightToLeft ? RtlTextShaper : null, eventSystem, cancellationToken);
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
