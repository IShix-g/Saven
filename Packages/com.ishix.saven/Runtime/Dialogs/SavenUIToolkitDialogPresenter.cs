using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Saven
{
    [Serializable]
    public sealed class SavenUIToolkitDialogPresenter : ISavenDialogPresenter
    {
        [SerializeField] SavenUIToolkitDialogView _prefab;

#if UNITY_EDITOR
        internal static Func<bool?> GetAdvancedTextEnabledInEditor { get; set; }
#endif

        internal bool SupportsRightToLeft
        {
            get
            {
#if UNITY_EDITOR
                if (GetAdvancedTextEnabledInEditor?.Invoke() is bool enabled)
                    return enabled;
#endif
                var settings = SavenSettings.LoadFromResources();
                return settings == null || settings.UIToolkitAdvancedTextEnabled;
            }
        }

        public SavenUIToolkitDialogPresenter() { }

        public SavenUIToolkitDialogPresenter(SavenUIToolkitDialogView prefab) => _prefab = prefab;

        public Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            CancellationToken cancellationToken = default)
            => ConfirmAsync(title, message, confirmButtonText, cancelButtonText, rightToLeft: false, cancellationToken);

        internal async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
            bool rightToLeft, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_prefab == null)
                throw new InvalidOperationException("Assign a UI Toolkit dialog prefab to the Saven dialog presenter.");

            var view = Object.Instantiate(_prefab);
            try
            {
                return await view.ConfirmAsync(title, message, confirmButtonText, cancelButtonText, rightToLeft, cancellationToken);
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
