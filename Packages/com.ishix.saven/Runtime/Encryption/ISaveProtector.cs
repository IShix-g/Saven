namespace Saven
{
    public interface ISaveProtector
    {
        byte[] Encrypt(byte[] plaintext);

        // Throw InvalidDataException for authentication failures to permit backup recovery.
        // Other exceptions prevent the store from replacing existing data.
        byte[] Decrypt(byte[] ciphertext);
    }
}
