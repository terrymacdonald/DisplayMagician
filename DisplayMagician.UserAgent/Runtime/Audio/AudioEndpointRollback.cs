using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Runtime.InteropServices;
using WindowsAudioWrapper;
using WindowsAudioWrapper.Internal.CoreAudio;
using WindowsAudioWrapper.Models;

namespace DisplayMagician.UserAgent.Runtime
{
    internal sealed class AudioEndpointRollback
    {
        private static readonly Guid DeviceEnumeratorId = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid AudioEndpointPropertiesId = new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E");
        private static readonly PROPERTYKEY EndpointFormatKey = new PROPERTYKEY(new Guid("F19F064D-082C-4E27-BC73-6882A1BB8E4C"), 0);
        private static readonly PROPERTYKEY DisableEffectsKey = new PROPERTYKEY(AudioEndpointPropertiesId, 5);
        private static readonly PROPERTYKEY RecordingChannelMaskKey = new PROPERTYKEY(new Guid("14242002-0320-4DE4-9555-A7D82B73C286"), 3);
        private const int ComClassContext = 23;
        private const int ReadPropertyStore = 0;
        private const int WritePropertyStore = 2;
        private const ushort EmptyProperty = 0;
        private const ushort BlobProperty = 65;
        private const ushort BooleanProperty = 11;

        internal static string Capture(IWindowsAudioController controller, AudioProfile profile)
        {
            AudioEndpointRollback rollback = new AudioEndpointRollback();
            IMMDeviceEnumerator enumerator = CreateEnumerator();

            if (profile.Playback.IsPlaybackEnabled)
            {
                PlaybackAudioProfile playback = profile.Playback;
                IReadOnlyList<AudioEndpointInfo> devices = controller.GetPlaybackDevices(AudioDeviceState.All);
                List<PROPERTYKEY> properties = new List<PROPERTYKEY>();
                if (playback.IsSpeakerConfigurationEnabled && playback.SpeakerConfiguration.IsConfigured)
                {
                    properties.Add(new PROPERTYKEY(AudioEndpointPropertiesId, 3));
                    properties.Add(new PROPERTYKEY(AudioEndpointPropertiesId, 6));
                }

                rollback.CaptureEndpoint(enumerator, devices, playback.MultimediaDevice, playback.IsVolumeEnabled || playback.IsChannelVolumeEnabled,
                    playback.IsMuteEnabled, playback.IsFormatEnabled && playback.StreamFormat.SampleRate > 0,
                    playback.IsAudioEnhancementsEnabled && playback.AudioEnhancements.AreEnhancementsSupported, properties);
                rollback.CaptureEndpoint(enumerator, devices, playback.ConsoleDevice);
                rollback.CaptureEndpoint(enumerator, devices, playback.CommunicationsDevice);
            }

            if (profile.Recording.IsRecordingEnabled)
            {
                RecordingAudioProfile recording = profile.Recording;
                IReadOnlyList<AudioEndpointInfo> devices = controller.GetRecordingDevices(AudioDeviceState.All);
                List<PROPERTYKEY> properties = new List<PROPERTYKEY>();
                if (recording.IsFormatEnabled && recording.StreamFormat.ChannelMask > 0)
                    properties.Add(RecordingChannelMaskKey);

                rollback.CaptureEndpoint(enumerator, devices, recording.MultimediaDevice, recording.IsVolumeEnabled || recording.IsChannelVolumeEnabled,
                    recording.IsMuteEnabled, recording.IsFormatEnabled && recording.StreamFormat.SampleRate > 0,
                    recording.IsAudioEnhancementsEnabled && recording.AudioEnhancements.AreEnhancementsSupported, properties);
                rollback.CaptureEndpoint(enumerator, devices, recording.ConsoleDevice);
                rollback.CaptureEndpoint(enumerator, devices, recording.CommunicationsDevice);
            }

            return rollback._endpoints.Count == 0 ? string.Empty : JsonSerializer.Serialize(rollback._endpoints);
        }

        private readonly List<EndpointSnapshot> _endpoints = new List<EndpointSnapshot>();

        private sealed class EndpointSnapshot
        {
            public string DeviceId { get; set; } = string.Empty;
            public float? Volume { get; set; }
            public float[]? ChannelVolumes { get; set; }
            public bool? Muted { get; set; }
            public byte[]? EndpointFormat { get; set; }
            public byte[]? MixFormat { get; set; }
            public List<PropertySnapshot> Properties { get; set; } = new List<PropertySnapshot>();
            public List<EffectSnapshot> Effects { get; set; } = new List<EffectSnapshot>();
        }

        private sealed record PropertySnapshot(Guid FormatId, uint PropertyId, byte[]? Value);
        private sealed record EffectSnapshot(Guid Id, AudioEffectState State);

        internal static bool Restore(string snapshotJson)
        {
            bool restored = true;
            try
            {
                List<EndpointSnapshot> endpoints = JsonSerializer.Deserialize<List<EndpointSnapshot>>(snapshotJson)
                    ?? throw new InvalidOperationException("The endpoint recovery snapshot is empty.");
                IMMDeviceEnumerator enumerator = CreateEnumerator();
                foreach (EndpointSnapshot endpoint in endpoints)
                {
                    try
                    {
                        RestoreEndpoint(enumerator, endpoint);
                    }
                    catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
                    {
                        restored = false;
                        SharedLogger.logger.Warn(ex, $"AudioEndpointRollback/Restore: Could not restore settings for endpoint {endpoint.DeviceId}.");
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or JsonException or ArgumentException)
            {
                SharedLogger.logger.Warn(ex, "AudioEndpointRollback/Restore: Could not load the audio endpoint recovery snapshot.");
                return false;
            }
            return restored;
        }

        private static void RestoreEndpoint(IMMDeviceEnumerator enumerator, EndpointSnapshot endpoint)
        {
            if (string.IsNullOrWhiteSpace(endpoint.DeviceId))
                throw new InvalidOperationException("An audio recovery endpoint has no device ID.");

            Marshal.ThrowExceptionForHR(enumerator.GetDevice(endpoint.DeviceId, out IMMDevice device));
            if (endpoint.EndpointFormat != null && endpoint.MixFormat != null)
            {
                if (endpoint.EndpointFormat.Length < Marshal.SizeOf<WAVEFORMATEX>() || endpoint.MixFormat.Length < Marshal.SizeOf<WAVEFORMATEX>())
                    throw new InvalidOperationException("The saved audio endpoint format is invalid.");
                (byte[] currentEndpoint, byte[] currentMix) = ReadFormats(device);
                if (!currentEndpoint.SequenceEqual(endpoint.EndpointFormat) || !currentMix.SequenceEqual(endpoint.MixFormat))
                {
                    IAudioPolicy policy = (IAudioPolicy)new AudioPolicyClient();
                    Marshal.ThrowExceptionForHR(policy.SetDeviceFormat(endpoint.DeviceId, endpoint.EndpointFormat, endpoint.MixFormat));
                }
            }

            if (endpoint.Properties.Count != 0)
            {
                Marshal.ThrowExceptionForHR(device.OpenPropertyStore(WritePropertyStore, out IPropertyStore store));
                bool changed = false;
                foreach (PropertySnapshot property in endpoint.Properties)
                {
                    PROPERTYKEY key = new PROPERTYKEY(property.FormatId, property.PropertyId);
                    byte[]? actual = ReadProperty(store, key);
                    if (property.Value == null ? actual == null : actual != null && property.Value.SequenceEqual(actual))
                        continue;

                    PROPVARIANT value = default;
                    try
                    {
                        if (property.Value != null)
                            Marshal.ThrowExceptionForHR(StgDeserializePropVariant(property.Value, (uint)property.Value.Length, out value));
                        Marshal.ThrowExceptionForHR(store.SetValue(in key, in value));
                        changed = true;
                    }
                    finally
                    {
                        PropVariantClear(ref value);
                    }
                }
                if (changed)
                    Marshal.ThrowExceptionForHR(store.Commit());
            }

            if (endpoint.Effects.Count != 0 && !WithAudioEffects(device, (manager, effects) =>
            {
                foreach (EffectSnapshot effect in endpoint.Effects)
                {
                    if (!effects.Any(current => current.id == effect.Id && current.state == effect.State))
                        Marshal.ThrowExceptionForHR(manager.SetAudioEffectState(effect.Id, effect.State));
                }
            }))
            {
                throw new InvalidOperationException("The audio effects manager is no longer available.");
            }

            if (endpoint.Volume.HasValue || endpoint.Muted.HasValue)
            {
                IAudioEndpointVolume volume = Activate<IAudioEndpointVolume>(device);
                if (endpoint.Volume.HasValue)
                {
                    Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(endpoint.Volume.Value, Guid.Empty));
                    if (endpoint.ChannelVolumes != null)
                    {
                        Marshal.ThrowExceptionForHR(volume.GetChannelCount(out uint channelCount));
                        if (channelCount != endpoint.ChannelVolumes.Length)
                            throw new InvalidOperationException("The number of audio channels differs from the saved endpoint.");
                        for (uint channel = 0; channel < channelCount; channel++)
                            Marshal.ThrowExceptionForHR(volume.SetChannelVolumeLevelScalar(channel, endpoint.ChannelVolumes[channel], Guid.Empty));
                    }
                }
                if (endpoint.Muted.HasValue)
                    Marshal.ThrowExceptionForHR(volume.SetMute(endpoint.Muted.Value, Guid.Empty));
            }
        }

        private void CaptureEndpoint(IMMDeviceEnumerator enumerator, IReadOnlyList<AudioEndpointInfo> devices, AudioEndpointReference? reference,
            bool volume = false, bool mute = false, bool format = false, bool enhancements = false, List<PROPERTYKEY>? properties = null)
        {
            if (reference == null)
                return;

            properties ??= new List<PROPERTYKEY>();
            foreach (var property in reference.ApoFxProperties)
            {
                if (property.Value == null || !(property.Value.StartsWith("int:", StringComparison.Ordinal) || property.Value.StartsWith("hex:", StringComparison.Ordinal)))
                    continue;
                string[] parts = property.Key.Split(',');
                if (parts.Length == 2 && Guid.TryParse(parts[0], out Guid id) && uint.TryParse(parts[1], out uint index))
                    properties.Add(new PROPERTYKEY(id, index));
            }
            if (!volume && !mute && !format && !enhancements && properties.Count == 0)
                return;

            // Resolve the saved endpoint using the wrapper's identity rules. Recovery uses the captured Windows ID.
            AudioEndpointInfo? endpoint = null;
            foreach (var identity in new (string? Value, Func<AudioEndpointInfo, string?> Read)[]
            {
                (reference.DeviceId, device => device.DeviceId),
                (reference.ContainerId, device => device.ContainerId),
                (reference.FullName, device => device.FullName),
                (reference.FriendlyName, device => device.FriendlyName)
            })
            {
                if (string.IsNullOrWhiteSpace(identity.Value))
                    continue;
                endpoint = devices.SingleOrDefault(device => (reference.Flow == AudioFlow.Unknown || device.Flow == reference.Flow)
                    && string.Equals(identity.Read(device), identity.Value, StringComparison.OrdinalIgnoreCase));
                if (endpoint != null)
                    break;
            }
            if (endpoint == null || string.IsNullOrWhiteSpace(endpoint.DeviceId))
                throw new InvalidOperationException($"Could not identify audio endpoint '{reference.FriendlyName}' for recovery.");

            Marshal.ThrowExceptionForHR(enumerator.GetDevice(endpoint.DeviceId, out IMMDevice nativeDevice));
            EndpointSnapshot snapshot = new EndpointSnapshot { DeviceId = endpoint.DeviceId };

            if (format)
                (snapshot.EndpointFormat, snapshot.MixFormat) = ReadFormats(nativeDevice);

            if (enhancements || properties.Count != 0)
            {
                Marshal.ThrowExceptionForHR(nativeDevice.OpenPropertyStore(ReadPropertyStore, out IPropertyStore store));
                if (enhancements)
                {
                    PROPERTYKEY key = DisableEffectsKey;
                    PROPVARIANT value = default;
                    try
                    {
                        Marshal.ThrowExceptionForHR(store.GetValue(in key, out value));
                        if (value.vt == BooleanProperty)
                            properties.Add(key);
                    }
                    finally
                    {
                        PropVariantClear(ref value);
                    }
                }

                foreach (PROPERTYKEY key in properties.Distinct())
                    snapshot.Properties.Add(new PropertySnapshot(key.fmtid, key.pid, ReadProperty(store, key)));
            }

            if (enhancements && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                WithAudioEffects(nativeDevice, (_, effects) =>
                {
                    foreach (AUDIO_EFFECT effect in effects.Where(effect => effect.canSetState && effect.id != Guid.Empty))
                        snapshot.Effects.Add(new EffectSnapshot(effect.id, effect.state));
                });
            }

            if (volume || mute)
            {
                IAudioEndpointVolume endpointVolume = Activate<IAudioEndpointVolume>(nativeDevice);
                if (volume)
                {
                    Marshal.ThrowExceptionForHR(endpointVolume.GetMasterVolumeLevelScalar(out float master));
                    Marshal.ThrowExceptionForHR(endpointVolume.GetChannelCount(out uint count));
                    snapshot.Volume = master;
                    snapshot.ChannelVolumes = new float[count];
                    for (uint channel = 0; channel < count; channel++)
                        Marshal.ThrowExceptionForHR(endpointVolume.GetChannelVolumeLevelScalar(channel, out snapshot.ChannelVolumes[channel]));
                }
                if (mute)
                {
                    Marshal.ThrowExceptionForHR(endpointVolume.GetMute(out bool muted));
                    snapshot.Muted = muted;
                }
            }
            _endpoints.Add(snapshot);
        }

        private static IMMDeviceEnumerator CreateEnumerator() =>
            (IMMDeviceEnumerator)(Activator.CreateInstance(Type.GetTypeFromCLSID(DeviceEnumeratorId, throwOnError: true)!)
                ?? throw new InvalidOperationException("Windows could not create the audio endpoint enumerator."));

        private static T Activate<T>(IMMDevice device)
        {
            Guid interfaceId = typeof(T).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(in interfaceId, ComClassContext, IntPtr.Zero, out object instance));
            return (T)instance;
        }

        private static (byte[] Endpoint, byte[] Mix) ReadFormats(IMMDevice device)
        {
            Marshal.ThrowExceptionForHR(device.OpenPropertyStore(ReadPropertyStore, out IPropertyStore store));
            PROPERTYKEY key = EndpointFormatKey;
            PROPVARIANT value = default;
            IntPtr mix = IntPtr.Zero;
            try
            {
                Marshal.ThrowExceptionForHR(store.GetValue(in key, out value));
                if (value.vt != BlobProperty || value.blobData == IntPtr.Zero || value.blobSize < Marshal.SizeOf<WAVEFORMATEX>())
                    throw new InvalidOperationException("The endpoint did not expose its current stream format.");

                byte[] endpointFormat = new byte[checked((int)value.blobSize)];
                Marshal.Copy(value.blobData, endpointFormat, 0, endpointFormat.Length);
                IAudioClient audioClient = Activate<IAudioClient>(device);
                Marshal.ThrowExceptionForHR(audioClient.GetMixFormat(out mix));
                if (mix == IntPtr.Zero)
                    throw new InvalidOperationException("The endpoint did not expose its current mix format.");
                WAVEFORMATEX header = Marshal.PtrToStructure<WAVEFORMATEX>(mix);
                byte[] mixFormat = new byte[Marshal.SizeOf<WAVEFORMATEX>() + header.cbSize];
                Marshal.Copy(mix, mixFormat, 0, mixFormat.Length);
                return (endpointFormat, mixFormat);
            }
            finally
            {
                Marshal.FreeCoTaskMem(mix);
                PropVariantClear(ref value);
            }
        }

        private static byte[]? ReadProperty(IPropertyStore store, PROPERTYKEY key)
        {
            PROPVARIANT value = default;
            IntPtr serialized = IntPtr.Zero;
            try
            {
                Marshal.ThrowExceptionForHR(store.GetValue(in key, out value));
                if (value.vt == EmptyProperty)
                    return null;

                Marshal.ThrowExceptionForHR(StgSerializePropVariant(in value, out serialized, out uint size));
                byte[] bytes = new byte[checked((int)size)];
                Marshal.Copy(serialized, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                Marshal.FreeCoTaskMem(serialized);
                PropVariantClear(ref value);
            }
        }

        private static bool WithAudioEffects(IMMDevice device, Action<IAudioEffectsManager, List<AUDIO_EFFECT>> useEffects)
        {
            IAudioClient client = Activate<IAudioClient>(device);
            Guid managerId = typeof(IAudioEffectsManager).GUID;
            if (client.GetService(in managerId, out object instance) < 0)
            {
                IntPtr mix = IntPtr.Zero;
                try
                {
                    if (client.GetMixFormat(out mix) < 0 || mix == IntPtr.Zero)
                        return false;
                    long period = client.GetDevicePeriod(out long defaultPeriod, out _) >= 0 ? defaultPeriod : 0;
                    if (client.Initialize(0, 0, period, 0, mix, Guid.Empty) < 0 || client.GetService(in managerId, out instance) < 0)
                        return false;
                }
                finally
                {
                    Marshal.FreeCoTaskMem(mix);
                }
            }

            IAudioEffectsManager manager = (IAudioEffectsManager)instance;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (manager.GetAudioEffects(out list, out uint count) < 0)
                    return false;
                List<AUDIO_EFFECT> effects = new List<AUDIO_EFFECT>(checked((int)count));
                int size = Marshal.SizeOf<AUDIO_EFFECT>();
                for (int i = 0; i < count; i++)
                    effects.Add(Marshal.PtrToStructure<AUDIO_EFFECT>(IntPtr.Add(list, checked(i * size))));
                useEffects(manager, effects);
                return true;
            }
            finally
            {
                Marshal.FreeCoTaskMem(list);
                GC.KeepAlive(client);
            }
        }

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int PropVariantClear(ref PROPVARIANT value);

        [DllImport("propsys.dll", ExactSpelling = true)]
        private static extern int StgSerializePropVariant(in PROPVARIANT value, out IntPtr data, out uint size);

        [DllImport("propsys.dll", ExactSpelling = true)]
        private static extern int StgDeserializePropVariant(byte[] data, uint size, out PROPVARIANT value);

        // Match the WindowsAudioWrapper policy interface slots through SetDefaultEndpoint.
        [ComImport]
        [Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class AudioPolicyClient
        {
        }

        [ComImport]
        [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioPolicy
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool defaultFormat, IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [In, MarshalAs(UnmanagedType.LPArray)] byte[] endpointFormat, [In, MarshalAs(UnmanagedType.LPArray)] byte[] mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool defaultPeriod, IntPtr period, IntPtr minimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PROPERTYKEY key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PROPERTYKEY key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        }
    }
}
