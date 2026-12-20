using System;

namespace Saven
{
    /// <summary>A handle to a child model within a registered save state.</summary>
    /// <remarks>Keep this handle and read <see cref="Model"/> when needed. A previously obtained child
    /// reference continues to refer to the original instance after a replacement.</remarks>
    public sealed class SaveStatePart<T> where T : class
    {
        readonly ISaveStatePartParent _parent;
        readonly Func<T> _selectModel;

        internal SaveStatePart(ISaveStatePartParent parent, Func<T> selectModel)
        {
            _parent = parent;
            _selectModel = selectModel;
        }

        /// <summary>The child selected from the current parent model on each read.</summary>
        /// <remarks>The selector's result is returned as-is, including null. Exceptions from the selector propagate unchanged.</remarks>
        public T Model => _selectModel();

        /// <summary>How the current parent model was obtained.</summary>
        public SavenLoadStatus LoadStatus => _parent.LoadStatus;

        /// <summary>The current path of the parent save file. Read the path just before use because it can change.</summary>
        public string FilePath => _parent.FilePath;

        /// <summary>Returns whether the parent has a save file.</summary>
        public bool HasSaveFile() => _parent.HasSaveFile();

        /// <summary>Raised before the parent saves.</summary>
        /// <remarks>Subscription is forwarded directly to the parent save event. This event does not signal child changes.</remarks>
        public event Action BeforeSave
        {
            add => _parent.BeforeSave += value;
            remove => _parent.BeforeSave -= value;
        }

        /// <summary>Raised when the parent save finishes, with a flag indicating success.</summary>
        /// <remarks>Subscription is forwarded directly to the parent save event. This event does not signal child changes.</remarks>
        public event Action<bool> SaveCompleted
        {
            add => _parent.SaveCompleted += value;
            remove => _parent.SaveCompleted -= value;
        }

        /// <summary>Raised after the parent resets and installs its default model.</summary>
        /// <remarks>Subscription is forwarded directly to the parent reset event. This event does not signal child changes.</remarks>
        public event Action ResetCompleted
        {
            add => _parent.ResetCompleted += value;
            remove => _parent.ResetCompleted -= value;
        }

        /// <summary>Raised after recovery or cloud restoration replaces the parent model.</summary>
        /// <remarks>Subscription is forwarded directly to the parent reload event. This event does not signal child changes.</remarks>
        public event Action Reloaded
        {
            add => _parent.Reloaded += value;
            remove => _parent.Reloaded -= value;
        }
    }

    internal interface ISaveStatePartParent
    {
        SavenLoadStatus LoadStatus { get; }
        string FilePath { get; }
        bool HasSaveFile();
        event Action BeforeSave;
        event Action<bool> SaveCompleted;
        event Action ResetCompleted;
        event Action Reloaded;
    }
}
