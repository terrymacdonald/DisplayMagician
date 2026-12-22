using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayMagician.Messaging
{
    internal static class UpdateInstaller
    {
        private const long MaximumInstallerBytes = 2L * 1024 * 1024 * 1024;
        private static readonly Guid AuthenticodeFilePolicy = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public static async Task DownloadAndLaunchAsync(HttpClient httpClient, ClientSyncUpdate update, bool testFeed, CancellationToken cancellationToken)
        {
            string publisherKey = testFeed ? "TestUpdatePublisher" : "ProductionUpdatePublisher";
            string[] expectedPublishers = typeof(UpdateInstaller).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Where(attribute => attribute.Key == publisherKey || (!testFeed && attribute.Key == "NextProductionUpdatePublisher"))
                .Select(attribute => attribute.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            if (expectedPublishers.Length == 0)
                throw new InvalidOperationException("This build has no trusted publisher configured for the selected update feed.");

            if (!Uri.TryCreate(update.Url, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(update.Checksum?.HashingAlgorithm, "SHA256", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update did not specify an HTTPS installer and a SHA-256 checksum.");
            byte[] expectedHash = Convert.FromHexString(update.Checksum.Value);
            if (expectedHash.Length != 32)
                throw new InvalidDataException("The update checksum is invalid.");

            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(10));
            string folder = Path.Combine(Path.GetTempPath(), $"DisplayMagician-update-{Guid.NewGuid():N}");
            string installer = Path.Combine(folder, "DisplayMagicianSetup.exe");
            bool launched = false;
            try
            {
                Directory.CreateDirectory(folder);
                using HttpResponseMessage response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps
                    || response.Content.Headers.ContentLength > MaximumInstallerBytes)
                    throw new InvalidDataException("The update download is not an HTTPS response within the installer size limit.");

                using Stream source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                using (FileStream destination = new FileStream(installer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                {
                    byte[] buffer = new byte[65536];
                    int count;
                    while ((count = await source.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
                    {
                        if (destination.Length + count > MaximumInstallerBytes)
                            throw new InvalidDataException("The update installer exceeded the download size limit.");
                        await destination.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
                    }
                }

                // Keep write and delete access blocked while hashing, verifying and handing off the same file.
                using FileStream verifiedFile = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
                byte[] actualHash = await SHA256.HashDataAsync(verifiedFile, deadline.Token).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                    throw new InvalidDataException("The installer checksum does not match the update information.");
                VerifyPublisher(installer, expectedPublishers);
                if (!Version.TryParse(FileVersionInfo.GetVersionInfo(installer).FileVersion, out Version installerVersion)
                    || !Version.TryParse(update.Version, out Version requestedVersion) || installerVersion != requestedVersion)
                    throw new InvalidDataException("The signed installer version does not match the requested update.");
                deadline.Token.ThrowIfCancellationRequested();

                using Process process = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas", WorkingDirectory = folder });
                if (process == null)
                    throw new InvalidOperationException("Windows could not start the verified installer.");
                launched = true;
                logger.Info($"UpdateInstaller/DownloadAndLaunchAsync: Started verified update {update.Version} from {installer}.");
            }
            finally
            {
                if (!launched)
                {
                    try
                    {
                        File.Delete(installer);
                        if (Directory.Exists(folder))
                            Directory.Delete(folder);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        logger.Warn(ex, $"UpdateInstaller/DownloadAndLaunchAsync: Could not clean up {folder}.");
                    }
                }
            }
        }

        internal static void VerifyPublisher(string path, IReadOnlyCollection<string> expectedPublishers)
        {
            WinTrustFile file = new WinTrustFile { Size = (uint)Marshal.SizeOf<WinTrustFile>(), Path = path };
            IntPtr filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFile>());
            Marshal.StructureToPtr(file, filePointer, false);
            WinTrustData data = new WinTrustData
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>(),
                UIChoice = 2, // WTD_UI_NONE
                RevocationChecks = 1, // WTD_REVOKE_WHOLECHAIN
                UnionChoice = 1, // WTD_CHOICE_FILE
                File = filePointer,
                StateAction = 1, // WTD_STATEACTION_VERIFY
                ProviderFlags = 0x80, // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
            };
            Guid policy = AuthenticodeFilePolicy;
            try
            {
                int status = NativeMethods.WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
                if (status != 0)
                    throw new InvalidDataException($"The installer failed Windows signature verification (0x{status:X8}).");

                IntPtr provider = NativeMethods.WTHelperProvDataFromStateData(data.StateData);
                IntPtr signer = provider == IntPtr.Zero ? IntPtr.Zero : NativeMethods.WTHelperGetProvSignerFromChain(provider, 0, false, 0);
                IntPtr certificate = signer == IntPtr.Zero ? IntPtr.Zero : NativeMethods.WTHelperGetProvCertFromChain(signer, 0);
                if (certificate == IntPtr.Zero)
                    throw new InvalidDataException("Windows did not return an installer signing certificate.");

                SignerCertificate signerCertificate = Marshal.PtrToStructure<SignerCertificate>(certificate);
                if (signerCertificate.Certificate == IntPtr.Zero)
                    throw new InvalidDataException("Windows returned an empty installer signing certificate.");
                using X509Certificate2 actual = new X509Certificate2(signerCertificate.Certificate);
                if (!expectedPublishers.Contains(actual.SubjectName.Name, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The installer was signed by an unexpected publisher ({actual.Subject}).");
            }
            finally
            {
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                int closeStatus = NativeMethods.WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
                if (closeStatus != 0)
                    logger.Warn($"UpdateInstaller/VerifyPublisher: Could not close signature verification state (0x{closeStatus:X8}).");
                Marshal.DestroyStructure<WinTrustFile>(filePointer);
                Marshal.FreeHGlobal(filePointer);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFile
        {
            public uint Size;
            public string Path;
            public IntPtr Handle;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UIChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr URLReference;
            public uint ProviderFlags;
            public uint UIContext;
            public IntPtr SignatureSettings;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SignerCertificate
        {
            public uint Size;
            public IntPtr Certificate;
        }

        private static class NativeMethods
        {
            [DllImport("wintrust.dll", ExactSpelling = true)]
            internal static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);

            [DllImport("wintrust.dll", ExactSpelling = true)]
            internal static extern IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

            [DllImport("wintrust.dll", ExactSpelling = true)]
            internal static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint signer, [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterSignerIndex);

            [DllImport("wintrust.dll", ExactSpelling = true)]
            internal static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certificate);
        }
    }
}
