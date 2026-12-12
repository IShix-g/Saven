using System;
using System.IO;
using System.Security.Cryptography;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#elif UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;
#endif

namespace Saven
{
    sealed class DeviceSaveProtector : ISaveProtector
    {
        // Keychain and Keystore use the same AES-GCM record layout and authentication context.
        internal const uint DeviceEncryptionId = 1;

        internal sealed class MissingKeyException : CryptographicException
        {
            internal MissingKeyException() : base("The device key for this save is missing.") { }
        }

        internal sealed class AuthenticationException : CryptographicException
        {
            internal AuthenticationException() : base("The encrypted save could not be authenticated.") { }
        }

        readonly string _keyAlias;

        public DeviceSaveProtector(string keyAlias) => _keyAlias = keyAlias;

        public uint EncryptionId => DeviceEncryptionId;

        public byte[] Encrypt(byte[] plaintext) => Transform(plaintext, encrypt: true);

        public byte[] Decrypt(byte[] ciphertext) => Transform(ciphertext, encrypt: false);

        byte[] Transform(byte[] data, bool encrypt)
        {
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
#if UNITY_IOS
            var status = SavenTransform(_keyAlias, data, data.Length, encrypt ? 1 : 0,
                out var pointer, out var length);
            try
            {
                CheckStatus(status);
                if (length == 0)
                    return Array.Empty<byte>();

                var result = new byte[length];
                Marshal.Copy(pointer, result, 0, length);
                return result;
            }
            finally
            {
                SavenFree(pointer);
            }
#else
            var input = new sbyte[data.Length];
            Buffer.BlockCopy(data, 0, input, 0, data.Length);
            using var plugin = new AndroidJavaClass("com.ishix.saven.SaveCrypto");
            using var response = plugin.CallStatic<AndroidJavaObject>("transform", _keyAlias, input, encrypt);
            CheckStatus(response.Get<int>("status"));
            var output = response.Get<sbyte[]>("data");
            var result = new byte[output.Length];
            Buffer.BlockCopy(output, 0, result, 0, output.Length);
            return result;
#endif
#else
            throw new PlatformNotSupportedException("Device save encryption is available in iOS and Android Players.");
#endif
        }

#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
        static void CheckStatus(int status)
        {
            if (status == 0)
                return;
            if (status == 1)
                throw new InvalidDataException("The encrypted save could not be authenticated.", new AuthenticationException());
            if (status == 2)
                throw new MissingKeyException();
            throw new CryptographicException("The device could not use its save encryption key.");
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern int SavenTransform(string alias, [In] byte[] data, int length, int encrypt,
            out IntPtr output, out int outputLength);

        [DllImport("__Internal")]
        static extern void SavenFree(IntPtr pointer);
#endif
    }
}
