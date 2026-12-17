using System;

namespace Saven
{
    /// <summary>Call from the game's Unity pause callback on the main thread.</summary>
    public sealed class SaveOnPause<T> where T : class
    {
        readonly SaveSession<T> _session;
        bool _paused;

        /// <summary>Creates a handler that saves <paramref name="session"/> when the application is paused.</summary>
        public SaveOnPause(SaveSession<T> session)
            => _session = session ?? throw new ArgumentNullException(nameof(session));

        /// <summary>Whether a pause saves the session. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Saves the session when the application enters the paused state.</summary>
        /// <param name="paused">Pass true on pause and false on resume.</param>
        /// <returns>True after a successful save. Returns false on resume, on repeated notifications,
        /// or when saving on pause is disabled.</returns>
        /// <remarks>Save failures throw an exception.</remarks>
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
