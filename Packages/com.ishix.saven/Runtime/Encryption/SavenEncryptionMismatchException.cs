using System;
using System.Globalization;

namespace Saven
{
    /// <summary>The encryption format of the save differs from the store's configured format.</summary>
    public sealed class SavenEncryptionMismatchException : NotSupportedException
    {
        public uint SavedEncryptionId { get; }
        public uint? ConfiguredEncryptionId { get; }

        internal SavenEncryptionMismatchException(uint savedId, uint? configuredId)
            : base(FormattableString.Invariant(
                $"Encryption mismatch (saved ID {savedId}, configured ID {configuredId?.ToString(CultureInfo.InvariantCulture) ?? "none"})."))
        {
            SavedEncryptionId = savedId;
            ConfiguredEncryptionId = configuredId;
        }
    }
}
