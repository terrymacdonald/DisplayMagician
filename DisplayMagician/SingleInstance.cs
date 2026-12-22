using DisplayMagician.UIForms;
using DisplayMagicianShared;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DisplayMagician
{
    public static class SingleInstance
    {
        public static string UniqueName { get; set; } = "DisplayMagician";

        private const int TokenLogonSid = 28;
        private const int MaximumCommandBytes = 16 * 1024;
        private const int MaximumPendingCommands = 32;
        private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(3);
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly object _pendingCommandLock = new object();
        private static readonly Queue<string[]> _pendingCommands = new Queue<string[]>();
        private static Mutex _mutexApplication;
        private static bool _readyForCommands;

        public static bool LaunchOrReturn(string[] args) => LaunchOrReturn(args, out _);

        public static bool LaunchOrReturn(string[] args, out bool forwarded)
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            SecurityIdentifier logonSid = GetLogonSid(identity);
            if (logonSid == null)
                throw new InvalidOperationException("DisplayMagician could not identify the current Windows logon session.");

            using Process process = Process.GetCurrentProcess();
            string instanceName = $"{UniqueName}_{process.SessionId}_{logonSid.Value}";
            string pipeName = $"Pipe_{instanceName}";
            _mutexApplication = new Mutex(false, $@"Local\Mutex_{instanceName}", out bool firstInstance);
            forwarded = false;
            if (firstInstance)
            {
                PipeSecurity security = new PipeSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new PipeAccessRule(logonSid, PipeAccessRights.FullControl, AccessControlType.Allow));
                _ = ListenAsync(pipeName, security, logonSid, identity.User);
                return true;
            }

            try
            {
                forwarded = SendAsync(pipeName, args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "SingleInstance/LaunchOrReturn: Could not forward the command to the running instance.");
            }
            return false;
        }

        private static SecurityIdentifier GetLogonSid(WindowsIdentity identity)
        {
            NativeMethods.GetTokenInformation(identity.AccessToken, TokenLogonSid, IntPtr.Zero, 0, out int length);
            if (length <= 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            IntPtr buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!NativeMethods.GetTokenInformation(identity.AccessToken, TokenLogonSid, buffer, length, out _))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                LogonTokenGroups group = Marshal.PtrToStructure<LogonTokenGroups>(buffer);
                return group.Count == 1 ? new SecurityIdentifier(group.Sid) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LogonTokenGroups
        {
            public uint Count;
            public IntPtr Sid;
            public uint Attributes;
        }

        private static async Task<bool> SendAsync(string pipeName, string[] args)
        {
            using MemoryStream message = new MemoryStream();
            new DataContractJsonSerializer(typeof(Payload)).WriteObject(message, new Payload { CommandLineArguments = args.ToList() });
            if (message.Length > MaximumCommandBytes)
                return false;

            using CancellationTokenSource deadline = new CancellationTokenSource(CommandTimeout);
            CancellationToken token = deadline.Token;
            using NamedPipeClientStream pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(token).ConfigureAwait(false);
            byte[] header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, (int)message.Length);
            await pipe.WriteAsync(header, token).ConfigureAwait(false);
            await pipe.WriteAsync(message.GetBuffer().AsMemory(0, (int)message.Length), token).ConfigureAwait(false);

            byte[] acknowledgement = new byte[1];
            await pipe.ReadExactlyAsync(acknowledgement, token).ConfigureAwait(false);
            return acknowledgement[0] == 1;
        }

        private static async Task ListenAsync(string pipeName, PipeSecurity security, SecurityIdentifier logonSid, SecurityIdentifier userSid)
        {
            try
            {
                using NamedPipeServerStream pipe = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
                while (true)
                {
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    try
                    {
                        using CancellationTokenSource deadline = new CancellationTokenSource(CommandTimeout);
                        CancellationToken token = deadline.Token;
                        byte[] header = new byte[sizeof(int)];
                        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
                        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
                        if (length <= 0 || length > MaximumCommandBytes)
                            throw new InvalidDataException("Invalid command length.");

                        byte[] buffer = new byte[length];
                        await pipe.ReadExactlyAsync(buffer, token).ConfigureAwait(false);

                        bool authorised = false;
                        pipe.RunAsClient(() =>
                        {
                            using WindowsIdentity caller = WindowsIdentity.GetCurrent(true);
                            authorised = caller != null && Equals(caller.User, userSid) && Equals(GetLogonSid(caller), logonSid);
                        });
                        if (!authorised)
                        {
                            logger.Warn("SingleInstance/ListenAsync: Rejected a command outside the current user and logon session.");
                            continue;
                        }

                        using MemoryStream message = new MemoryStream(buffer);
                        Payload payload = (Payload)new DataContractJsonSerializer(typeof(Payload)).ReadObject(message);
                        bool accepted = payload?.CommandLineArguments != null
                            && DispatchCommandLineArguments(payload.CommandLineArguments.ToArray());
                        await pipe.WriteAsync(new byte[] { accepted ? (byte)1 : (byte)0 }, token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "SingleInstance/ListenAsync: Could not read or acknowledge a forwarded command.");
                    }
                    finally
                    {
                        pipe.Disconnect();
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "SingleInstance/ListenAsync: The single-instance command listener could not continue.");
            }
        }

        public static void MarkReadyForCommands()
        {
            lock (_pendingCommandLock)
            {
                _readyForCommands = true;
                while (_pendingCommands.TryDequeue(out string[] args))
                    DispatchCommandLineArguments(args);
            }
        }

        private static bool DispatchCommandLineArguments(string[] args)
        {
            lock (_pendingCommandLock)
            {
                if (!_readyForCommands)
                {
                    if (_pendingCommands.Count >= MaximumPendingCommands)
                        return false;
                    _pendingCommands.Enqueue(args);
                    return true;
                }
            }

            MainForm mainForm = Program.AppMainForm;
            if (mainForm == null || mainForm.IsDisposed || !mainForm.IsHandleCreated)
                return false;

            mainForm.BeginInvoke(new Action(async () => await ExecuteCommandAsync(args)));
            return true;
        }

        private static async Task ExecuteCommandAsync(string[] args)
        {
            try
            {
                if (args.Any(argument => string.Equals(argument, Program.TestUpdateFeedCommandLineOption, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(Program.AppMainForm, "Exit DisplayMagician from the tray, then launch it again with the test update feed.",
                        "Restart Required for Test Feed", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], nameof(DisplayMagicianStartupAction.CreateProfile), StringComparison.OrdinalIgnoreCase))
                    {
                        Program.CreateProfile();
                        return;
                    }

                    bool isShortcut = string.Equals(args[i], nameof(DisplayMagicianStartupAction.RunShortcut), StringComparison.OrdinalIgnoreCase);
                    bool isProfile = string.Equals(args[i], nameof(DisplayMagicianStartupAction.ChangeProfile), StringComparison.OrdinalIgnoreCase);
                    if (!isShortcut && !isProfile)
                        continue;

                    if (i + 1 < args.Length && Guid.TryParse(args[i + 1], out Guid id))
                    {
                        if (isShortcut)
                            await Program.RunShortcutAsync(id.ToString());
                        else
                            await Program.RunProfileAsync(id.ToString());
                    }
                    else
                    {
                        logger.Warn($"SingleInstance/ExecuteCommandAsync: Invalid identifier for forwarded command {args[i]}.");
                    }
                    return;
                }

                Program.AppMainForm.openApplicationWindow();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "SingleInstance/ExecuteCommandAsync: Could not execute the forwarded command.");
            }
        }

        private static class NativeMethods
        {
            [DllImport("advapi32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetTokenInformation(SafeAccessTokenHandle token, int infoClass, IntPtr info, int length, out int requiredLength);
        }
    }

    [DataContract]
    public class Payload
    {
        [DataMember]
        public List<string> CommandLineArguments { get; set; } = new List<string>();
    }
}
