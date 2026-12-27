using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ProtoBuf;

namespace DisplayMagician.GameLibraries
{
    internal static class UbisoftCache
    {
        internal static UplayCachedGameCollection Read(string path)
        {
            using FileStream file = File.OpenRead(path);
            if (!path.EndsWith(".vdat", StringComparison.OrdinalIgnoreCase))
                return Serializer.Deserialize<UplayCachedGameCollection>(file);

            CacheFile cache = Serializer.Deserialize<CacheFile>(file);
            EncryptedContent content = cache?.Content;
            EncryptionParameters parameters = content?.Header?.Parameters;
            if (content?.Header?.Version != 1 || parameters?.Algorithm != 1)
                throw new InvalidDataException("Unsupported Ubisoft cache encryption format.");
            if (parameters.KeyId == null || !Regex.IsMatch(parameters.KeyId, @"\A[0-9a-fA-F]{32}\z") ||
                parameters.Nonce?.Length != 12 || parameters.Tag?.Length != 16 || content.Data == null)
                throw new InvalidDataException("Invalid Ubisoft cache encryption parameters.");

            string keyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Ubisoft Game Launcher", "store", parameters.KeyId + ".bin");
            byte[] key = null;
            byte[] plaintext = new byte[content.Data.Length];
            try
            {
                key = ProtectedData.Unprotect(File.ReadAllBytes(keyPath), null, DataProtectionScope.CurrentUser);
                if (key.Length != 32)
                    throw new CryptographicException("Ubisoft cache requires an AES-256 key.");
                using AesGcm aes = new AesGcm(key, 16);
                aes.Decrypt(parameters.Nonce, content.Data, parameters.Tag, plaintext);
                using MemoryStream decoded = new MemoryStream(plaintext, false);
                return Serializer.Deserialize<UplayCachedGameCollection>(decoded);
            }
            finally
            {
                // Decrypted cache data and its per-user key must never be persisted or logged.
                if (key != null)
                    CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }

        [ProtoContract]
        private sealed class CacheFile
        {
            [ProtoMember(1)]
            public EncryptedContent Content { get; set; }
        }

        [ProtoContract]
        private sealed class EncryptedContent
        {
            [ProtoMember(1)]
            public EncryptionHeader Header { get; set; }
            [ProtoMember(2, OverwriteList = true)]
            public byte[] Data { get; set; }
        }

        [ProtoContract]
        private sealed class EncryptionHeader
        {
            [ProtoMember(1)]
            public uint Version { get; set; }
            [ProtoMember(2)]
            public EncryptionParameters Parameters { get; set; }
        }

        [ProtoContract]
        private sealed class EncryptionParameters
        {
            [ProtoMember(1)]
            public uint Algorithm { get; set; }
            [ProtoMember(2)]
            public string KeyId { get; set; }
            [ProtoMember(3, OverwriteList = true)]
            public byte[] Nonce { get; set; }
            [ProtoMember(4, OverwriteList = true)]
            public byte[] Tag { get; set; }
        }
    }
}
