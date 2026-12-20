using System;
using System.Threading.Tasks;

namespace Saven
{
    /// <summary>A registered model with its load status and save events.</summary>
    /// <remarks>Get it from <see cref="SavenManager.GetState{T}"/> or <see cref="SavenService.GetState{T}"/>.</remarks>
    public sealed class SaveState<T> : ISaveStatePartParent where T : class
    {
        /// <summary>The current model.</summary>
        /// <remarks>Reset, load recovery, and cloud restoration replace the instance, so read it again after
        /// <see cref="ResetCompleted"/> or <see cref="Reloaded"/>. While the save awaits load recovery, this holds a default model.</remarks>
        public T Model { get; internal set; }
        /// <summary>Creates a handle to a child model of this save state.</summary>
        /// <param name="selector">Selects a child reference from the current parent model on every read.</param>
        /// <exception cref="ArgumentNullException"><paramref name="selector"/> is null.</exception>
        public SaveStatePart<TPart> GetPart<TPart>(Func<T, TPart> selector) where TPart : class
        {
            if (selector == null)
                throw new ArgumentNullException(nameof(selector));

            return new SaveStatePart<TPart>(this, () => selector(Model));
        }

        /// <summary>How the current model was obtained.</summary>
        public SavenLoadStatus LoadStatus { get; internal set; }

        /// <summary>The current save file path used to read and write this model.</summary>
        /// <remarks>
        /// After a save fails at the primary location, this can point to a file in the Recovery directory.
        /// The path can change, so retrieve it just before each use.
        /// </remarks>
        public string FilePath => _session.FilePath;

        /// <summary>The read or import failure awaiting a recovery choice for this state.</summary>
        public Exception PendingLoadError => _session.PendingLoadError;

        /// <summary>Use <see cref="HasSaveFile"/> instead. This method is planned for removal in the next major version.</summary>
        [Obsolete("Use HasSaveFile() instead. HasSave() is planned for removal in the next major version.")]
        public bool HasSave() => HasSaveFile();

        /// <inheritdoc cref="SaveStore.HasSaveFile"/>
        public bool HasSaveFile() => _session.HasSaveFile();

        /// <inheritdoc cref="SaveStore.LatestVerification"/>
        public Task<bool> LatestVerification => _session.LatestVerification;

        /// <inheritdoc cref="SaveSession{T}.BeforeSave"/>
        public event Action BeforeSave
        {
            add => _session.BeforeSave += value;
            remove => _session.BeforeSave -= value;
        }

        /// <inheritdoc cref="SaveSession{T}.SaveCompleted"/>
        public event Action<bool> SaveCompleted
        {
            add => _session.SaveCompleted += value;
            remove => _session.SaveCompleted -= value;
        }

        /// <summary>Raised after the save files are deleted and the default model is installed.</summary>
        public event Action ResetCompleted;

        /// <summary>Raised on the game thread after recovery or cloud restoration replaces <see cref="Model"/>.</summary>
        public event Action Reloaded;

        internal void ApplyReload(SavenLoadStatus status, T model)
        {
            Model = model;
            LoadStatus = status;
            Reloaded?.Invoke();
        }

        readonly SaveSession<T> _session;

        internal SaveState(SaveSession<T> session) => _session = session;

        internal void ApplyReset(T model)
        {
            Model = model;
            LoadStatus = SavenLoadStatus.NoSave;
            ResetCompleted?.Invoke();
        }
    }
}
