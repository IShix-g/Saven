using System;

namespace Saven
{
    /// <summary>Call from the game's Unity pause callback on the main thread.</summary>
    public sealed class SaveOnPause<T> where T : class
    {
        readonly SaveSession<T> _session;
        bool _paused;

        public SaveOnPause(SaveSession<T> session)
            => _session = session ?? throw new ArgumentNullException(nameof(session));

        public bool Enabled { get; set; } = true;

        /// <summary>Returns true if this transition successfully saved the session.</summary>
        public bool HandlePause(bool paused)
        {
            if (_paused == paused)
                return false;

            _paused = paused;
            if (!paused || !Enabled)
                return false;

            _session.Save(SavenSaveTrigger.Pause);
            return true;
        }
    }
}
