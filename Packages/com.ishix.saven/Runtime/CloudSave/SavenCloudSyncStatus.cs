namespace Saven
{
    /// <summary>How the committed local and downloaded cloud saves relate to their last shared save.</summary>
    public enum SavenCloudSyncStatus
    {
        /// <summary>Neither the device nor the cloud has a save.</summary>
        NoData,
        /// <summary>Both saves match the last shared save.</summary>
        InSync,
        /// <summary>Only the local save changed since the last shared save.</summary>
        LocalAhead,
        /// <summary>Only the cloud save changed since the last shared save.</summary>
        CloudAhead,
        /// <summary>Both saves changed, both exist with no shared save to compare, or an interrupted restore could not be confirmed.</summary>
        Conflict,
        /// <summary>Only the cloud has a save.</summary>
        CloudOnly,
        /// <summary>Only the device has a save.</summary>
        LocalOnly,
        /// <summary>The local save was reset, and no upload or restore has been recorded since.</summary>
        Reset,

        /// <summary>The local save awaits load recovery. Sync status has not been compared.</summary>
        RecoveryPending
    }
}
