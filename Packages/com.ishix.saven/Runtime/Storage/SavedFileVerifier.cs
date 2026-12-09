using System;
using System.Buffers;
using System.IO;
using System.Security.Cryptography;

namespace Saven
{
    static class SavedFileVerifier
    {
        const int _bufferSize = 32 * 1024;

        // Takes ownership of the stream opened for this save generation.
        public static bool MatchesHash(Stream stream, byte[] expectedHash, Func<bool> isCancelled)
        {
            using (stream)
            using (var hash = SHA256.Create())
            {
                var pool = ArrayPool<byte>.Shared;
                var buffer = pool.Rent(_bufferSize);
                try
                {
                    int count;
                    while (!isCancelled() && (count = stream.Read(buffer, 0, _bufferSize)) != 0)
                        hash.TransformBlock(buffer, 0, count, null, 0);

                    if (isCancelled())
                        return false;

                    hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    return hash.Hash.AsSpan().SequenceEqual(expectedHash);
                }
                finally
                {
                    pool.Return(buffer, clearArray: true);
                }
            }
        }
    }
}
