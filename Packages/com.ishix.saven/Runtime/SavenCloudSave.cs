using System;

namespace Saven
{
    /// <summary>A cloud save read for comparison before it is restored.</summary>
    public sealed class SavenCloudSave<T> where T : class
    {
        /// <summary>The deserialized model with the registered schema migration applied when needed.</summary>
        public T Model { get; }

        /// <summary>The save count recorded in the cloud binary.</summary>
        public long SaveCount { get; }

        /// <summary>The UTC save timestamp recorded in the cloud binary.</summary>
        public DateTime SavedUtc { get; }

        internal byte[] Binary { get; }

        internal SavenCloudSave(T model, long saveCount, DateTime savedUtc, byte[] binary)
        {
            Model = model;
            SaveCount = saveCount;
            SavedUtc = savedUtc;
            Binary = binary;
        }
    }
}
