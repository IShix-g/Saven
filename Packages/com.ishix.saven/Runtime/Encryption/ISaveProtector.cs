namespace Saven
{
    /// <summary>Protects local save records. Saven calls the protector on the game thread.</summary>
    public interface ISaveProtector
    {
        /// <summary>Stable on-disk identifier. Custom protectors use 65536 or greater and change IDs for incompatible keys or formats.</summary>
        uint EncryptionId { get; }

        /// <summary>Encrypts the input and returns a non-empty buffer. Encrypted save headers may be at most 4096 bytes.</summary>
        byte[] Encrypt(byte[] plaintext);

        /// <summary>Decrypts the input and returns a non-empty buffer.</summary>
        /// <remarks>Throw <see cref="System.IO.InvalidDataException"/> for an incorrect key or tampered data to permit backup recovery.
        /// Other exceptions report a temporary read failure and stop automatic recovery.</remarks>
        byte[] Decrypt(byte[] ciphertext);
    }
}
