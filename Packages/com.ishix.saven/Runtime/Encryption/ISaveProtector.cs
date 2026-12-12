namespace Saven
{
    public interface ISaveProtector
    {
        /// <summary>Stable on-disk identifier for the encryption format, shared by compatible protectors.</summary>
        uint EncryptionId { get; }

        byte[] Encrypt(byte[] plaintext);

        // Throw InvalidDataException for authentication failures to permit backup recovery.
        // Other exceptions prevent the store from replacing existing data.
        byte[] Decrypt(byte[] ciphertext);
    }
}
