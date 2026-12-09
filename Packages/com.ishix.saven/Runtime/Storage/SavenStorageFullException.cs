using System.IO;

namespace Saven
{
    /// <summary>Writing the save failed because its storage volume ran out of space.</summary>
    public sealed class SavenStorageFullException : IOException
    {
        internal SavenStorageFullException(IOException cause)
            : base("There is not enough space to write the save.", cause) { }

        internal static bool IsDiskFull(IOException error)
        {
            // Unity's POSIX runtime maps ENOSPC to ERROR_HANDLE_DISK_FULL.
            return error.HResult is unchecked((int)0x80070027) or unchecked((int)0x80070070)
                || (Path.DirectorySeparatorChar == '/' && error.HResult == 28);
        }
    }
}
