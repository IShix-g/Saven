using System;
using System.Globalization;

namespace Saven
{
    /// <summary>The encryption format of the save differs from the store's configured format.</summary>
    public sealed class SavenEncryptionMismatchException : NotSupportedException
    {
        /// <summary>The encryption ID recorded in the save file.</summary>
        public uint SavedEncryptionId { get; }
        /// <summary>The <see cref="ISaveProtector.EncryptionId"/> of the store's protector, or null when the store has no protector.</summary>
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
