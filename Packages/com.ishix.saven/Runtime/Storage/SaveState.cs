using System;
using System.Threading.Tasks;

namespace Saven
{
    public sealed class SaveState<T> where T : class
    {
        public T Model { get; internal set; }
        public SavenLoadStatus LoadStatus { get; internal set; }

        /// <inheritdoc cref="SaveStore.HasSave"/>
        public bool HasSave() => _session.HasSave();

        /// <inheritdoc cref="SaveStore.LatestVerification"/>
        public Task<bool> LatestVerification => _session.LatestVerification;

        public event Action BeforeSave
        {
            add => _session.BeforeSave += value;
            remove => _session.BeforeSave -= value;
        }

        public event Action<bool> SaveCompleted
        {
            add => _session.SaveCompleted += value;
            remove => _session.SaveCompleted -= value;
        }

        /// <summary>Raised after the save files are deleted and the default model is installed.</summary>
        public event Action ResetCompleted;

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
