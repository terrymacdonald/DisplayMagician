using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace DisplayMagicianShared
{
    public static class AtomicFile
    {
        // File.ReadAllText detects the BOM on older UTF-16 config files.
        public static Encoding JsonEncoding { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void WriteAllText(string fileName, string contents, Encoding encoding)
        {
            WriteAllText(fileName, contents, encoding, null);
        }

        public static void WriteAllText(string fileName, string contents, Encoding encoding, Action<string> validate, bool preserveBackup = false)
        {
            string directory = Path.GetDirectoryName(fileName);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            string temporaryFileName = $"{fileName}.{Guid.NewGuid():N}.tmp";
            string backupFileName = $"{fileName}.bak";

            try
            {
                using (FileStream stream = new FileStream(temporaryFileName, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                using (StreamWriter writer = new StreamWriter(stream, encoding))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }

                validate?.Invoke(File.ReadAllText(temporaryFileName, encoding));
                if (File.Exists(fileName))
                {
                    if (!preserveBackup && validate != null)
                    {
                        try
                        {
                            validate(File.ReadAllText(fileName, encoding));
                        }
                        catch (Exception ex) when (ex is JsonException or InvalidDataException or DecoderFallbackException)
                        {
                            SharedLogger.logger.Warn(ex, $"AtomicFile/WriteAllText: Current data in {fileName} is invalid. Keeping the previous backup.");
                            File.Copy(fileName, $"{fileName}.invalid-{Guid.NewGuid():N}.bak");
                            preserveBackup = true;
                        }
                    }
                    try
                    {
                        File.Replace(temporaryFileName, fileName, preserveBackup ? null : backupFileName, ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        if (!preserveBackup)
                            File.Copy(fileName, backupFileName, overwrite: true);
                        File.Move(temporaryFileName, fileName, overwrite: true);
                    }
                }
                else
                {
                    File.Move(temporaryFileName, fileName);
                }
            }
            finally
            {
                if (File.Exists(temporaryFileName))
                    File.Delete(temporaryFileName);
            }
        }

        public static T ReadWithBackup<T>(string fileName, Encoding encoding, Func<string, T> read, Func<string, bool> confirmRestore) where T : class
        {
            string backup = $"{fileName}.bak";
            try
            {
                return read(File.ReadAllText(fileName, encoding));
            }
            catch (Exception primaryError) when (primaryError is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or DecoderFallbackException)
            {
                if (!File.Exists(backup))
                {
                    if (primaryError is FileNotFoundException || primaryError is DirectoryNotFoundException)
                        return null;
                    throw;
                }

                string backupData = File.ReadAllText(backup, encoding);
                T restored = read(backupData);
                SharedLogger.logger.Warn(primaryError, $"AtomicFile/ReadWithBackup: Could not read {fileName}. A validated backup is available at {backup}.");
                if (!confirmRestore(backup))
                    throw new InvalidDataException($"The backup of {fileName} was left available for recovery.", primaryError);

                if (File.Exists(fileName))
                    File.Copy(fileName, $"{fileName}.invalid-{Guid.NewGuid():N}.bak");
                WriteAllText(fileName, backupData, encoding, validate: null, preserveBackup: true);
                SharedLogger.logger.Info($"AtomicFile/ReadWithBackup: Restored {fileName} from {backup}.");
                return restored;
            }
        }
    }
}
