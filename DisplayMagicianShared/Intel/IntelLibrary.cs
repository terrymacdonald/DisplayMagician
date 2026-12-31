using DisplayMagicianShared;
using DisplayMagicianShared.Windows;
using IGCLWrapper;
using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using EDIDParser;
using Windows.Graphics.Display;

namespace DisplayMagicianShared.Intel
{
    #region Data Structures

    [StructLayout(LayoutKind.Sequential)]
    public struct INTEL_DISPLAY_WITH_SETTINGS : IEquatable<INTEL_DISPLAY_WITH_SETTINGS>
    {
        public string Name;
        public string DisplayDeviceID;
        public uint DisplayIndex;
        public uint AdapterIndex;

        public byte[] Edid; // EDID data for the display
        
        // Integer Scaling (Retro Scaling)
        public bool IsSupportedIntegerScaling;
        
        // GPU Scaling
        public bool IsSupportedGPUScaling;
        
        // Image Sharpening
        public bool IsSupportedImageSharpening;

        // Display-related DTOs
        public bool IsSupportedDisplaySettings;
        public DisplaySettingsDto DisplaySettings;
        // Per-display colour pipeline. This captures the active LUT and/or matrix payload
        // used by the display output rather than adapter-wide media colour processing.
        public bool IsSupportedPixelTransformation;
        public PixelTransformationGetResultDto PixelTransformationSettings;
        public ScalingSettingsDto ScalingSettings;
        public SharpnessSettingsDto SharpnessSettings;
        public RetroScalingSettingsDto RetroScalingSettings;
        public DceArgsDto DynamicContrastEnhancement;
        public bool IsSupportedDynamicContrastEnhancement;
        public uint[] DynamicContrastEnhancementHistogram;
        public bool IsSupportedPowerOptimization;
        public bool IsEnabledPowerOptimization;
        public PowerOptimizationSettingsDto PowerOptimizationSettings;
        public List<PowerOptimizationSettingsDto> PowerOptimizationSettingsByFeature;
        public bool IsEnabledLaceConfig;
        public LaceConfigDto LaceConfig;

        public bool IsEnabledSoftwarePsrSettings;
        public SwPsrSettingsDto SoftwarePsrSettings;
        public GenlockArgsDto GenlockArgs;
        public IntelArcSyncMonitorParamsDto IntelArcSyncMonitorParams;
        public bool IsSupportedIntelArcSync;
        public AdapterDisplayEncoderPropertiesDto AdapterDisplayEncoderProperties;

        // Display getter outputs
        public DisplayPropertiesDto DisplayProperties;
        //public ctl_device_adapter_properties_t DeviceProperties;
        public string DeviceID;
        public DisplayTimingDto DisplayTiming;
        public bool IsSupportedWireFormat;
        public WireFormatConfigDto WireFormat;
        public BrightnessGetDto Brightness;
        public ScalingCapsDto ScalingCaps;
        public SharpnessCapsDto SharpnessCaps;
        public RetroScalingCapsDto RetroScalingCaps;
        public PowerOptimizationCapsDto PowerOptimizationCaps;
        public IntelArcSyncProfileParamsDto IntelArcSyncProfile;
        public CustomModeArgsDto CustomModeArgs;
        public List<CustomSourceModeDto> CustomModes;
        public bool CustomModesCaptured;
        public LinkedDisplayAdaptersResultDto LinkedDisplayAdapters;
        public VblankTimestampArgsDto VblankTimestamp;
        //public IntPtr ZeDeviceHandle;
        //public IntPtr ZeDriverHandle;
        public double RefreshRateHz;
        public uint ResolutionWidth;
        public uint ResolutionHeight;
        public bool IsActive;

        public INTEL_DISPLAY_WITH_SETTINGS()
        {
            Name = "";
            DisplayDeviceID = "";
            DisplayIndex = 0;
            AdapterIndex = 0;
            Edid = Array.Empty<byte>();
            IsSupportedIntegerScaling = false;
            IsSupportedGPUScaling = false;
            IsSupportedImageSharpening = false;

            IsSupportedDisplaySettings = false;
            DisplaySettings = new DisplaySettingsDto();
            IsSupportedPixelTransformation = false;
            PixelTransformationSettings = new PixelTransformationGetResultDto();
            ScalingSettings = new ScalingSettingsDto();
            SharpnessSettings = new SharpnessSettingsDto();
            RetroScalingSettings = new RetroScalingSettingsDto();
            DynamicContrastEnhancement = new DceArgsDto();
            IsSupportedDynamicContrastEnhancement = false;
            DynamicContrastEnhancementHistogram = Array.Empty<uint>();
            IsSupportedPowerOptimization = false;
            IsEnabledPowerOptimization = false;
            PowerOptimizationSettings = new PowerOptimizationSettingsDto();
            PowerOptimizationSettingsByFeature = new List<PowerOptimizationSettingsDto>();
            IsEnabledLaceConfig = false;
            LaceConfig = new LaceConfigDto();
            IsEnabledSoftwarePsrSettings = false;
            SoftwarePsrSettings = new SwPsrSettingsDto();
            GenlockArgs = new GenlockArgsDto();
            IntelArcSyncMonitorParams = new IntelArcSyncMonitorParamsDto();
            IsSupportedIntelArcSync = false;
            AdapterDisplayEncoderProperties = new AdapterDisplayEncoderPropertiesDto();

            DisplayProperties = new DisplayPropertiesDto();
            //DeviceProperties = new ctl_device_adapter_properties_t();
            DeviceID = "";
            DisplayTiming = new DisplayTimingDto();
            IsSupportedWireFormat = false;
            WireFormat = new WireFormatConfigDto();
            Brightness = new BrightnessGetDto();
            ScalingCaps = new ScalingCapsDto();
            SharpnessCaps = new SharpnessCapsDto();
            RetroScalingCaps = new RetroScalingCapsDto();
            PowerOptimizationCaps = new PowerOptimizationCapsDto();
            IntelArcSyncProfile = new IntelArcSyncProfileParamsDto();
            CustomModeArgs = new CustomModeArgsDto();
            CustomModes = new List<CustomSourceModeDto>();
            CustomModesCaptured = false;
            LinkedDisplayAdapters = new LinkedDisplayAdaptersResultDto();
            VblankTimestamp = new VblankTimestampArgsDto();
            //ZeDeviceHandle = IntPtr.Zero;
            //ZeDriverHandle = IntPtr.Zero;
            RefreshRateHz = 0.0;
            ResolutionWidth = 0;
            ResolutionHeight = 0;
            IsActive = false;
        }

        internal static bool AreDisplaySettingsEqual(DisplaySettingsDto left, DisplaySettingsDto right)
        {
            return left.Size == right.Size &&
                left.Version == right.Version &&
                left.Set == right.Set &&
                left.SupportedFlags == right.SupportedFlags &&
                left.ControllableFlags == right.ControllableFlags &&
                left.ValidFlags == right.ValidFlags &&
                (!left.IsLowLatencyValid || left.LowLatency == right.LowLatency) &&
                (!left.IsSourceTmValid || left.SourceTm == right.SourceTm) &&
                (!left.IsContentTypeValid || left.ContentType == right.ContentType) &&
                (!left.IsQuantizationRangeValid || left.QuantizationRange == right.QuantizationRange) &&
                (!left.IsPictureArSupported || left.SupportedPictureAr == right.SupportedPictureAr) &&
                (!left.IsPictureArValid || left.PictureAr == right.PictureAr) &&
                (!left.IsAudioSettingsValid || object.Equals(left.AudioSettings, right.AudioSettings));
        }

        internal static int GetDisplaySettingsHash(DisplaySettingsDto settings)
        {
            var hash = new HashCode();
            hash.Add(settings.Size);
            hash.Add(settings.Version);
            hash.Add(settings.Set);
            hash.Add(settings.SupportedFlags);
            hash.Add(settings.ControllableFlags);
            hash.Add(settings.ValidFlags);
            hash.Add(settings.IsLowLatencyValid ? settings.LowLatency.GetHashCode() : 0);
            hash.Add(settings.IsSourceTmValid ? settings.SourceTm.GetHashCode() : 0);
            hash.Add(settings.IsContentTypeValid ? settings.ContentType.GetHashCode() : 0);
            hash.Add(settings.IsQuantizationRangeValid ? settings.QuantizationRange.GetHashCode() : 0);
            hash.Add(settings.IsPictureArSupported ? settings.SupportedPictureAr : 0);
            hash.Add(settings.IsPictureArValid ? settings.PictureAr.GetHashCode() : 0);
            hash.Add(settings.IsAudioSettingsValid ? settings.AudioSettings.GetHashCode() : 0);
            return hash.ToHashCode();
        }

        internal static bool IsCustomScaling(ScalingSettingsDto settings)
        {
            return settings.Enable && (settings.ScalingType & (uint)ctl_scaling_type_flag_t.CTL_SCALING_TYPE_FLAG_CUSTOM) != 0;
        }

        // HardwareModeSet and PreferredScalingType aren't saved settings, so they are ignored.
        internal static bool AreScalingSettingsEqual(ScalingSettingsDto left, ScalingSettingsDto right)
        {
            return left.Size == right.Size &&
                left.Version == right.Version &&
                left.Enable == right.Enable &&
                left.ScalingType == right.ScalingType &&
                (!IsCustomScaling(left) ||
                 (left.CustomScalingX == right.CustomScalingX && left.CustomScalingY == right.CustomScalingY));
        }

        internal static int GetScalingSettingsHash(ScalingSettingsDto settings)
        {
            return HashCode.Combine(settings.Size, settings.Version, settings.Enable, settings.ScalingType,
                IsCustomScaling(settings) ? settings.CustomScalingX : 0,
                IsCustomScaling(settings) ? settings.CustomScalingY : 0);
        }

        internal static bool IsAmbientLace(LaceConfigDto config)
        {
            return (config.Trigger & (uint)ctl_lace_trigger_flag_t.CTL_LACE_TRIGGER_FLAG_AMBIENT_LIGHT) != 0;
        }

        internal static bool IsLaceTableMissing(LaceConfigDto config)
        {
            return config.Enabled && IsAmbientLace(config) &&
                (config.LaceConfig.AggrLevelMap.LuxToAggrMappingTable?.Count ?? 0) == 0;
        }

        // OpTypeGet and OpTypeSet are request parameters rather than saved settings.
        internal static bool AreLaceConfigsEqual(LaceConfigDto left, LaceConfigDto right)
        {
            if (left.Size != right.Size || left.Version != right.Version || left.Enabled != right.Enabled)
                return false;
            if (!left.Enabled)
                return true;
            if (left.Trigger != right.Trigger)
                return false;
            if (!IsAmbientLace(left))
                return left.LaceConfig.FixedAggressivenessLevelPercent == right.LaceConfig.FixedAggressivenessLevelPercent;

            var leftTable = left.LaceConfig.AggrLevelMap.LuxToAggrMappingTable;
            var rightTable = right.LaceConfig.AggrLevelMap.LuxToAggrMappingTable;
            // Profiles saved before the table was captured can't be compared on it.
            return leftTable == null || rightTable == null || leftTable.Count == 0 || rightTable.Count == 0 ||
                leftTable.SequenceEqual(rightTable);
        }

        // Clock speed changes while running, and driver/firmware updates don't change any saved setting.
        internal static DeviceAdapterPropertiesDto GetComparableAdapterProperties(DeviceAdapterPropertiesDto properties)
        {
            properties.Frequency = default;
            properties.DriverVersion = default;
            properties.FirmwareVersion = default;
            return properties;
        }

        // These flags report live status (e.g. HDCP or PSR activity) and are never applied from a profile.
        internal static DisplayPropertiesDto GetComparableDisplayProperties(DisplayPropertiesDto properties)
        {
            properties.DisplayConfigFlags = default;
            properties.FeatureEnabledFlags = default;
            properties.AdvancedFeatureEnabledFlags = default;
            return properties;
        }

        // Ignore the fields the driver only reports. PSR fields and the current LRR types can be set, so they're kept.
        internal static PowerOptimizationSettingsDto GetComparablePowerSettings(PowerOptimizationSettingsDto settings)
        {
            settings.FeatureSpecificData.DpstInfo.MinLevel = default;
            settings.FeatureSpecificData.DpstInfo.MaxLevel = default;
            settings.FeatureSpecificData.DpstInfo.SupportedFeatures = default;
            settings.FeatureSpecificData.LrrInfo.SupportedLrrTypes = default;
            settings.FeatureSpecificData.LrrInfo.RequirePsrDisable = default;
            settings.FeatureSpecificData.LrrInfo.LowRr = default;
            return settings;
        }

        private static List<PowerOptimizationSettingsDto> GetComparablePowerSettings(List<PowerOptimizationSettingsDto> settings)
        {
            return (settings ?? new List<PowerOptimizationSettingsDto>()).Select(GetComparablePowerSettings).ToList();
        }

        public override bool Equals(object obj) => obj is INTEL_DISPLAY_WITH_SETTINGS other && Equals(other);
        
        public bool Equals(INTEL_DISPLAY_WITH_SETTINGS other)
        {
            if (Name != other.Name)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The Name values don't equal each other");
                return false;
            }
            if (DisplayDeviceID != other.DisplayDeviceID)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DisplayDeviceID values don't equal each other");
                return false;
            }
            if (DisplayIndex != other.DisplayIndex)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DisplayIndex values don't equal each other");
                return false;
            }
            if (AdapterIndex != other.AdapterIndex)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The AdapterIndex values don't equal each other");
                return false;
            }
            if (Edid.Length != other.Edid.Length || !Edid.SequenceEqual(other.Edid))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The Edid values don't equal each other");
                return false;
            }
            if (IsSupportedIntegerScaling != other.IsSupportedIntegerScaling)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedIntegerScaling values don't equal each other");
                return false;
            }
            if (IsSupportedGPUScaling != other.IsSupportedGPUScaling)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedGPUScaling values don't equal each other");
                return false;
            }
            if (IsSupportedImageSharpening != other.IsSupportedImageSharpening)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedImageSharpening values don't equal each other");
                return false;
            }
            if (IsSupportedDisplaySettings != other.IsSupportedDisplaySettings)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedDisplaySettings values don't equal each other");
                return false;
            }
            if (IsSupportedDisplaySettings && !AreDisplaySettingsEqual(DisplaySettings, other.DisplaySettings))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DisplaySettings values don't equal each other");
                return false;
            }
            if (IsSupportedPixelTransformation != other.IsSupportedPixelTransformation ||
                (IsSupportedPixelTransformation && !PixelTransformationSettings.Equals(other.PixelTransformationSettings)))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The PixelTransformationSettings values don't equal each other");
                return false;
            }
            if (IsSupportedGPUScaling && !AreScalingSettingsEqual(ScalingSettings, other.ScalingSettings))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The ScalingSettings values don't equal each other");
                return false;
            }
            if (IsSupportedImageSharpening && !EqualityComparer<SharpnessSettingsDto>.Default.Equals(SharpnessSettings, other.SharpnessSettings))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The SharpnessSettings values don't equal each other");
                return false;
            }
            if (IsSupportedIntegerScaling && !EqualityComparer<RetroScalingSettingsDto>.Default.Equals(RetroScalingSettings, other.RetroScalingSettings))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The RetroScalingSettings values don't equal each other");
                return false;
            }
            if (IsSupportedDynamicContrastEnhancement != other.IsSupportedDynamicContrastEnhancement)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedDynamicContrastEnhancement values don't equal each other");
                return false;
            }
            if (IsSupportedDynamicContrastEnhancement &&
                (DynamicContrastEnhancement.Set != other.DynamicContrastEnhancement.Set ||
                 DynamicContrastEnhancement.TargetBrightnessPercent != other.DynamicContrastEnhancement.TargetBrightnessPercent ||
                 !DynamicContrastEnhancement.PhaseinSpeedMultiplier.Equals(other.DynamicContrastEnhancement.PhaseinSpeedMultiplier) ||
                 DynamicContrastEnhancement.Enable != other.DynamicContrastEnhancement.Enable ||
                 DynamicContrastEnhancement.IsSupported != other.DynamicContrastEnhancement.IsSupported))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DynamicContrastEnhancement values don't equal each other");
                return false;
            }
            if (IsSupportedPowerOptimization != other.IsSupportedPowerOptimization)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedPowerOptimization values don't equal each other");
                return false;
            }
            if (IsSupportedPowerOptimization && IsEnabledPowerOptimization != other.IsEnabledPowerOptimization)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsEnabledPowerOptimization values don't equal each other");
                return false;
            }
            if (IsSupportedPowerOptimization &&
                !GetComparablePowerSettings(PowerOptimizationSettings).Equals(GetComparablePowerSettings(other.PowerOptimizationSettings)))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The PowerOptimizationSettings values don't equal each other");
                return false;
            }
            if (IsSupportedPowerOptimization &&
                !CollectionComparer.MultisetEquals(GetComparablePowerSettings(PowerOptimizationSettingsByFeature),
                    GetComparablePowerSettings(other.PowerOptimizationSettingsByFeature)))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The PowerOptimizationSettingsByFeature values don't equal each other");
                return false;
            }
            if (IsEnabledLaceConfig != other.IsEnabledLaceConfig)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedLaceConfig values don't equal each other");
                return false;
            }
            if (!AreLaceConfigsEqual(LaceConfig, other.LaceConfig))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The LaceConfig values don't equal each other");
                return false;
            }
            if (IsEnabledSoftwarePsrSettings != other.IsEnabledSoftwarePsrSettings)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsEnabledSoftwarePsrSettings values don't equal each other");
                return false;
            }
            if (SoftwarePsrSettings.Supported != other.SoftwarePsrSettings.Supported ||
                (SoftwarePsrSettings.Supported &&
                !EqualityComparer<SwPsrSettingsDto>.Default.Equals(SoftwarePsrSettings, other.SoftwarePsrSettings)))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The SoftwarePsrSettings values don't equal each other");
                return false;
            }
            if (!EqualityComparer<GenlockArgsDto>.Default.Equals(GenlockArgs, other.GenlockArgs))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The GenlockArgs values don't equal each other");
                return false;
            }
            if (IsSupportedIntelArcSync != other.IsSupportedIntelArcSync)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedIntelArcSync values don't equal each other");
                return false;
            }
            // AdapterDisplayEncoderProperties, IntelArcSyncMonitorParams and the *Caps members describe hardware
            // capabilities and are never applied, so they aren't compared.
            if (!GetComparableDisplayProperties(DisplayProperties).Equals(GetComparableDisplayProperties(other.DisplayProperties)))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DisplayProperties values don't equal each other");
                return false;
            }
            // if (!EqualityComparer<ctl_device_adapter_properties_t>.Default.Equals(DeviceProperties, other.DeviceProperties))
            // {
            //     SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DeviceProperties values don't equal each other");
            //     return false;
            // }
            if (DeviceID != other.DeviceID)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DeviceID values don't equal each other");
                return false;
            }
            if (!EqualityComparer<DisplayTimingDto>.Default.Equals(DisplayTiming, other.DisplayTiming))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The DisplayTiming values don't equal each other");
                return false;
            }
            if (IsSupportedWireFormat != other.IsSupportedWireFormat)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsSupportedWireFormat values don't equal each other");
                return false;
            }
            // Only the selected format is applied; the supported list depends on the cable, link and driver.
            if (IsSupportedWireFormat && !WireFormat.WireFormat.Equals(other.WireFormat.WireFormat))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The WireFormat values don't equal each other");
                return false;
            }
            if (Brightness.Size != other.Brightness.Size || Brightness.Version != other.Brightness.Version ||
                Brightness.TargetBrightness != other.Brightness.TargetBrightness)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The Brightness values don't equal each other");
                return false;
            }
            if (IsSupportedIntelArcSync && !EqualityComparer<IntelArcSyncProfileParamsDto>.Default.Equals(IntelArcSyncProfile, other.IntelArcSyncProfile))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IntelArcSyncProfile values don't equal each other");
                return false;
            }
            if (CustomModeArgs.Size != other.CustomModeArgs.Size ||
                CustomModeArgs.Version != other.CustomModeArgs.Version ||
                CustomModeArgs.CustomModeOpType != other.CustomModeArgs.CustomModeOpType ||
                CustomModeArgs.NumOfModes != other.CustomModeArgs.NumOfModes ||
                !CollectionComparer.MultisetEquals(CustomModeArgs.Modes, other.CustomModeArgs.Modes))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The CustomModeArgs values don't equal each other");
                return false;
            }
            if (!CollectionComparer.MultisetEquals(CustomModes ?? new List<CustomSourceModeDto>(),
                other.CustomModes ?? new List<CustomSourceModeDto>()))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The CustomModes values don't equal each other");
                return false;
            }
            // if (ZeDeviceHandle != other.ZeDeviceHandle)
            // {
            //     SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The ZeDeviceHandle values don't equal each other");
            //     return false;
            // }
            // if (ZeDriverHandle != other.ZeDriverHandle)
            // {
            //     SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The ZeDriverHandle values don't equal each other");
            //     return false;
            // }
            if (!RefreshRateHz.Equals(other.RefreshRateHz))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The RefreshRateHz values don't equal each other");
                return false;
            }
            if (ResolutionWidth != other.ResolutionWidth)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The ResolutionWidth values don't equal each other");
                return false;
            }
            if (ResolutionHeight != other.ResolutionHeight)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The ResolutionHeight values don't equal each other");
                return false;
            }
            if (IsActive != other.IsActive)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_WITH_SETTINGS/Equals: The IsActive values don't equal each other");
                return false;
            }
            return true;
        }

        public override int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(Name);
            hash.Add(DisplayDeviceID);
            hash.Add(DisplayIndex);
            hash.Add(AdapterIndex);
            hash.Add(CollectionComparer.SequenceHash(Edid));
            hash.Add(IsSupportedIntegerScaling);
            hash.Add(IsSupportedGPUScaling);
            hash.Add(IsSupportedImageSharpening);
            hash.Add(IsSupportedDisplaySettings);
            hash.Add(IsSupportedDisplaySettings ? GetDisplaySettingsHash(DisplaySettings) : 0);
            hash.Add(IsSupportedPixelTransformation);
            hash.Add(IsSupportedPixelTransformation ? PixelTransformationSettings.GetHashCode() : 0);
            hash.Add(IsSupportedGPUScaling ? GetScalingSettingsHash(ScalingSettings) : 0);
            hash.Add(IsSupportedImageSharpening ? SharpnessSettings.GetHashCode() : 0);
            hash.Add(IsSupportedIntegerScaling ? RetroScalingSettings.GetHashCode() : 0);
            hash.Add(IsSupportedDynamicContrastEnhancement);
            hash.Add(IsSupportedDynamicContrastEnhancement
                ? HashCode.Combine(DynamicContrastEnhancement.Set, DynamicContrastEnhancement.TargetBrightnessPercent,
                    DynamicContrastEnhancement.PhaseinSpeedMultiplier, DynamicContrastEnhancement.Enable,
                    DynamicContrastEnhancement.IsSupported)
                : 0);
            hash.Add(IsSupportedPowerOptimization);
            hash.Add(IsSupportedPowerOptimization && IsEnabledPowerOptimization);
            hash.Add(IsSupportedPowerOptimization
                ? GetComparablePowerSettings(PowerOptimizationSettings).GetHashCode()
                : 0);
            hash.Add(IsSupportedPowerOptimization
                ? CollectionComparer.MultisetHash(GetComparablePowerSettings(PowerOptimizationSettingsByFeature))
                : 0);
            hash.Add(IsEnabledLaceConfig);
            hash.Add(LaceConfig.Enabled);
            hash.Add(LaceConfig.Enabled ? LaceConfig.Trigger : 0);
            hash.Add(IsEnabledSoftwarePsrSettings);
            hash.Add(SoftwarePsrSettings.Supported);
            hash.Add(SoftwarePsrSettings.Supported
                ? SoftwarePsrSettings.GetHashCode()
                : 0);
            hash.Add(GenlockArgs);
            hash.Add(IsSupportedIntelArcSync);
            hash.Add(GetComparableDisplayProperties(DisplayProperties));
            hash.Add(DeviceID);
            hash.Add(DisplayTiming);
            hash.Add(IsSupportedWireFormat);
            hash.Add(IsSupportedWireFormat ? WireFormat.WireFormat.GetHashCode() : 0);
            hash.Add(Brightness.Size);
            hash.Add(Brightness.Version);
            hash.Add(Brightness.TargetBrightness);
            hash.Add(IsSupportedIntelArcSync ? IntelArcSyncProfile.GetHashCode() : 0);
            hash.Add(CustomModeArgs.Size);
            hash.Add(CustomModeArgs.Version);
            hash.Add(CustomModeArgs.CustomModeOpType);
            hash.Add(CustomModeArgs.NumOfModes);
            hash.Add(CollectionComparer.MultisetHash(CustomModeArgs.Modes));
            hash.Add(CollectionComparer.MultisetHash(CustomModes ?? new List<CustomSourceModeDto>()));
            hash.Add(RefreshRateHz);
            hash.Add(ResolutionWidth);
            hash.Add(ResolutionHeight);
            hash.Add(IsActive);
            return hash.ToHashCode();
        }

        public static bool operator ==(INTEL_DISPLAY_WITH_SETTINGS lhs, INTEL_DISPLAY_WITH_SETTINGS rhs) => lhs.Equals(rhs);
        public static bool operator !=(INTEL_DISPLAY_WITH_SETTINGS lhs, INTEL_DISPLAY_WITH_SETTINGS rhs) => !(lhs == rhs);
    }

     [StructLayout(LayoutKind.Sequential)]
    public struct INTEL_ADAPTER : IEquatable<INTEL_ADAPTER>
    {
        public string AdapterID;
        public string Name;
        public uint AdapterIndex;
        public DeviceAdapterPropertiesDto AdapterProperties;
        public bool CombinedDisplayIsSupported;
        public bool IsCombinedDisplay;
        //public INTEL_COMBINED_DISPLAY CombinedDisplay;
        public CombinedDisplayArgsDto CombinedDisplay;
        // Per-adapter 3D feature settings
        public bool IsSupportedThreeDSettings;
        public List<ThreeDFeatureGetSetDto> ThreeDSettings;
        // Per-adapter video processing (media) settings
        public bool IsSupportedVideoProcessing;
        public List<VideoProcessingFeatureGetSetDto> VideoProcessingSettings;
        public bool IsSupportedStandardColorCorrection;
        public StandardColorCorrectionDto StandardColorCorrection;

        public INTEL_ADAPTER()
        {
            AdapterID = "";
            Name = "";
            AdapterIndex = 0;
            AdapterProperties = new DeviceAdapterPropertiesDto();
            CombinedDisplayIsSupported = false;
            IsCombinedDisplay = false;
            //CombinedDisplay = new INTEL_COMBINED_DISPLAY();
            CombinedDisplay = new CombinedDisplayArgsDto();
            CombinedDisplay.ChildInfos = new List<CombinedDisplayChildInfoDto>();
            CombinedDisplay.IsSupported = false;
            IsSupportedThreeDSettings = false;
            ThreeDSettings = new List<ThreeDFeatureGetSetDto>();
            IsSupportedVideoProcessing = false;
            VideoProcessingSettings = new List<VideoProcessingFeatureGetSetDto>();
            IsSupportedStandardColorCorrection = false;
            StandardColorCorrection = new StandardColorCorrectionDto();
        }
        public override bool Equals(object obj) => obj is INTEL_ADAPTER other && Equals(other);
        
        public  bool Equals(INTEL_ADAPTER other)
        {
            if (AdapterID != other.AdapterID)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The AdapterID values don't equal each other");
                return false;
            }
            if (Name != other.Name)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The Name values don't equal each other");
                return false;
            }   
            if (AdapterIndex != other.AdapterIndex)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The AdapterIndex values don't equal each other");
                return false;
            }
            if (!INTEL_DISPLAY_WITH_SETTINGS.GetComparableAdapterProperties(AdapterProperties)
                .Equals(INTEL_DISPLAY_WITH_SETTINGS.GetComparableAdapterProperties(other.AdapterProperties)))
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The AdapterProperties values don't equal each other");
                return false;
            }
            if (CombinedDisplayIsSupported != other.CombinedDisplayIsSupported)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The CombinedDisplayIsSupported values don't equal each other");
                return false;
            }
            if (IsCombinedDisplay != other.IsCombinedDisplay)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The IsCombinedDisplay values don't equal each other");
                return false;
            }
            if (IsCombinedDisplay && !CombinedDisplay.Equals(other.CombinedDisplay))
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The CombinedDisplay values don't equal each other");
                return false;
            }
            if (IsSupportedThreeDSettings != other.IsSupportedThreeDSettings)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The IsSupportedThreeDSettings values don't equal each other");
                return false;
            }
            if (IsSupportedThreeDSettings &&
                !CollectionComparer.MultisetEquals(ThreeDSettings, other.ThreeDSettings))
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The ThreeDSettings values don't equal each other");
                return false;
            }
            if (IsSupportedVideoProcessing != other.IsSupportedVideoProcessing)
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The IsSupportedVideoProcessing values don't equal each other");
                return false;
            }
            if (IsSupportedVideoProcessing &&
                !CollectionComparer.MultisetEquals(VideoProcessingSettings, other.VideoProcessingSettings))
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The VideoProcessingSettings values don't equal each other");
                return false;
            }
            if (IsSupportedStandardColorCorrection != other.IsSupportedStandardColorCorrection ||
                (IsSupportedStandardColorCorrection && !StandardColorCorrection.Equals(other.StandardColorCorrection)))
            {
                SharedLogger.logger.Trace($"INTEL_ADAPTER/Equals: The StandardColorCorrection values don't equal each other");
                return false;
            }
            return true;
        }

        public override int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(AdapterID);
            hash.Add(Name);
            hash.Add(AdapterIndex);
            hash.Add(INTEL_DISPLAY_WITH_SETTINGS.GetComparableAdapterProperties(AdapterProperties));
            hash.Add(CombinedDisplayIsSupported);
            hash.Add(IsCombinedDisplay);
            hash.Add(IsCombinedDisplay ? CombinedDisplay.GetHashCode() : 0);
            hash.Add(IsSupportedThreeDSettings);
            hash.Add(IsSupportedThreeDSettings
                ? CollectionComparer.MultisetHash(ThreeDSettings)
                : 0);
            hash.Add(IsSupportedVideoProcessing);
            hash.Add(IsSupportedVideoProcessing
                ? CollectionComparer.MultisetHash(VideoProcessingSettings)
                : 0);
            hash.Add(IsSupportedStandardColorCorrection);
            hash.Add(IsSupportedStandardColorCorrection ? StandardColorCorrection.GetHashCode() : 0);
            return hash.ToHashCode();
        }

        public static bool operator ==(INTEL_ADAPTER lhs, INTEL_ADAPTER rhs) => lhs.Equals(rhs);
        public static bool operator !=(INTEL_ADAPTER lhs, INTEL_ADAPTER rhs) => !(lhs == rhs);
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct INTEL_DISPLAY_CONFIG : IEquatable<INTEL_DISPLAY_CONFIG>
    {
        public bool IsInUse;
        public bool CombinedDisplayIsInUse;
        public int SettingsCaptureVersion;
        public Dictionary<string, INTEL_ADAPTER> PhysicalAdapters;  // Key is adapter ID
        public Dictionary<string, INTEL_DISPLAY_WITH_SETTINGS> Displays;  // Key is display ID
        public List<string> DisplayIdentifiers;

        [Newtonsoft.Json.JsonIgnore]
        internal HashSet<string> ReadFailures;

        public INTEL_DISPLAY_CONFIG()
        {
            IsInUse = false;
            CombinedDisplayIsInUse = false;
            SettingsCaptureVersion = 0;
            PhysicalAdapters = new Dictionary<string, INTEL_ADAPTER>();
            Displays = new Dictionary<string, INTEL_DISPLAY_WITH_SETTINGS>();
            DisplayIdentifiers = new List<string>();
        }

        public bool HasMissingLaceTable()
        {
            return Displays != null && Displays.Values.Any(display => INTEL_DISPLAY_WITH_SETTINGS.IsLaceTableMissing(display.LaceConfig));
        }

        public override bool Equals(object obj) => obj is INTEL_DISPLAY_CONFIG other && Equals(other);
        
        public bool Equals(INTEL_DISPLAY_CONFIG other)
        {
            if (IsInUse != other.IsInUse)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_CONFIG/Equals: The IsInUse values don't equal each other");
                return false;
            }
            if (CombinedDisplayIsInUse != other.CombinedDisplayIsInUse)
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_CONFIG/Equals: The CombinedDisplayIsInUse values don't equal each other");
                return false;
            }
            if (!DictionaryEquals(PhysicalAdapters, other.PhysicalAdapters))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_CONFIG/Equals: The PhysicalAdapters values don't equal each other");
                return false;
            }
            if (!DictionaryEquals(Displays, other.Displays))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_CONFIG/Equals: The Displays values don't equal each other");
                return false;
            }
            if (!CollectionComparer.MultisetEquals(DisplayIdentifiers, other.DisplayIdentifiers))
            {
                SharedLogger.logger.Trace($"INTEL_DISPLAY_CONFIG/Equals: The DisplayIdentifiers values don't equal each other");
                return false;
            }
            return true;
        }

        private static bool DictionaryEquals<TKey, TValue>(Dictionary<TKey, TValue> left, Dictionary<TKey, TValue> right)
            where TKey : notnull
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null)
                return false;
            if (left.Count != right.Count)
                return false;
            foreach (var kvp in left)
            {
                if (!right.TryGetValue(kvp.Key, out var rightValue) || !EqualityComparer<TValue>.Default.Equals(kvp.Value, rightValue))
                    return false;
            }
            return true;
        }

        public override int GetHashCode()
        {
            // Intel dictionaries compare by key, independent of insertion order.
            return HashCode.Combine(IsInUse, CombinedDisplayIsInUse,
                CollectionComparer.SequenceHash(PhysicalAdapters?.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => (item.Key, item.Value))),
                CollectionComparer.SequenceHash(Displays?.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => (item.Key, item.Value))),
                CollectionComparer.MultisetHash(DisplayIdentifiers));
        }

        public static bool operator ==(INTEL_DISPLAY_CONFIG lhs, INTEL_DISPLAY_CONFIG rhs) => lhs.Equals(rhs);
        public static bool operator !=(INTEL_DISPLAY_CONFIG lhs, INTEL_DISPLAY_CONFIG rhs) => !(lhs == rhs);
    }

    #endregion

    public class IntelLibrary : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr LoadLibrary(string dllToLoad);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string procedureName);

        // Static members are 'eagerly initialized', that is, 
        // immediately when class is loaded for the first time.
        // .NET guarantees thread safety for static initialization
        private static IntelLibrary _instance = new IntelLibrary();

        private bool _initialised = false;
        
        // To detect redundant calls
        private bool _disposed = false;

        // Instantiate a SafeHandle instance.
        private SafeHandle _safeHandle = new SafeFileHandle(IntPtr.Zero, true);
        
        // IGCL API Handle
        private IGCLApiHelper _igclApiHelper;
        
        private INTEL_DISPLAY_CONFIG? _activeDisplayConfig;
        public List<string> _allConnectedDisplayIdentifiers;
        public IntPtr hIGCLModule = IntPtr.Zero;
        public const string Intel_IGCL_DLL = "ControlLib.dll";
        public IntPtr hIGCLBindingModule = IntPtr.Zero;
        public const string INTEL_IGCL_BINDING_DLL = "IGCLWrapper.dll";

        const uint IGCL_IMPL_MAJOR = 1;
        const uint IGCL_IMPL_MINOR = 1;
        const uint IGCL_VERSION = (IGCL_IMPL_MAJOR << 16) | (IGCL_IMPL_MINOR & 0x0000FFFF);

        public IntelLibrary()
        {
            _activeDisplayConfig = CreateDefaultConfig();
            _allConnectedDisplayIdentifiers = new List<string>();
            
            try
            {
                _initialised = false;
                
                // Check if there is Intel hardware installed
                SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: Looking for Intel PCI hardware...");
                if (!WinLibrary.IsPCIVideoCardVendorInstalled(PCIVendorIDs))
                {
                    SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: No Intel GPU hardware detected.");
                    return;
                }
                else
                {
                    SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: Intel GPU hardware detected");
                }

                // Confirm the IGCL DLL is available before attempting to initialise
                if (!IGCLApiHelper.IsIGCLDllAvailable(out string dllError))
                {
                    _initialised = false;
                    SharedLogger.logger.Error($"IntelLibrary/IntelLibrary: Failed to load the Intel IGCL DLL. {dllError}");
                    return;
                }

                SharedLogger.logger.Trace("IntelLibrary/IntelLibrary: Intialising Intel IGCL facade helper");

                _igclApiHelper = IGCLApiHelper.Initialize();
                if (_igclApiHelper == null)
                {
                    _initialised = false;
                    SharedLogger.logger.Error("IntelLibrary/IntelLibrary: Failed to initialise Intel IGCL helper.");
                    return;
                }
                _initialised = true;
                SharedLogger.logger.Trace("IntelLibrary/IntelLibrary: Successfully initialised Intel IGCL helper.");
            }
            catch (TypeInitializationException ex)
            {
                SharedLogger.logger.Info(ex, $"IntelLibrary/IntelLibrary: TypeInitializationException trying to load the Intel IGCL DLL {Intel_IGCL_DLL}. This generally means you don't have the Intel IGCL driver installed.");
                _initialised = false;
                return;
            }
            catch (DllNotFoundException ex)
            {
                // If we get here then the Intel IGCL DLL wasn't found. We can't continue to use it, so we log the error and exit
                SharedLogger.logger.Info(ex, $"IntelLibrary/IntelLibrary: DllNotFoundException trying to load the Intel IGCL DLL {Intel_IGCL_DLL}. This generally means you don't have the Intel IGCL driver installed.");
                _initialised = false;
                return;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Info(ex, $"IntelLibrary/IntelLibrary: A general exception trying to load the Intel IGCL DLL {Intel_IGCL_DLL}.");
                _initialised = false;
                return;
            }

            SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: Automatically getting the Intel Display Configuration");
            _activeDisplayConfig = GetActiveConfig();

            // If we failed to get the display config, then we can't continue to use the library, so we dispose of it to avoid memory leaks and exit
            if (_activeDisplayConfig == null)
            {
                _activeDisplayConfig = CreateDefaultConfig();
                SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: The active Intel Display Configuration is null. Disposing the IGCL helper to avoid memory leaks");
                _igclApiHelper.Dispose();
                SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: Setting IGCL helper to null");
                _igclApiHelper = null;
                _initialised = false;
                return;
            }

            // If we got a display config, but there are no displays, then we continue
            if (_activeDisplayConfig.Value.Displays.Count == 0 )
            {
                SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: No displays connected to the Intel GPU, so returning an empty display configuration");
                return;
            }

            SharedLogger.logger.Trace($"IntelLibrary/IntelLibrary: Automatically getting the Intel Connected Display Identifiers");
            _allConnectedDisplayIdentifiers = GetAllConnectedDisplayIdentifiers(out bool failure);
        
        }

        ~IntelLibrary()
        {
            SharedLogger.logger.Trace("IntelLibrary/~IntelLibrary: Destroying IGCL Library");
            Dispose(false);
        }

        // Public implementation of Dispose pattern callable by consumers.
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        // Protected implementation of Dispose pattern.
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            if (disposing)
            {
                // Dispose managed state (managed objects).
                _safeHandle?.Dispose();
            }

            // Free unmanaged resources (unmanaged objects) and override finalizer.
            if (_igclApiHelper != null)
            {
                _igclApiHelper.Dispose();
                _igclApiHelper = null;
            }


            if (hIGCLModule != IntPtr.Zero)
            {
                SharedLogger.logger.Trace("IntelLibrary/Dispose: Freeing the Intel IGCL DLL");
                FreeLibrary(hIGCLModule);
                hIGCLModule = IntPtr.Zero;
            }

            _initialised = false;
            _disposed = true;
        }

        public static void KeepVideoCardOn()
        {
            // Not needed for Intel
        }

        public bool IsInstalled
        {
            get
            {
                return _initialised;
            }
        }

        public List<string> PCIVendorIDs
        {
            get
            {
                // Intel PCI Vendor ID
                return new List<string>() { "8086" };
            }
        }

        public INTEL_DISPLAY_CONFIG ActiveDisplayConfig
        {
            get
            {
                if(_activeDisplayConfig == null)
                {
                    SharedLogger.logger.Trace($"IntelLibrary/ActiveDisplayConfig: ActiveDisplayConfig is null, so creating a new one");
                    _activeDisplayConfig = CreateDefaultConfig();
                }
                return _activeDisplayConfig.Value;
            }
            set
            {
                _activeDisplayConfig = value;
            }
        }

        public List<string> CurrentDisplayIdentifiers
        {
            get
            {
                if (_activeDisplayConfig == null)
                    _activeDisplayConfig = CreateDefaultConfig();
                return _activeDisplayConfig.Value.DisplayIdentifiers;
            }
        }

        public static IntelLibrary GetLibrary()
        {
            if (_instance == null)
            {
                _instance = new IntelLibrary();
            }

            return _instance;
        }

        public static void Shutdown()
        {
            if (_instance == null)
            {
                return;
            }

            _instance.Dispose();
            _instance = null;
        }

        public INTEL_DISPLAY_CONFIG CreateDefaultConfig()
        {
            INTEL_DISPLAY_CONFIG myDefaultConfig = new INTEL_DISPLAY_CONFIG
            {
                IsInUse = false
            };

            return myDefaultConfig;
        }

        public bool UpdateActiveConfig() => UpdateActiveConfig(out _, collectConnectedIdentifiers: false);

        internal bool UpdateActiveConfig(out List<string> connectedIdentifiers, bool collectConnectedIdentifiers)
        {
            connectedIdentifiers = null;
            SharedLogger.logger.Trace($"IntelLibrary/UpdateActiveConfig: Updating the currently active config");
            try
            {
                _activeDisplayConfig = GetActiveConfig();
                List<string> connected = GetAllConnectedDisplayIdentifiers(out bool failure);
                _allConnectedDisplayIdentifiers = connected;
                if (collectConnectedIdentifiers && !failure)
                    connectedIdentifiers = new List<string>(connected);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Trace(ex, $"IntelLibrary/UpdateActiveConfig: Exception updating the currently active config");
                return false;
            }

            return true;
        }

        public INTEL_DISPLAY_CONFIG GetActiveConfig()
        {
            SharedLogger.logger.Trace($"IntelLibrary/GetActiveConfig: Getting the currently active config");
            bool allDisplays = true;
            return GetIntelDisplayConfig(allDisplays);
        }

        private static string GetAdapterBaseId(DeviceAdapterPropertiesDto properties) =>
            $"{properties.PciVendorId:X4}_{properties.PciDeviceId:X4}_{properties.PciSubsysVendorId:X4}_{properties.PciSubsysId:X4}_{properties.RevId:X2}";

        private static string GetDisplayAdapterBaseId(DeviceAdapterPropertiesDto properties) =>
            $"VEN_{properties.PciVendorId:X4}&DEV_{properties.PciDeviceId:X4}&REV_{properties.RevId:X2}";

        private static string GetBdfSuffix(DeviceAdapterPropertiesDto properties) =>
            $"&BDF_{properties.AdapterBdf.Bus:X2}_{properties.AdapterBdf.Device:X2}_{properties.AdapterBdf.Function:X2}";

        private static string GetAdapterId(DeviceAdapterPropertiesDto properties, IReadOnlyList<DeviceAdapterPropertiesDto> allProperties)
        {
            string baseId = GetAdapterBaseId(properties);
            return allProperties.Count(item => GetAdapterBaseId(item) == baseId) > 1 ? baseId + GetBdfSuffix(properties) : baseId;
        }

        private static string GetDisplayId(DeviceAdapterPropertiesDto properties, DisplayPropertiesDto display,
            IReadOnlyList<DeviceAdapterPropertiesDto> allProperties)
        {
            string baseId = GetDisplayAdapterBaseId(properties);
            if (allProperties.Count(item => GetDisplayAdapterBaseId(item) == baseId) > 1)
                baseId += GetBdfSuffix(properties);
            return $"{baseId}-PORT_{display.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";
        }

        private static bool SetPowerOptimizationSetting(IGCLDisplayHelper display, PowerOptimizationSettingsDto desired,
            PowerOptimizationSettingsDto current, string displayId)
        {
            if (!desired.UsesLrr || !current.FeatureSpecificData.LrrInfo.RequirePsrDisable)
                return display.SetPowerOptimizationSetting(desired);

            var psrRequest = new PowerOptimizationSettingsDto
            {
                Version = desired.Version,
                PowerOptimizationFeature = (uint)ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_PSR,
                PowerOptimizationPlan = desired.PowerOptimizationPlan,
                PowerSource = desired.PowerSource
            };
            PowerOptimizationSettingsDto? psr = display.GetPowerOptimizationSetting(psrRequest);
            if (!psr.HasValue)
            {
                SharedLogger.logger.Warn($"IntelLibrary/SetPowerOptimizationSetting: Cannot read PSR before changing LRR for display {displayId}.");
                return false;
            }
            if (!psr.Value.Enable)
                return display.SetPowerOptimizationSetting(desired);

            var disabledPsr = psr.Value;
            disabledPsr.Enable = false;
            if (!display.SetPowerOptimizationSetting(disabledPsr))
            {
                SharedLogger.logger.Warn($"IntelLibrary/SetPowerOptimizationSetting: Cannot disable PSR before changing LRR for display {displayId}.");
                return false;
            }

            bool restored = false;
            bool applied;
            try
            {
                applied = display.SetPowerOptimizationSetting(desired);
            }
            finally
            {
                try
                {
                    restored = display.SetPowerOptimizationSetting(psr.Value);
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Error(ex, $"IntelLibrary/SetPowerOptimizationSetting: Could not restore PSR after changing LRR for display {displayId}.");
                }
                if (!restored)
                    SharedLogger.logger.Error($"IntelLibrary/SetPowerOptimizationSetting: PSR was not restored after changing LRR for display {displayId}.");
            }
            return applied && restored;
        }

        private static (List<CustomSourceModeDto> missing, List<CustomSourceModeDto> extra) GetCustomModeChanges(
            IEnumerable<CustomSourceModeDto> savedModes, IEnumerable<CustomSourceModeDto> currentModes, bool savedCaptureComplete)
        {
            var remainingCurrentModes = new List<CustomSourceModeDto>(currentModes);
            var missingModes = new List<CustomSourceModeDto>();
            foreach (var mode in savedModes)
            {
                if (!remainingCurrentModes.Remove(mode))
                    missingModes.Add(mode);
            }
            return (missingModes, savedCaptureComplete ? remainingCurrentModes : new List<CustomSourceModeDto>());
        }

        private INTEL_DISPLAY_CONFIG GetIntelDisplayConfig(bool allDisplays = false)
        {
            // Create empty config struct so we know there are no nulls in there to break the json serializer
            INTEL_DISPLAY_CONFIG myDisplayConfig = CreateDefaultConfig();
            bool captureComplete = true;

            if (_initialised && _igclApiHelper != null)
            {
                
                // Enumerate the Intel GPUs adapters in the sytem
                var adapters = _igclApiHelper.EnumerateAdapters();
                var adapterPropertiesList = adapters.Select(adapter => adapter.GetProperties()).ToList();
                if (adapterPropertiesList.GroupBy(properties => GetDisplayAdapterBaseId(properties) + GetBdfSuffix(properties)).Any(group => group.Count() > 1))
                    throw new IntelLibraryException("Intel adapters have indistinguishable PCI bus addresses.");
                int adapterTotalCount = adapters.Count;
                int adapterNum = 0;

                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Found {adapterTotalCount} Intel GPU adapter(s)");


                // Go through each adapter
                foreach (var adapter in adapters)
                {
                    adapterNum++;
                    // Get adapter properties
                    var adapterProperties = adapter.GetProperties();
                    var adapterDeviceID = GetAdapterId(adapterProperties, adapterPropertiesList);

                    SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Processing Intel GPU adapter {adapterNum}({adapterProperties.Name}), PCI Device ID: 0x{adapterProperties.PciDeviceId:X4}, device type {adapterProperties.DeviceType} ({adapterNum}/{adapterTotalCount}");                    


                    // Create adapter storage struct
                    INTEL_ADAPTER newAdapter = new INTEL_ADAPTER();
                    newAdapter.AdapterID = adapterDeviceID;
                    newAdapter.Name = adapter.Name;
                    newAdapter.AdapterProperties = adapterProperties;                    

                    //------------------------------------
                    // CHECK FOR COMBINED DISPLAY CONFIGURATION PER ADAPTER
                    //------------------------------------
                    

                    try
                    {
                        var combinedDisplay = adapter.GetCombinedDisplay();
                        SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got Combined Display settings for adapter {adapterNum}");

                        if (combinedDisplay.HasValue)
                        {
                            if (combinedDisplay.Value.NumOutputs > 1)
                            {
                                newAdapter.IsCombinedDisplay = true;
                                myDisplayConfig.CombinedDisplayIsInUse = true;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Adapter {adapterNum} has a Combined Display with {combinedDisplay.Value.NumOutputs} outputs, {combinedDisplay.Value.CombinedDesktopWidth}x{combinedDisplay.Value.CombinedDesktopHeight}");
                            }
                            else
                            {
                                newAdapter.IsCombinedDisplay = false;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Adapter {adapterNum} does not currently have a Combined Display.");
                            }                            
                            newAdapter.CombinedDisplay= combinedDisplay.Value;   
                            newAdapter.CombinedDisplayIsSupported = true;
                        }
                        else
                        {
                            newAdapter.CombinedDisplayIsSupported = false;
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Combined Display not supported for adapter {adapterNum}.");
                        }
                    }
                    catch (IGCLException ex)
                    {
                        SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: IGCLException getting Combined Display settings for adapter {adapterNum}.");
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting Combined Display settings for adapter {adapterNum}.");
                    }

                    //------------------------------------
                    // READ PER-ADAPTER 3D SETTINGS
                    //------------------------------------
                    try
                    {
                        var threeDHelper = _igclApiHelper.Get3DHelper(adapter);
                        var threeDCaps = threeDHelper.GetSupported3DCapabilities();
                        if (threeDCaps.HasValue && threeDCaps.Value.NumSupportedFeatures > 0)
                        {
                            newAdapter.IsSupportedThreeDSettings = true;
                            ctl_3d_feature_t[] features3D = new[]
                            {
                                ctl_3d_feature_t.CTL_3D_FEATURE_FRAME_PACING,
                                ctl_3d_feature_t.CTL_3D_FEATURE_ENDURANCE_GAMING,
                                ctl_3d_feature_t.CTL_3D_FEATURE_FRAME_LIMIT,
                                ctl_3d_feature_t.CTL_3D_FEATURE_ANISOTROPIC,
                                ctl_3d_feature_t.CTL_3D_FEATURE_CMAA,
                                ctl_3d_feature_t.CTL_3D_FEATURE_TEXTURE_FILTERING_QUALITY,
                                ctl_3d_feature_t.CTL_3D_FEATURE_ADAPTIVE_TESSELLATION,
                                ctl_3d_feature_t.CTL_3D_FEATURE_SHARPENING_FILTER,
                                ctl_3d_feature_t.CTL_3D_FEATURE_MSAA,
                                ctl_3d_feature_t.CTL_3D_FEATURE_GAMING_FLIP_MODES,
                                ctl_3d_feature_t.CTL_3D_FEATURE_ADAPTIVE_SYNC_PLUS,
                                ctl_3d_feature_t.CTL_3D_FEATURE_LOW_LATENCY,
                                ctl_3d_feature_t.CTL_3D_FEATURE_FRAME_GENERATION,
                            };
                            var featureDetails = threeDHelper.GetSupported3DFeatureDetails();
                            if (featureDetails == null)
                                throw new InvalidOperationException("The driver did not return 3D feature details.");
                            foreach (var detail in featureDetails.Where(detail => features3D.Contains(detail.FeatureType)))
                            {
                                var featureType = detail.FeatureType;
                                try
                                {
                                    var getRequest = IGCL3DHelper.Create3DFeatureGetRequest(featureType, detail.ValueType);
                                    if (detail.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_CUSTOM)
                                    {
                                        int size = featureType switch
                                        {
                                            ctl_3d_feature_t.CTL_3D_FEATURE_ENDURANCE_GAMING => Marshal.SizeOf<ctl_endurance_gaming_t>(),
                                            ctl_3d_feature_t.CTL_3D_FEATURE_ADAPTIVE_SYNC_PLUS => Marshal.SizeOf<ctl_adaptivesync_getset_t>(),
                                            _ => 0
                                        };
                                        if (size == 0)
                                        {
                                            SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: No custom 3D payload is known for feature {featureType} on adapter {adapterNum}.");
                                            (myDisplayConfig.ReadFailures ??= new()).Add(DriverSettingsComparison.IntelFeature(featureType));
                                            captureComplete = false;
                                            continue;
                                        }
                                        getRequest.CustomValue = new List<byte>(new byte[size]);
                                    }
                                    var result = threeDHelper.Get3DFeature(getRequest);
                                    if (result.HasValue)
                                    {
                                        newAdapter.ThreeDSettings.Add(result.Value);
                                        SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got 3D feature {featureType} for adapter {adapterNum}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: Could not capture supported 3D feature {featureType} for adapter {adapterNum}.");
                                        (myDisplayConfig.ReadFailures ??= new()).Add(DriverSettingsComparison.IntelFeature(featureType));
                                        captureComplete = false;
                                    }
                                }
                                catch (IGCLException ex) when (ex.Result == ctl_result_t.CTL_RESULT_ERROR_DATA_NOT_FOUND)
                                {
                                    // An advertised feature can have no global value to save or restore.
                                    SharedLogger.logger.Trace(ex, $"IntelLibrary/GetIntelDisplayConfig: No data for 3D feature {featureType} on adapter {adapterNum}.");
                                }
                                catch (Exception ex)
                                {
                                    SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting 3D feature {featureType} for adapter {adapterNum}.");
                                    (myDisplayConfig.ReadFailures ??= new()).Add(DriverSettingsComparison.IntelFeature(featureType));
                                    captureComplete = false;
                                }
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got {newAdapter.ThreeDSettings.Count} 3D feature(s) for adapter {adapterNum}");
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: No 3D features supported for adapter {adapterNum}");
                        }
                    }
                    catch (IGCLException ex)
                    {
                        SharedLogger.logger.Warn(ex, $"IntelLibrary/GetIntelDisplayConfig: IGCLException getting 3D capabilities for adapter {adapterNum}, skipping.");
                        (myDisplayConfig.ReadFailures ??= new()).Add("3D settings");
                        captureComplete = false;
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Warn(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting 3D capabilities for adapter {adapterNum}, skipping.");
                        (myDisplayConfig.ReadFailures ??= new()).Add("3D settings");
                        captureComplete = false;
                    }

                    //------------------------------------
                    // READ PER-ADAPTER VIDEO PROCESSING (MEDIA) SETTINGS
                    //------------------------------------
                    try
                    {
                        var mediaHelper = _igclApiHelper.GetMediaHelper(adapter);
                        var mediaCaps = mediaHelper.GetSupportedVideoProcessingCapabilities();
                        if (mediaCaps.HasValue && mediaCaps.Value.NumSupportedFeatures > 0)
                        {
                            newAdapter.IsSupportedVideoProcessing = true;
                            var standardColorCorrection = mediaHelper.GetStandardColorCorrection();
                            if (standardColorCorrection.HasValue)
                            {
                                newAdapter.IsSupportedStandardColorCorrection = true;
                                newAdapter.StandardColorCorrection = standardColorCorrection.Value;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got standard colour correction for adapter {adapterNum}");
                            }
                            else if (mediaCaps.Value.Features.Any(feature =>
                                feature.FeatureType == ctl_video_processing_feature_t.CTL_VIDEO_PROCESSING_FEATURE_STANDARD_COLOR_CORRECTION))
                            {
                                SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: Could not capture supported standard colour correction for adapter {adapterNum}.");
                                (myDisplayConfig.ReadFailures ??= new()).Add("colour correction");
                                captureComplete = false;
                            }
                            // Query only driver-reported features, using each feature's reported value type.
                            foreach (var mediaFeature in mediaCaps.Value.Features)
                            {
                                // Standard colour correction is saved and applied via its typed field above.
                                if (mediaFeature.FeatureType == ctl_video_processing_feature_t.CTL_VIDEO_PROCESSING_FEATURE_STANDARD_COLOR_CORRECTION)
                                    continue;

                                try
                                {
                                    var getRequest = IGCLMediaHelper.CreateVideoProcessingFeatureGetRequest(mediaFeature.FeatureType, mediaFeature.ValueType);
                                    var result = mediaHelper.GetVideoProcessingFeature(getRequest);
                                    if (result.HasValue)
                                    {
                                        newAdapter.VideoProcessingSettings.Add(result.Value);
                                        SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got video processing feature {mediaFeature.FeatureType} for adapter {adapterNum}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: Could not capture supported video processing feature {mediaFeature.FeatureType} for adapter {adapterNum}.");
                                        (myDisplayConfig.ReadFailures ??= new()).Add(DriverSettingsComparison.IntelFeature(mediaFeature.FeatureType));
                                        captureComplete = false;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting video processing feature {mediaFeature.FeatureType} for adapter {adapterNum}.");
                                    (myDisplayConfig.ReadFailures ??= new()).Add(DriverSettingsComparison.IntelFeature(mediaFeature.FeatureType));
                                    captureComplete = false;
                                }
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got {newAdapter.VideoProcessingSettings.Count} video processing feature(s) for adapter {adapterNum}");
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: No video processing features supported for adapter {adapterNum}");
                        }
                    }
                    catch (IGCLException ex)
                    {
                        SharedLogger.logger.Warn(ex, $"IntelLibrary/GetIntelDisplayConfig: IGCLException getting video processing capabilities for adapter {adapterNum}, skipping.");
                        (myDisplayConfig.ReadFailures ??= new()).Add("video processing");
                        captureComplete = false;
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Warn(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting video processing capabilities for adapter {adapterNum}, skipping.");
                        (myDisplayConfig.ReadFailures ??= new()).Add("video processing");
                        captureComplete = false;
                    }

                    // Add adapter to config
                    myDisplayConfig.PhysicalAdapters.Add(adapterDeviceID, newAdapter);

                    // Enumerate displays for this adapter
                    var displays = adapter.EnumerateDisplayOutputs();
                    int displayTotalCount = displays.Count;
                    int displayCount = 0;
                    
                    SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Found {displayTotalCount} display(s) on adapter {adapterNum}");

                    foreach (var display in displays)
                    {

                        displayCount++;

                        DisplayPropertiesDto displayProperties;
                        try
                        {
                            displayProperties = display.GetProperties();
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting display properties for display {display.Name} on adapter {adapterNum}. Skipping display.");
                            (myDisplayConfig.ReadFailures ??= new()).Add("display properties");
                            captureComplete = false;
                            continue;
                        }

                        string logDisplayId = $"{display.Name}|{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";

                        // Skip inactive displays (inactive displays are not part of the current desktop so are not in use now)
                        if (((uint)displayProperties.DisplayConfigFlags & (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE) != (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE)
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/GetCurrentDisplayIdentifiers: Skipping inactive display {logDisplayId} on Adapter {adapterNum}");
                            continue;
                        }

                        SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Processing display {displayCount}/{displayTotalCount} on adapter {adapterNum}");

                        // Create display with settings
                        INTEL_DISPLAY_WITH_SETTINGS newDisplay = new INTEL_DISPLAY_WITH_SETTINGS();
                        



                        // Set basic info                     
                        newDisplay.DisplayProperties = displayProperties;
                        // Derive connector type gating booleans.
                        // isDisplayPort / isHdmi gate protocol-specific features (Arc Sync = DP/HDMI VRR, HDMI quality, etc.).
                        // isMipi covers the internal laptop panel (MIPI-DSI/eDP via IGCL).
                        // isDigitalWithProtocol covers all digital outputs that support colour/feature APIs:
                        //   DP, HDMI, MIPI (internal panel), and DVI.
                        // CRT and INVALID are the only types excluded.
                        bool isDisplayPort        = displayProperties.Type == ctl_display_output_types_t.CTL_DISPLAY_OUTPUT_TYPES_DISPLAYPORT;
                        bool isHdmi               = displayProperties.Type == ctl_display_output_types_t.CTL_DISPLAY_OUTPUT_TYPES_HDMI;
                        bool isMipi               = displayProperties.Type == ctl_display_output_types_t.CTL_DISPLAY_OUTPUT_TYPES_MIPI;
                        bool isDvi                = displayProperties.Type == ctl_display_output_types_t.CTL_DISPLAY_OUTPUT_TYPES_DVI;
                        bool isDigitalWithProtocol = isDisplayPort || isHdmi || isMipi || isDvi;
                        SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Display {logDisplayId} output type is {displayProperties.Type}. isDisplayPort={isDisplayPort}, isHdmi={isHdmi}, isMipi={isMipi}, isDvi={isDvi}, isDigitalWithProtocol={isDigitalWithProtocol}.");
                        // make up a adapter DeviceID that includes the PCI device and subsystem IDs that we can match on.
                        newDisplay.DeviceID = adapterDeviceID;
                        
                        // Get display settings
                        try
                        {
                            var displaySettings = display.GetDisplaySettings();
                            if (displaySettings.HasValue)
                            {
                                newDisplay.DisplaySettings = displaySettings.Value;
                                newDisplay.IsSupportedDisplaySettings = Convert.ToUInt64((object)newDisplay.DisplaySettings.ValidFlags) != 0 ||
                                    Convert.ToUInt64((object)newDisplay.DisplaySettings.ControllableFlags) != 0;
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got display settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("display settings");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting display settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        // Get the active per-display colour transformation. This is separate from
                        // the adapter-wide media video-processing features and can contain the
                        // display's 1D/3D LUT or 3x3 colour matrix used by Intel Graphics Command Center.
                        try
                        {
                            var pixelTransformationCapability = display.PixelTransformationGetConfig(PixtxPipeGetConfigDto.CreateCapabilityRequest());
                            if (pixelTransformationCapability.HasValue)
                            {
                                var supportedBlocks = pixelTransformationCapability.Value.Blocks ?? new List<PixtxBlockConfigDto>();
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Pixel transformation capability for display {logDisplayId} on adapter {adapterNum}: {supportedBlocks.Count} block(s): {string.Join(", ", supportedBlocks.Select(block => $"Id={block.BlockId},Type={block.BlockType}"))}");
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Pixel transformation capability is unavailable for display {logDisplayId} on adapter {adapterNum}");
                            }

                            var pixelTransformation = display.PixelTransformationGetConfig(PixtxPipeGetConfigDto.CreateCurrentRequest());
                            if (pixelTransformation.HasValue && pixelTransformation.Value.Blocks is { Count: > 0 })
                            {
                                newDisplay.PixelTransformationSettings = pixelTransformation.Value;
                                newDisplay.IsSupportedPixelTransformation = true;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Got {pixelTransformation.Value.Blocks.Count} current pixel transformation block(s) for display {logDisplayId} on adapter {adapterNum}");
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: No current pixel transformation blocks were available for display {logDisplayId} on adapter {adapterNum}");
                            }
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("pixel transformation");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting pixel transformation settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        // Make a display name that works across reboots
                        try
                        {
                            
                            var manufacturerCode = "";
                            var productCode = "";
                            try {
                                var edidBytes = display.GetPanelEdidData();
                                if (edidBytes != null)
                                {
                                    var edid = new EDID(edidBytes);
                                    newDisplay.Edid = edidBytes;
                                    manufacturerCode = edid.ManufacturerCode.ToString();
                                    productCode = edid.ProductCode.ToString();
                                    SharedLogger.logger.Trace($"IntelLibrary/GetAllConnectedDisplayIdentifiers: Successfully got EDID for display Index {displayCount} on Adapter {adapterNum}");
                                }
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error($"IntelLibrary/GetAllConnectedDisplayIdentifiers: ERROR - Failed to get EDID for display Index {displayCount} on Adapter {adapterNum}: {ex.Message}");
                            }
                            newDisplay.Name = $"Display_{manufacturerCode}_{productCode}_{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting display settings for display {logDisplayId} on adapter {adapterNum}.");
                            // Backup Display name if EDID lookup fails
                            newDisplay.Name = $"Display_{logDisplayId}_{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";
                        }


                        //------------------------------------
                        // GET DISPLAY TIMING / RESOLUTION / REFRESH / ACTIVE STATE
                        //------------------------------------
                        try
                        {
                            newDisplay.DisplayTiming = display.GetTiming();
                            (newDisplay.ResolutionWidth, newDisplay.ResolutionHeight) = display.GetResolution();
                            newDisplay.RefreshRateHz = display.GetRefreshRateHz();
                            newDisplay.IsActive = display.IsActive();
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got timing/resolution/refresh/active for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting timing/resolution/refresh/active for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET DISPLAY ENCODER PROPERTIES
                        //------------------------------------
                        try
                        {
                            var encoderProperties = display.GetAdapterDisplayEncoderProperties();
                            if (encoderProperties.HasValue)
                                newDisplay.AdapterDisplayEncoderProperties = encoderProperties.Value;
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got adapter display encoder properties for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting adapter display encoder properties for display {logDisplayId} on adapter {adapterNum}.");
                        }
                        
                        //------------------------------------
                        // GET INTEGER SCALING (RETRO SCALING) SETTINGS
                        //------------------------------------
                        try
                        {
                            var retroScalingCaps = display.GetSupportedRetroScalingCapability();
                            if (retroScalingCaps.HasValue)
                            {
                                newDisplay.RetroScalingCaps = retroScalingCaps.Value;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got retro scaling caps for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                                var retroScalingSettings = display.GetRetroScalingSettings();
                                if (retroScalingSettings.HasValue)
                                    newDisplay.RetroScalingSettings = retroScalingSettings.Value;
                                uint retroScalingMask =
                                    (uint)(ctl_retro_scaling_type_flag_t.CTL_RETRO_SCALING_TYPE_FLAG_INTEGER |
                                        ctl_retro_scaling_type_flag_t.CTL_RETRO_SCALING_TYPE_FLAG_NEAREST_NEIGHBOUR);
                                newDisplay.IsSupportedIntegerScaling = (newDisplay.RetroScalingCaps.SupportedRetroScaling & retroScalingMask) != 0;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Integer scaling settings for display {logDisplayId}: Supported={newDisplay.RetroScalingCaps.SupportedRetroScaling}, Enabled={newDisplay.RetroScalingSettings.Enable}, Type={newDisplay.RetroScalingSettings.RetroScalingType}");
                            }
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("integer scaling");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting retro scaling settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET GPU SCALING SETTINGS
                        //------------------------------------
                        try
                        {
                            var scalingCaps = display.GetSupportedScalingCapability();
                            if (scalingCaps.HasValue)
                            {
                                newDisplay.ScalingCaps = scalingCaps.Value;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got scaling caps for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                                var currentScaling = display.GetCurrentScaling();
                                if (currentScaling.HasValue)
                                    newDisplay.ScalingSettings = currentScaling.Value;
                                uint gpuScalingMask =
                                    (uint)(ctl_scaling_type_flag_t.CTL_SCALING_TYPE_FLAG_CENTERED |
                                        ctl_scaling_type_flag_t.CTL_SCALING_TYPE_FLAG_STRETCHED |
                                        ctl_scaling_type_flag_t.CTL_SCALING_TYPE_FLAG_ASPECT_RATIO_CENTERED_MAX |
                                        ctl_scaling_type_flag_t.CTL_SCALING_TYPE_FLAG_CUSTOM);
                                newDisplay.IsSupportedGPUScaling = (newDisplay.ScalingCaps.SupportedScaling & gpuScalingMask) != 0;
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: GPU scaling settings for display {logDisplayId}: Supported={newDisplay.ScalingCaps.SupportedScaling}, Enabled={newDisplay.ScalingSettings.Enable}, Type={newDisplay.ScalingSettings.ScalingType}");
                            }
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("GPU scaling");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting scaling settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET IMAGE SHARPENING SETTINGS
                        //------------------------------------
                        if (isDigitalWithProtocol)
                        {
                            try
                            {
                                var sharpnessCaps = display.GetSharpnessCaps();
                                if (sharpnessCaps.HasValue)
                                {
                                    newDisplay.SharpnessCaps = sharpnessCaps.Value;
                                    SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got sharpness caps for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                                    var currentSharpness = display.GetCurrentSharpness();
                                    if (currentSharpness.HasValue)
                                        newDisplay.SharpnessSettings = currentSharpness.Value;
                                    newDisplay.IsSupportedImageSharpening = newDisplay.SharpnessCaps.SupportedFilterFlags != 0;
                                    SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Image sharpening settings for display {logDisplayId}: Enabled={newDisplay.SharpnessSettings.Enable}, FilterType={newDisplay.SharpnessSettings.FilterType}, Intensity={newDisplay.SharpnessSettings.Intensity}");
                                }
                            }
                            catch (Exception ex)
                            {
                                (myDisplayConfig.ReadFailures ??= new()).Add("image sharpening");
                                SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting image sharpening settings for display {logDisplayId} on adapter {adapterNum}.");
                            }
                        }

                        //------------------------------------
                        // GET POWER OPTIMIZATION SETTINGS
                        //------------------------------------
                        try
                        {
                            var powerOptCaps = display.GetPowerOptimizationCaps(1) ?? display.GetPowerOptimizationCaps();
                            if (powerOptCaps.HasValue)
                            {
                                newDisplay.PowerOptimizationCaps = powerOptCaps.Value;
                                newDisplay.IsSupportedPowerOptimization = newDisplay.PowerOptimizationCaps.SupportedFeatures != 0;
                                if (newDisplay.IsSupportedPowerOptimization)
                                {
                                    var features = new[]
                                    {
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_FBC,
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_PSR,
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_DPST,
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_LRR,
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_LACE,
                                        ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_SPH
                                    };
                                    uint knownFeatures = features.Aggregate(0u, (mask, feature) => mask | (uint)feature);
                                    uint unknownFeatures = newDisplay.PowerOptimizationCaps.SupportedFeatures & ~knownFeatures;
                                    if (unknownFeatures != 0)
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: Power feature mask 0x{unknownFeatures:X} is not handled for display {logDisplayId}.");
                                        (myDisplayConfig.ReadFailures ??= new()).Add("power optimisation");
                                        captureComplete = false;
                                    }
                                    var plans = new[]
                                    {
                                        ctl_power_optimization_plan_t.CTL_POWER_OPTIMIZATION_PLAN_BALANCED,
                                        ctl_power_optimization_plan_t.CTL_POWER_OPTIMIZATION_PLAN_HIGH_PERFORMANCE,
                                        ctl_power_optimization_plan_t.CTL_POWER_OPTIMIZATION_PLAN_POWER_SAVER
                                    };
                                    var sources = new[] { ctl_power_source_t.CTL_POWER_SOURCE_AC, ctl_power_source_t.CTL_POWER_SOURCE_DC };
                                    foreach (var feature in features.Where(feature => (newDisplay.PowerOptimizationCaps.SupportedFeatures & (uint)feature) != 0))
                                    {
                                        int capturedCount = 0;
                                        foreach (var plan in plans)
                                        foreach (var source in sources)
                                        {
                                            if (feature == ctl_power_optimization_flag_t.CTL_POWER_OPTIMIZATION_FLAG_DPST &&
                                                source != ctl_power_source_t.CTL_POWER_SOURCE_DC)
                                                continue;
                                            try
                                            {
                                                var request = new PowerOptimizationSettingsDto
                                                {
                                                    Version = newDisplay.PowerOptimizationCaps.Version,
                                                    PowerOptimizationFeature = (uint)feature,
                                                    PowerOptimizationPlan = plan,
                                                    PowerSource = source
                                                };
                                                var result = display.GetPowerOptimizationSetting(request);
                                                if (result.HasValue)
                                                {
                                                    newDisplay.PowerOptimizationSettingsByFeature.Add(result.Value);
                                                    capturedCount++;
                                                }
                                                else
                                                {
                                                    SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Power feature {feature}, plan {plan}, source {source} is unavailable for display {logDisplayId}.");
                                                }
                                            }
                                            catch (IGCLException ex) when (
                                                ex.Result == ctl_result_t.CTL_RESULT_ERROR_INVALID_POWERFEATURE_OPTIMIZATION_FLAG ||
                                                ex.Result == ctl_result_t.CTL_RESULT_ERROR_INVALID_POWERSOURCE_TYPE_FOR_DPST)
                                            {
                                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Power feature {feature}, plan {plan}, source {source} is unavailable for display {logDisplayId}: {ex.Result}.");
                                            }
                                            catch (IGCLException ex)
                                            {
                                                SharedLogger.logger.Warn(ex, $"IntelLibrary/GetIntelDisplayConfig: Could not capture power feature {feature}, plan {plan}, source {source} for display {logDisplayId}.");
                                                (myDisplayConfig.ReadFailures ??= new()).Add("power optimisation");
                                                captureComplete = false;
                                            }
                                        }
                                        if (capturedCount == 0)
                                        {
                                            SharedLogger.logger.Warn($"IntelLibrary/GetIntelDisplayConfig: No settings captured for supported power feature {feature} on display {logDisplayId}.");
                                            (myDisplayConfig.ReadFailures ??= new()).Add("power optimisation");
                                            captureComplete = false;
                                        }
                                    }
                                }
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got power optimization settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting power optimization settings for display {logDisplayId} on adapter {adapterNum}.");
                            (myDisplayConfig.ReadFailures ??= new()).Add("power optimisation");
                            captureComplete = false;
                        }

                        //------------------------------------
                        // GET BRIGHTNESS SETTINGS
                        //------------------------------------
                        try
                        {
                            var brightness = display.GetBrightnessSetting();
                            if (brightness.HasValue)
                                newDisplay.Brightness = brightness.Value;
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got brightness settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("brightness");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting brightness settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET LACE CONFIG
                        //------------------------------------
                        try
                        {
                            var laceConfig = display.GetLACEConfig();
                            if (laceConfig.HasValue)
                            {
                                newDisplay.LaceConfig = laceConfig.Value;
                                newDisplay.IsEnabledLaceConfig = newDisplay.LaceConfig.Enabled;
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got LACE config for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("adaptive contrast");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting LACE config for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET SOFTWARE PSR SETTINGS
                        //------------------------------------
                        try
                        {
                            var softwarePsr = display.SoftwarePSR(newDisplay.SoftwarePsrSettings);
                            if (softwarePsr.HasValue)
                            {
                                newDisplay.SoftwarePsrSettings = softwarePsr.Value;
                                newDisplay.IsEnabledSoftwarePsrSettings = newDisplay.SoftwarePsrSettings.Enable;
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got Software PSR settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            (myDisplayConfig.ReadFailures ??= new()).Add("panel self refresh");
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting Software PSR settings for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        //------------------------------------
                        // GET INTEL ARC SYNC SETTINGS
                        //------------------------------------
                        if (isDigitalWithProtocol)
                        {
                            try
                            {
                                var arcSyncParams = display.GetIntelArcSyncInfoForMonitor();
                                if (arcSyncParams.HasValue)
                                {
                                    newDisplay.IntelArcSyncMonitorParams = arcSyncParams.Value;
                                    newDisplay.IsSupportedIntelArcSync = newDisplay.IntelArcSyncMonitorParams.IsIntelArcSyncSupported;
                                    if (newDisplay.IsSupportedIntelArcSync)
                                    {
                                        var arcSyncProfile = display.GetIntelArcSyncProfile();
                                        if (arcSyncProfile.HasValue)
                                            newDisplay.IntelArcSyncProfile = arcSyncProfile.Value;
                                    }
                                }
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got Intel Arc Sync settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                            }
                            catch (Exception ex)
                            {
                                (myDisplayConfig.ReadFailures ??= new()).Add("Arc Sync");
                                SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting Intel Arc Sync settings for display {logDisplayId} on adapter {adapterNum}.");
                            }
                        }

                        //------------------------------------
                        // GET WIRE FORMAT SETTINGS
                        //------------------------------------
                        if (isDigitalWithProtocol)
                        {
                            try
                            {
                                var wireFormat = display.GetWireFormat();
                                if (wireFormat.HasValue)
                                {
                                    newDisplay.WireFormat = wireFormat.Value;
                                    bool wireFormatSupported = false;
                                    var supportedWireFormats = newDisplay.WireFormat.SupportedWireFormat;

                                    if (supportedWireFormats != null)
                                    {
                                        foreach (var supportedWireFormat in supportedWireFormats)
                                        {
                                            if (supportedWireFormat.ColorDepth != 0)
                                            {
                                                wireFormatSupported = true;
                                                break;
                                            }
                                        }
                                    }

                                    newDisplay.IsSupportedWireFormat = wireFormatSupported;
                                }
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got wire format settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                            }
                            catch (Exception ex)
                            {
                                (myDisplayConfig.ReadFailures ??= new()).Add("wire format");
                                SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting wire format settings for display {logDisplayId} on adapter {adapterNum}.");
                            }
                        }

                        //------------------------------------
                        // GET DYNAMIC CONTRAST ENHANCEMENT SETTINGS
                        //------------------------------------
                        if (isDigitalWithProtocol)
                        {
                            try
                            {
                                var dce = display.GetDynamicContrastEnhancement();
                                if (dce.HasValue)
                                {
                                    (newDisplay.DynamicContrastEnhancement, newDisplay.DynamicContrastEnhancementHistogram) = dce.Value;
                                    newDisplay.IsSupportedDynamicContrastEnhancement = newDisplay.DynamicContrastEnhancement.IsSupported;
                                }
                                SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got dynamic contrast enhancement settings for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                            }
                            catch (Exception ex)
                            {
                                (myDisplayConfig.ReadFailures ??= new()).Add("dynamic contrast");
                                SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting dynamic contrast enhancement settings for display {logDisplayId} on adapter {adapterNum}.");
                            }
                        }

                        //------------------------------------
                        // GET CUSTOM MODES
                        //------------------------------------
                        try
                        {
                            var customModesResult = display.GetCustomModes();
                            if (customModesResult.HasValue)
                            {
                                newDisplay.CustomModeArgs = customModesResult.Value.Args;
                                newDisplay.CustomModes = customModesResult.Value.Modes ?? new List<CustomSourceModeDto>();
                                newDisplay.CustomModesCaptured = true;
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got custom modes for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting custom modes for display {logDisplayId} on adapter {adapterNum}.");
                            (myDisplayConfig.ReadFailures ??= new()).Add("custom modes");
                            captureComplete = false;
                        }

                        //------------------------------------
                        // GET VBLANK TIMESTAMP
                        //------------------------------------
                        try
                        {
                            var vblankTimestamp = display.GetVblankTimestamp();
                            if (vblankTimestamp.HasValue)
                                newDisplay.VblankTimestamp = vblankTimestamp.Value;
                            SharedLogger.logger.Trace($"IntelLibrary/GetIntelDisplayConfig: Successfully got vblank timestamp for display {logDisplayId} ({displayCount}/{displayTotalCount}) on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/GetIntelDisplayConfig: Exception getting vblank timestamp for display {logDisplayId} on adapter {adapterNum}.");
                        }

                        // 3. Create a unique Hardware PCI ID + Target ID
                        // Format: VEN_8086&DEV_XXXX&REV_XX-PORT_X
                        
                        newDisplay.DisplayDeviceID = GetDisplayId(adapterProperties, displayProperties, adapterPropertiesList);

                        // Add display to configuration
                        myDisplayConfig.Displays.Add(newDisplay.DisplayDeviceID, newDisplay);
                    }
                    
                }

                // Get display identifiers
                myDisplayConfig.DisplayIdentifiers = GetCurrentDisplayIdentifiers(out bool failure);
                myDisplayConfig.IsInUse = true;
                myDisplayConfig.SettingsCaptureVersion = captureComplete ? 1 : 0;
            }
            else
            {
                SharedLogger.logger.Error($"IntelLibrary/GetIntelDisplayConfig: ERROR - Tried to run GetIntelDisplayConfig but the Intel IGCL library isn't initialised! This generally means you don't have an Intel video card in your machine.");
                return CreateDefaultConfig();
            }
            
            // Return the configuration
            return myDisplayConfig;
        }

        public string PrintActiveConfig()
        {
            INTEL_DISPLAY_CONFIG displayConfig = ActiveDisplayConfig;
            var sb = new StringBuilder();

            sb.AppendLine("****** INTEL VIDEO CARDS *******");

            if (displayConfig.PhysicalAdapters.Count == 0)
            {
                sb.AppendLine("No Intel Video Cards detected.");
                sb.AppendLine();
                return sb.ToString();
            }

            sb.AppendLine($"Number of Intel adapters found: {displayConfig.PhysicalAdapters.Count}");
            sb.AppendLine($"Combined Display in use: {displayConfig.CombinedDisplayIsInUse}");
            sb.AppendLine();

            // Physical Adapters
            foreach (var adapterKvp in displayConfig.PhysicalAdapters)
            {
                string adapterKey = adapterKvp.Key;
                INTEL_ADAPTER myAdapter = adapterKvp.Value;

                sb.AppendLine($"Adapter: {adapterKey}");
                sb.AppendLine($"  Name: {myAdapter.Name}");
                sb.AppendLine($"  AdapterID: {myAdapter.AdapterID}");
                sb.AppendLine($"  AdapterIndex: {myAdapter.AdapterIndex}");
                sb.AppendLine($"  AdapterProperties: {myAdapter.AdapterProperties}");
                sb.AppendLine($"  CombinedDisplayIsSupported: {myAdapter.CombinedDisplayIsSupported}");
                sb.AppendLine($"  IsCombinedDisplay: {myAdapter.IsCombinedDisplay}");
                if (myAdapter.IsCombinedDisplay)
                {
                    sb.AppendLine($"  CombinedDisplay: {myAdapter.CombinedDisplay}");
                }
                // 3D Settings
                sb.AppendLine($"  IsSupportedThreeDSettings: {myAdapter.IsSupportedThreeDSettings}");
                if (myAdapter.IsSupportedThreeDSettings && myAdapter.ThreeDSettings != null && myAdapter.ThreeDSettings.Count > 0)
                {
                    sb.AppendLine($"  ThreeDSettings ({myAdapter.ThreeDSettings.Count} feature(s)):");
                    for (int i = 0; i < myAdapter.ThreeDSettings.Count; i++)
                    {
                        sb.AppendLine($"    3DFeature[{i}]: Feature={myAdapter.ThreeDSettings[i].FeatureType} ValueType={myAdapter.ThreeDSettings[i].ValueType} Value={myAdapter.ThreeDSettings[i].Value}");
                    }
                }
                // Video Processing Settings
                sb.AppendLine($"  IsSupportedVideoProcessing: {myAdapter.IsSupportedVideoProcessing}");
                if (myAdapter.IsSupportedStandardColorCorrection)
                {
                    sb.AppendLine($"  StandardColorCorrection: Enabled={myAdapter.StandardColorCorrection.Enable} Brightness={myAdapter.StandardColorCorrection.Brightness} Contrast={myAdapter.StandardColorCorrection.Contrast} Hue={myAdapter.StandardColorCorrection.Hue} Saturation={myAdapter.StandardColorCorrection.Saturation}");
                }
                if (myAdapter.IsSupportedVideoProcessing && myAdapter.VideoProcessingSettings != null && myAdapter.VideoProcessingSettings.Count > 0)
                {
                    sb.AppendLine($"  VideoProcessingSettings ({myAdapter.VideoProcessingSettings.Count} feature(s)):");
                    for (int i = 0; i < myAdapter.VideoProcessingSettings.Count; i++)
                    {
                        sb.AppendLine($"    VideoProcessingFeature[{i}]: Feature={myAdapter.VideoProcessingSettings[i].FeatureType} ValueType={myAdapter.VideoProcessingSettings[i].ValueType} Value={myAdapter.VideoProcessingSettings[i].Value} CustomValueBytes={myAdapter.VideoProcessingSettings[i].CustomValue?.Count ?? 0}");
                    }
                }
                sb.AppendLine();
            }

            // Displays
            sb.AppendLine("INTEL DISPLAYS");
            foreach (var displayKvp in displayConfig.Displays)
            {
                string displayKey = displayKvp.Key;
                INTEL_DISPLAY_WITH_SETTINGS display = displayKvp.Value;

                sb.AppendLine($"Display: {displayKey}");
                sb.AppendLine($"  Name: {display.Name}");
                sb.AppendLine($"  DisplayDeviceID: {display.DisplayDeviceID}");
                sb.AppendLine($"  DeviceID: {display.DeviceID}");
                sb.AppendLine($"  DisplayIndex: {display.DisplayIndex} AdapterIndex: {display.AdapterIndex}");
                sb.AppendLine($"  IsActive: {display.IsActive}");
                sb.AppendLine($"  Resolution: {display.ResolutionWidth}x{display.ResolutionHeight} @ {display.RefreshRateHz}Hz");
                sb.AppendLine($"  DisplayProperties: {display.DisplayProperties}");
                sb.AppendLine($"  DisplayTiming: {display.DisplayTiming}");

                // Integer Scaling
                sb.AppendLine($"  IntegerScaling: Supported={display.IsSupportedIntegerScaling} Enabled={display.RetroScalingSettings.Enable} Type={display.RetroScalingSettings.RetroScalingType}");
                sb.AppendLine($"  RetroScalingSettings: {display.RetroScalingSettings}");
                sb.AppendLine($"  RetroScalingCaps: {display.RetroScalingCaps}");

                // GPU Scaling
                sb.AppendLine($"  GPUScaling: Supported={display.IsSupportedGPUScaling} Enabled={display.ScalingSettings.Enable} Type={display.ScalingSettings.ScalingType}");
                sb.AppendLine($"  ScalingSettings: {display.ScalingSettings}");
                sb.AppendLine($"  ScalingCaps: {display.ScalingCaps}");

                // Image Sharpening
                sb.AppendLine($"  ImageSharpening: Supported={display.IsSupportedImageSharpening} Enabled={display.SharpnessSettings.Enable} FilterType={display.SharpnessSettings.FilterType} Intensity={display.SharpnessSettings.Intensity}");
                sb.AppendLine($"  SharpnessSettings: {display.SharpnessSettings}");
                sb.AppendLine($"  SharpnessCaps: {display.SharpnessCaps}");

                // Display Settings
                if (display.IsSupportedDisplaySettings)
                {
                    sb.AppendLine($"  DisplaySettings: {display.DisplaySettings}");
                }

                sb.AppendLine($"  PixelTransformation: Supported={display.IsSupportedPixelTransformation} Blocks={display.PixelTransformationSettings.Blocks?.Count ?? 0}");
                if (display.IsSupportedPixelTransformation && display.PixelTransformationSettings.Blocks != null)
                {
                    foreach (var block in display.PixelTransformationSettings.Blocks)
                        sb.AppendLine($"    PixelTransformationBlock: Id={block.BlockId} Type={block.BlockType}");
                }

                // Wire Format
                if (display.IsSupportedWireFormat)
                {
                    sb.AppendLine($"  WireFormat: {display.WireFormat}");
                }

                // Brightness
                sb.AppendLine($"  Brightness: {display.Brightness}");

                // Power Optimization
                sb.AppendLine($"  PowerOptimization: Supported={display.IsSupportedPowerOptimization} Enabled={display.IsEnabledPowerOptimization}");
                sb.AppendLine($"  PowerOptimizationSettings: {display.PowerOptimizationSettings}");
                sb.AppendLine($"  PowerOptimizationCaps: {display.PowerOptimizationCaps}");

                // LACE Config
                sb.AppendLine($"  LaceConfig: Enabled={display.IsEnabledLaceConfig} Config={display.LaceConfig}");

                // Software PSR
                sb.AppendLine($"  SoftwarePsr: Enabled={display.IsEnabledSoftwarePsrSettings} Settings={display.SoftwarePsrSettings}");

                // Dynamic Contrast Enhancement
                sb.AppendLine($"  DynamicContrastEnhancement: Supported={display.IsSupportedDynamicContrastEnhancement} Settings={display.DynamicContrastEnhancement}");

                // Intel Arc Sync
                sb.AppendLine($"  IntelArcSync: Supported={display.IsSupportedIntelArcSync} MonitorParams={display.IntelArcSyncMonitorParams} Profile={display.IntelArcSyncProfile}");

                // Genlock
                sb.AppendLine($"  GenlockArgs: {display.GenlockArgs}");

                // Adapter Display Encoder Properties
                sb.AppendLine($"  AdapterDisplayEncoderProperties: {display.AdapterDisplayEncoderProperties}");

                // Custom Modes
                sb.AppendLine($"  CustomModeArgs: {display.CustomModeArgs}");
                if (display.CustomModes != null && display.CustomModes.Count > 0)
                {
                    for (int i = 0; i < display.CustomModes.Count; i++)
                    {
                        sb.AppendLine($"    CustomMode[{i}]: {display.CustomModes[i]}");
                    }
                }

                sb.AppendLine();
            }

            sb.AppendLine();

            return sb.ToString();
        }

        public bool SetActiveConfig(INTEL_DISPLAY_CONFIG displayConfig, int delayInMs)
        {
            if (_initialised && _igclApiHelper != null)
            {
                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Managing Intel Combined Display configuration");

                var adapters = _igclApiHelper.EnumerateAdapters();
                if (adapters == null || adapters.Count == 0)
                {
                    SharedLogger.logger.Error($"IntelLibrary/SetActiveConfig: No Intel adapters found or error getting adapter count.");
                    return false;
                }
                List<DeviceAdapterPropertiesDto> adapterPropertiesList;
                try
                {
                    adapterPropertiesList = adapters.Select(adapter => adapter.GetProperties()).ToList();
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Error(ex, "IntelLibrary/SetActiveConfig: Could not identify the Intel adapters.");
                    return false;
                }
                if (adapterPropertiesList.GroupBy(properties => GetDisplayAdapterBaseId(properties) + GetBdfSuffix(properties)).Any(group => group.Count() > 1))
                {
                    SharedLogger.logger.Error("IntelLibrary/SetActiveConfig: Intel adapters have indistinguishable PCI bus addresses.");
                    return false;
                }

                int adapterNum = 0;
                foreach (var adapter in adapters)
                {
                    adapterNum++;

                    var adapterProperties = adapter.GetProperties();
                    string adapterDeviceID = GetAdapterId(adapterProperties, adapterPropertiesList);

                    if (!displayConfig.PhysicalAdapters.TryGetValue(adapterDeviceID, out INTEL_ADAPTER desiredAdapter))
                    {
                        string baseAdapterId = GetAdapterBaseId(adapterProperties);
                        if ((adapterDeviceID != baseAdapterId && displayConfig.PhysicalAdapters.ContainsKey(baseAdapterId)) ||
                            (adapterDeviceID == baseAdapterId && displayConfig.PhysicalAdapters.Keys.Any(key =>
                                key.StartsWith(baseAdapterId + "&BDF_", StringComparison.Ordinal))))
                        {
                            SharedLogger.logger.Error($"IntelLibrary/SetActiveConfig: Saved adapter {baseAdapterId} cannot be matched safely after an Intel adapter change.");
                            return false;
                        }
                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: No stored settings found for adapter {adapterDeviceID}, skipping");
                        continue;
                    }

                    CombinedDisplayArgsDto? currentCombinedDisplay;
                    try
                    {
                        currentCombinedDisplay = adapter.GetCombinedDisplay();
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfig: Exception getting Combined Display settings for adapter {adapterNum}.");
                        return false;
                    }


                    bool currentCombinedDisplayInUse = currentCombinedDisplay.HasValue && currentCombinedDisplay.Value.NumOutputs > 1;
                    bool desiredCombinedDisplayInUse = desiredAdapter.IsCombinedDisplay;

                    if (desiredCombinedDisplayInUse)
                    {
                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: New display layout requires a Combined Display on adapter {adapterNum}");

                        if (currentCombinedDisplay.HasValue && currentCombinedDisplay.Value.Equals(desiredAdapter.CombinedDisplay))
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Combined Display layout matches desired configuration, skipping");
                            continue;
                        }

                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Attempting to create the Intel Combined Display on adapter {adapterNum}");

                        if (currentCombinedDisplayInUse)
                        {
                            CombinedDisplayArgsDto disableCombinedDisplayArgs = currentCombinedDisplay.Value;
                            disableCombinedDisplayArgs.OpType = ctl_combined_display_optype_t.CTL_COMBINED_DISPLAY_OPTYPE_DISABLE;

                            try
                            {
                                if (!adapter.SetCombinedDisplay(disableCombinedDisplayArgs))
                                    throw new InvalidOperationException("The driver does not support disabling the combined display.");
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Disabled the current Intel Combined Display on adapter {adapterNum} before creating a new one");
                                Thread.Sleep(delayInMs); // Wait a moment to ensure the disable takes effect
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfig: Error disabling the current Intel Combined Display on adapter {adapterNum}");
                                return false;
                            }
                        }

                        CombinedDisplayArgsDto combinedDisplayArgs = desiredAdapter.CombinedDisplay;
                        combinedDisplayArgs.OpType = ctl_combined_display_optype_t.CTL_COMBINED_DISPLAY_OPTYPE_ENABLE;

                        if (combinedDisplayArgs.ChildInfos == null || combinedDisplayArgs.ChildInfos.Count == 0)
                        {
                            SharedLogger.logger.Error($"IntelLibrary/SetActiveConfig: The desired combined display on adapter {adapterNum} is missing ChildInfos.");
                            return false;
                        }

                        try
                        {
                            if (!adapter.SetCombinedDisplay(combinedDisplayArgs))
                                throw new InvalidOperationException("The driver does not support enabling the combined display.");
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Successfully created the Intel Combined Display on adapter {adapterNum}");
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfig: Error creating the Intel Combined Display on adapter {adapterNum}");
                            return false;
                        }

                        try
                        {
                            var updatedCombinedDisplay = adapter.GetCombinedDisplay();
                            if (updatedCombinedDisplay.HasValue &&
                                updatedCombinedDisplay.Value.NumOutputs == desiredAdapter.CombinedDisplay.NumOutputs &&
                                updatedCombinedDisplay.Value.CombinedDesktopWidth == desiredAdapter.CombinedDisplay.CombinedDesktopWidth &&
                                updatedCombinedDisplay.Value.CombinedDesktopHeight == desiredAdapter.CombinedDisplay.CombinedDesktopHeight)
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: This new Combined Display layout matches the desired configuration.");
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfig: This new Combined Display layout is different from the one originally saved. You may need to update this desktop profile.");
                                return false;
                            }
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfig: Exception verifying Combined Display settings for adapter {adapterNum}.");
                            return false;
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Combined Display in use but new display layout does NOT require a Combined Display on adapter {adapterNum}");

                        if (currentCombinedDisplayInUse)
                        {
                            CombinedDisplayArgsDto disableCombinedDisplayArgs = currentCombinedDisplay.Value;
                            disableCombinedDisplayArgs.OpType = ctl_combined_display_optype_t.CTL_COMBINED_DISPLAY_OPTYPE_DISABLE;

                            try
                            {
                                if (!adapter.SetCombinedDisplay(disableCombinedDisplayArgs))
                                    throw new InvalidOperationException("The driver does not support disabling the combined display.");
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Disabled the current Intel Combined Display on adapter {adapterNum} as it is not needed in the new display layout");
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfig: Error disabling the current Intel Combined Display on adapter {adapterNum}");
                                return false;
                            }
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfig: Combined Display layout is not currently in use and is NOT required, so leaving things as they are.");
                        }
                    }
                }
            }
            else
            {
                SharedLogger.logger.Error($"IntelLibrary/SetActiveConfig: ERROR - Tried to run SetActiveConfig but the Intel IGCL library isn't initialised!");
                throw new IntelLibraryException($"Tried to run SetActiveConfig but the Intel IGCL library isn't initialised!");
            }

            return true;

        }

        public bool SetActiveConfigOverride(INTEL_DISPLAY_CONFIG displayConfig, int delayInMs)
        {
            if (_initialised && _igclApiHelper != null)
            {
                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Applying display settings stored in the display configuration");
                var currentDisplayConfig = GetIntelDisplayConfig();
                new DriverSettingsComparison().Compare(ref displayConfig, ref currentDisplayConfig);

                var adapters = _igclApiHelper.EnumerateAdapters();
                if (adapters == null || adapters.Count == 0)
                {
                    SharedLogger.logger.Error($"IntelLibrary/SetActiveConfigOverride: No Intel adapters found or error getting adapter count.");
                    return false;
                }
                List<DeviceAdapterPropertiesDto> adapterPropertiesList;
                try
                {
                    adapterPropertiesList = adapters.Select(adapter => adapter.GetProperties()).ToList();
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Error(ex, "IntelLibrary/SetActiveConfigOverride: Could not identify the Intel adapters.");
                    return false;
                }
                if (adapterPropertiesList.GroupBy(properties => GetDisplayAdapterBaseId(properties) + GetBdfSuffix(properties)).Any(group => group.Count() > 1))
                {
                    SharedLogger.logger.Error("IntelLibrary/SetActiveConfigOverride: Intel adapters have indistinguishable PCI bus addresses.");
                    return false;
                }

                bool success = true;
                int adapterNum = 0;

                foreach (var adapter in adapters)
                {
                    adapterNum++;
                    DeviceAdapterPropertiesDto adapterProperties;

                    try
                    {
                        adapterProperties = adapter.GetProperties();
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Exception getting adapter properties for adapter {adapterNum}.");
                        success = false;
                        continue;
                    }

                    var displays = adapter.EnumerateDisplayOutputs();
                    if (displays == null || displays.Count == 0)
                    {
                        continue;
                    }

                    int displayNum = 0;
                    foreach (var display in displays)
                    {
                        displayNum++;
                        DisplayPropertiesDto displayProperties;

                        try
                        {
                            displayProperties = display.GetProperties();
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Exception getting display properties for display {display.Name} on adapter {adapterNum}.");
                            success = false;
                            continue;
                        }

                        string logDisplayId = $"{display.Name}|{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";

                        if (((uint)displayProperties.DisplayConfigFlags & (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE) != (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE)
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Skipping inactive display {logDisplayId} on adapter {adapterNum}");
                            continue;
                        }
                    
                        string displayDeviceId = GetDisplayId(adapterProperties, displayProperties, adapterPropertiesList);

                        if (!displayConfig.Displays.TryGetValue(displayDeviceId, out INTEL_DISPLAY_WITH_SETTINGS storedSettings))
                        {
                            string legacyDisplayId = $"{GetDisplayAdapterBaseId(adapterProperties)}-PORT_{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";
                            string displayPrefix = GetDisplayAdapterBaseId(adapterProperties) + "&BDF_";
                            string displayPort = $"-PORT_{displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId}";
                            if ((displayDeviceId != legacyDisplayId && displayConfig.Displays.ContainsKey(legacyDisplayId)) ||
                                (displayDeviceId == legacyDisplayId && displayConfig.Displays.Keys.Any(key =>
                                    key.StartsWith(displayPrefix, StringComparison.Ordinal) && key.EndsWith(displayPort, StringComparison.Ordinal))))
                            {
                                SharedLogger.logger.Error($"IntelLibrary/SetActiveConfigOverride: Saved display {legacyDisplayId} is ambiguous among identical Intel adapters.");
                                success = false;
                            }
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: No stored settings found for display {logDisplayId} (ID {displayDeviceId}), skipping");
                            continue;
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Found stored settings for display {logDisplayId} (ID {displayDeviceId})");
                        }

                        if (!currentDisplayConfig.Displays.TryGetValue(displayDeviceId, out INTEL_DISPLAY_WITH_SETTINGS currentSettings))
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: No current settings found for display {logDisplayId} (ID {displayDeviceId}), skipping");
                            continue;
                        }

                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Applying settings for display {logDisplayId}");

                        //------------------------------------
                        // SET INTEGER SCALING IF NEEDED
                        //------------------------------------
                        if (storedSettings.IsSupportedIntegerScaling)
                        {
                            try
                            {
                                if (currentSettings.IsSupportedIntegerScaling)
                                {
                                    var retroScalingSettings = currentSettings.RetroScalingSettings;
                                    if (retroScalingSettings.Enable != storedSettings.RetroScalingSettings.Enable ||
                                        retroScalingSettings.RetroScalingType != storedSettings.RetroScalingSettings.RetroScalingType)
                                    {
                                        retroScalingSettings.Get = false;
                                        retroScalingSettings.Enable = storedSettings.RetroScalingSettings.Enable;
                                        retroScalingSettings.RetroScalingType = storedSettings.RetroScalingSettings.RetroScalingType;
                                        if (!display.SetRetroScalingSettings(retroScalingSettings))
                                            throw new InvalidOperationException("The driver does not support setting integer scaling.");
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Integer Scaling to Enabled={storedSettings.RetroScalingSettings.Enable}, Type={storedSettings.RetroScalingSettings.RetroScalingType}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Integer Scaling already set to desired values, skipping");
                                    }
                                }
                                else
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved integer scaling is not supported for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Integer Scaling for display {logDisplayId}");
                                success = false;
                            }
                        }

                        //------------------------------------
                        // SET GPU SCALING IF NEEDED
                        //------------------------------------
                        if (storedSettings.IsSupportedGPUScaling)
                        {
                            try
                            {
                                if (currentSettings.IsSupportedGPUScaling)
                                {
                                    var scalingSettings = currentSettings.ScalingSettings;
                                    bool customScaling = INTEL_DISPLAY_WITH_SETTINGS.IsCustomScaling(storedSettings.ScalingSettings);
                                    if (scalingSettings.Enable != storedSettings.ScalingSettings.Enable ||
                                        scalingSettings.ScalingType != storedSettings.ScalingSettings.ScalingType ||
                                        (customScaling &&
                                         (scalingSettings.CustomScalingX != storedSettings.ScalingSettings.CustomScalingX ||
                                          scalingSettings.CustomScalingY != storedSettings.ScalingSettings.CustomScalingY)))
                                    {
                                        scalingSettings.Enable = storedSettings.ScalingSettings.Enable;
                                        scalingSettings.ScalingType = storedSettings.ScalingSettings.ScalingType;
                                        if (customScaling)
                                        {
                                            scalingSettings.CustomScalingX = storedSettings.ScalingSettings.CustomScalingX;
                                            scalingSettings.CustomScalingY = storedSettings.ScalingSettings.CustomScalingY;
                                        }
                                        if (!display.SetCurrentScaling(scalingSettings))
                                            throw new InvalidOperationException("The driver does not support setting GPU scaling.");
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set GPU Scaling to Enabled={storedSettings.ScalingSettings.Enable}, Type={storedSettings.ScalingSettings.ScalingType}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: GPU Scaling already set to desired values, skipping");
                                    }
                                }
                                else
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved GPU scaling is not supported for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying GPU Scaling for display {logDisplayId}");
                                success = false;
                            }
                        }

                        //------------------------------------
                        // SET IMAGE SHARPENING IF NEEDED
                        //------------------------------------
                        if (storedSettings.IsSupportedImageSharpening)
                        {
                            try
                            {
                                if (currentSettings.IsSupportedImageSharpening)
                                {
                                    var sharpnessSettings = currentSettings.SharpnessSettings;
                                    if (sharpnessSettings.Enable != storedSettings.SharpnessSettings.Enable ||
                                        sharpnessSettings.FilterType != storedSettings.SharpnessSettings.FilterType ||
                                        sharpnessSettings.Intensity != storedSettings.SharpnessSettings.Intensity)
                                    {
                                        sharpnessSettings.Enable = storedSettings.SharpnessSettings.Enable;
                                        sharpnessSettings.FilterType = storedSettings.SharpnessSettings.FilterType;
                                        sharpnessSettings.Intensity = storedSettings.SharpnessSettings.Intensity;
                                        if (!display.SetCurrentSharpness(sharpnessSettings))
                                            throw new InvalidOperationException("The driver does not support setting image sharpening.");
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Image Sharpening to Enabled={storedSettings.SharpnessSettings.Enable}, Intensity={storedSettings.SharpnessSettings.Intensity}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Image Sharpening already set to desired values, skipping");
                                    }
                                }
                                else
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved image sharpening is not supported for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Image Sharpening for display {logDisplayId}");
                                success = false;
                            }
                        }

                        //------------------------------------
                        // SET PER-DISPLAY PIXEL TRANSFORMATION IF NEEDED
                        //------------------------------------
                        if (storedSettings.IsSupportedPixelTransformation && storedSettings.PixelTransformationSettings.Blocks is { Count: > 0 })
                        {
                            try
                            {
                                var currentPixelTransformation = display.PixelTransformationGetConfig(PixtxPipeGetConfigDto.CreateCurrentRequest());
                                if (currentPixelTransformation.HasValue)
                                {
                                    if (!currentPixelTransformation.Value.Equals(storedSettings.PixelTransformationSettings))
                                    {
                                        var pixelTransformationGroups = GroupPixelTransformationBlocksForApply(storedSettings.PixelTransformationSettings.Blocks);
                                        var allGroupsApplied = true;
                                        foreach (var pixelTransformationGroup in pixelTransformationGroups)
                                        {
                                            var setPixelTransformation = new PixtxPipeSetConfigDto
                                            {
                                                OpertaionType = ctl_pixtx_config_opertaion_type_t.CTL_PIXTX_CONFIG_OPERTAION_TYPE_SET_CUSTOM,
                                                Blocks = pixelTransformationGroup
                                            };
                                            if (!display.PixelTransformationSetConfig(setPixelTransformation))
                                            {
                                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Pixel transformation is not supported for display {logDisplayId}, skipping");
                                                allGroupsApplied = false;
                                                break;
                                            }
                                            SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set {setPixelTransformation.Blocks.Count} pixel transformation block(s) for display {logDisplayId}");
                                        }
                                        success &= allGroupsApplied;
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Pixel transformation already set to desired values, skipping for display {logDisplayId}");
                                    }
                                }
                                else
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved pixel transformation is not available for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying pixel transformation for display {logDisplayId}");
                                success = false;
                            }
                        }

                        //------------------------------------
                        // SET DISPLAY SETTINGS IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentDisplaySettings = currentSettings.DisplaySettings;
                            if (storedSettings.IsSupportedDisplaySettings && storedSettings.DisplaySettings.ValidFlags != 0 &&
                                currentSettings.IsSupportedDisplaySettings)
                            {
                                if (!INTEL_DISPLAY_WITH_SETTINGS.AreDisplaySettingsEqual(currentDisplaySettings, storedSettings.DisplaySettings))
                                {
                                    var desiredDisplaySettings = storedSettings.DisplaySettings;
                                    desiredDisplaySettings.Set = true;
                                    if (!display.SetDisplaySettings(desiredDisplaySettings))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: DisplaySettings could not be applied for display {logDisplayId}.");
                                        success = false;
                                    }
                                    else
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set DisplaySettings for display {logDisplayId}");
                                }
                                else
                                {
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: DisplaySettings already set to desired values, skipping");
                                }
                            }
                            else
                            {
                                if (storedSettings.IsSupportedDisplaySettings && storedSettings.DisplaySettings.ValidFlags != 0 &&
                                    !currentSettings.IsSupportedDisplaySettings)
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved DisplaySettings are unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                                else
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: No valid DisplaySettings were captured for display {logDisplayId}.");
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying DisplaySettings for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying DisplaySettings for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET WIRE FORMAT IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentWireFormat = currentSettings.WireFormat;
                            if (storedSettings.IsSupportedWireFormat && currentSettings.IsSupportedWireFormat)
                            {
                                if (!currentWireFormat.WireFormat.Equals(storedSettings.WireFormat.WireFormat))
                                {
                                    var desiredWireFormat = storedSettings.WireFormat;
                                    desiredWireFormat.Operation = ctl_wire_format_operation_type_t.CTL_WIRE_FORMAT_OPERATION_TYPE_SET;
                                    if (!display.SetWireFormat(desiredWireFormat))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: WireFormat could not be applied for display {logDisplayId}.");
                                        success = false;
                                    }
                                    else
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set WireFormat for display {logDisplayId}");
                                }
                                else
                                {
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: WireFormat already set to desired values, skipping");
                                }
                            }
                            else
                            {
                                if (storedSettings.IsSupportedWireFormat && !currentSettings.IsSupportedWireFormat)
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved WireFormat is unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                                else
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: No WireFormat was captured for display {logDisplayId}.");
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying WireFormat for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying WireFormat for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET BRIGHTNESS IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentBrightness = currentSettings.Brightness;
                            if (storedSettings.Brightness.Size != 0 && currentBrightness.Size == 0)
                            {
                                SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved brightness is unavailable for display {logDisplayId}.");
                                success = false;
                            }
                            if (storedSettings.Brightness.Size != 0 && currentBrightness.Size != 0 &&
                                currentBrightness.TargetBrightness != storedSettings.Brightness.TargetBrightness)
                            {
                                var brightnessToSet = new BrightnessSetDto
                                {
                                    TargetBrightness = storedSettings.Brightness.TargetBrightness,
                                    SmoothTransitionTimeInMs = 0
                                };
                                if (!display.SetBrightnessSetting(brightnessToSet))
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Brightness could not be applied for display {logDisplayId}.");
                                    success = false;
                                }
                                else
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Brightness to {storedSettings.Brightness.TargetBrightness} for display {logDisplayId}");
                            }
                            else if (storedSettings.Brightness.Size != 0 && currentBrightness.Size != 0)
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Brightness already set to desired values, skipping");
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Brightness for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Brightness for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET POWER OPTIMIZATION IF NEEDED
                        //------------------------------------
                        try
                        {
                            if (storedSettings.IsSupportedPowerOptimization && currentSettings.IsSupportedPowerOptimization)
                            {
                                var storedPowerSettings = storedSettings.PowerOptimizationSettingsByFeature ?? new List<PowerOptimizationSettingsDto>();
                                if (storedPowerSettings.Count == 0 && storedSettings.PowerOptimizationSettings.PowerOptimizationFeature != 0)
                                    storedPowerSettings = new List<PowerOptimizationSettingsDto> { storedSettings.PowerOptimizationSettings };
                                foreach (var desired in storedPowerSettings)
                                {
                                    var matches = (currentSettings.PowerOptimizationSettingsByFeature ?? new List<PowerOptimizationSettingsDto>())
                                        .Where(current => current.PowerOptimizationFeature == desired.PowerOptimizationFeature &&
                                            current.PowerOptimizationPlan == desired.PowerOptimizationPlan &&
                                            current.PowerSource == desired.PowerSource)
                                        .ToList();
                                    if (matches.Count != 1)
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Could not find current power feature {desired.PowerOptimizationFeature}, plan {desired.PowerOptimizationPlan}, source {desired.PowerSource} for display {logDisplayId}.");
                                        success = false;
                                        continue;
                                    }
                                    if (INTEL_DISPLAY_WITH_SETTINGS.GetComparablePowerSettings(matches[0])
                                        .Equals(INTEL_DISPLAY_WITH_SETTINGS.GetComparablePowerSettings(desired)))
                                        continue;
                                    uint dpstFeatures = desired.FeatureSpecificData.DpstInfo.EnabledFeatures;
                                    uint dpstBacklightAndEpsm = (uint)ctl_power_optimization_dpst_flag_t.CTL_POWER_OPTIMIZATION_DPST_FLAG_BKLT |
                                        (uint)ctl_power_optimization_dpst_flag_t.CTL_POWER_OPTIMIZATION_DPST_FLAG_EPSM;
                                    // Intel's power sample explicitly uses BKLT and EPSM together.
                                    if (desired.UsesDpst && dpstFeatures != 0 && (dpstFeatures & (dpstFeatures - 1)) != 0 &&
                                        !(desired.Enable && dpstFeatures == dpstBacklightAndEpsm))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Cannot safely apply multiple DPST features in one request for display {logDisplayId}.");
                                        success = false;
                                        continue;
                                    }
                                    if (!SetPowerOptimizationSetting(display, desired, matches[0], logDisplayId))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Could not apply power feature {desired.PowerOptimizationFeature}, plan {desired.PowerOptimizationPlan}, source {desired.PowerSource} for display {logDisplayId}.");
                                        success = false;
                                    }
                                }
                            }
                            else
                            {
                                if (storedSettings.IsSupportedPowerOptimization && !currentSettings.IsSupportedPowerOptimization &&
                                    ((storedSettings.PowerOptimizationSettingsByFeature?.Count ?? 0) > 0 ||
                                     storedSettings.PowerOptimizationSettings.PowerOptimizationFeature != 0))
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved power optimization settings are unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying PowerOptimization settings for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying PowerOptimization settings for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET LACE CONFIG IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentLaceConfig = currentSettings.LaceConfig;
                            if (storedSettings.LaceConfig.Size != 0 && currentLaceConfig.Size == 0)
                            {
                                SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved LACE settings are unavailable for display {logDisplayId}.");
                                success = false;
                            }
                            if (storedSettings.LaceConfig.Size != 0 && currentLaceConfig.Size != 0 &&
                                !INTEL_DISPLAY_WITH_SETTINGS.AreLaceConfigsEqual(currentLaceConfig, storedSettings.LaceConfig))
                            {
                                var laceToApply = storedSettings.LaceConfig;
                                // The saved value comes from a read, where 0 means "restore driver defaults" on a write.
                                laceToApply.OpTypeSet = ctl_set_operation_t.CTL_SET_OPERATION_CUSTOM;
                                if (INTEL_DISPLAY_WITH_SETTINGS.IsLaceTableMissing(laceToApply))
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: The saved LACE brightness table is missing for display {logDisplayId}. Please refresh the profile.");
                                    success = false;
                                }
                                else if (!display.SetLACEConfig(laceToApply))
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: LACE could not be applied for display {logDisplayId}.");
                                    success = false;
                                }
                                else
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set LACE config for display {logDisplayId}");
                            }
                            else if (storedSettings.LaceConfig.Size != 0 && currentLaceConfig.Size != 0)
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: LACE config already set to desired values, skipping");
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying LACE config for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying LACE config for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET SOFTWARE PSR IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentPsrSettings = currentSettings.SoftwarePsrSettings;
                            if (storedSettings.SoftwarePsrSettings.Supported && currentPsrSettings.Supported)
                            {
                                if (!currentPsrSettings.Equals(storedSettings.SoftwarePsrSettings))
                                {
                                    var desiredPsrSettings = storedSettings.SoftwarePsrSettings;
                                    desiredPsrSettings.Set = true;
                                    var psrResult = display.SoftwarePSR(desiredPsrSettings);
                                    if (!psrResult.HasValue)
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Software PSR could not be applied for display {logDisplayId}.");
                                        success = false;
                                    }
                                    else
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Software PSR settings for display {logDisplayId}");
                                }
                                else
                                {
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Software PSR settings already set to desired values, skipping");
                                }
                            }
                            else
                            {
                                if (storedSettings.SoftwarePsrSettings.Supported && !currentPsrSettings.Supported)
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved software PSR is unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Software PSR settings for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Software PSR settings for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET DYNAMIC CONTRAST ENHANCEMENT IF NEEDED
                        //------------------------------------
                        try
                        {
                            var currentDceArgs = currentSettings.DynamicContrastEnhancement;
                            if (storedSettings.IsSupportedDynamicContrastEnhancement && currentSettings.IsSupportedDynamicContrastEnhancement)
                            {
                                bool dceDifferent =
                                    currentDceArgs.Enable != storedSettings.DynamicContrastEnhancement.Enable ||
                                    currentDceArgs.TargetBrightnessPercent != storedSettings.DynamicContrastEnhancement.TargetBrightnessPercent ||
                                    !currentDceArgs.PhaseinSpeedMultiplier.Equals(storedSettings.DynamicContrastEnhancement.PhaseinSpeedMultiplier);

                                if (dceDifferent)
                                {
                                    var desiredDceArgs = storedSettings.DynamicContrastEnhancement;
                                    desiredDceArgs.Set = true;
                                    if (!display.SetDynamicContrastEnhancement(desiredDceArgs, Array.Empty<uint>()))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Dynamic Contrast Enhancement could not be applied for display {logDisplayId}.");
                                        success = false;
                                    }
                                    else
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Dynamic Contrast Enhancement for display {logDisplayId}");
                                }
                                else
                                {
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Dynamic Contrast Enhancement already set to desired values, skipping");
                                }
                            }
                            else
                            {
                                if (storedSettings.IsSupportedDynamicContrastEnhancement && !currentSettings.IsSupportedDynamicContrastEnhancement)
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved Dynamic Contrast Enhancement is unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Dynamic Contrast Enhancement for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Dynamic Contrast Enhancement for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET INTEL ARC SYNC PROFILE IF NEEDED
                        //------------------------------------
                        try
                        {
                            if (storedSettings.IsSupportedIntelArcSync && currentSettings.IsSupportedIntelArcSync)
                            {
                                var currentArcSyncProfile = currentSettings.IntelArcSyncProfile;
                                if (!currentArcSyncProfile.Equals(storedSettings.IntelArcSyncProfile))
                                {
                                    if (!display.SetIntelArcSyncProfile(storedSettings.IntelArcSyncProfile))
                                        throw new InvalidOperationException("The driver does not support setting the Intel Arc Sync profile.");
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set Intel Arc Sync profile for display {logDisplayId}");
                                }
                                else
                                {
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Intel Arc Sync profile already set to desired values, skipping");
                                }
                            }
                            else
                            {
                                if (storedSettings.IsSupportedIntelArcSync && !currentSettings.IsSupportedIntelArcSync)
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved Intel Arc Sync is unavailable for display {logDisplayId}.");
                                    success = false;
                                }
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Intel Arc Sync profile for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Intel Arc Sync profile for display {logDisplayId}");
                            success = false;
                        }

                        //------------------------------------
                        // SET CUSTOM MODES IF NEEDED
                        //------------------------------------
                        try
                        {
                            var storedModes = storedSettings.CustomModes;
                            if ((storedSettings.CustomModesCaptured || (storedModes != null && storedModes.Count > 0)) &&
                                currentSettings.CustomModesCaptured)
                            {
                                var (missingModes, extraModes) = GetCustomModeChanges(
                                    storedModes ?? new List<CustomSourceModeDto>(),
                                    currentSettings.CustomModes ?? new List<CustomSourceModeDto>(),
                                    storedSettings.CustomModesCaptured);

                                var desiredCustomModeArgs = storedSettings.CustomModeArgs;
                                desiredCustomModeArgs.CustomModeOpType = ctl_custom_mode_operation_types_t.CTL_CUSTOM_MODE_OPERATION_TYPES_ADD_CUSTOM_SOURCE_MODE;
                                foreach (var mode in missingModes)
                                {
                                    desiredCustomModeArgs.NumOfModes = 1;
                                    if (!display.SetCustomModes(desiredCustomModeArgs, new[] { mode }))
                                        throw new InvalidOperationException("The driver does not support adding a custom mode.");
                                }
                                if (extraModes.Count > 0)
                                {
                                    desiredCustomModeArgs.CustomModeOpType = ctl_custom_mode_operation_types_t.CTL_CUSTOM_MODE_OPERATION_TYPES_REMOVE_CUSTOM_SOURCE_MODES;
                                    desiredCustomModeArgs.NumOfModes = (uint)extraModes.Count;
                                    if (!display.SetCustomModes(desiredCustomModeArgs, extraModes))
                                        throw new InvalidOperationException("The driver does not support removing custom modes.");
                                }
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Custom modes are unavailable or were not captured for display {logDisplayId}, skipping.");
                                if ((storedSettings.CustomModesCaptured || (storedModes?.Count ?? 0) > 0) && !currentSettings.CustomModesCaptured)
                                    success = false;
                            }
                        }
                        catch (IGCLException ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Custom Modes for display {logDisplayId}");
                            success = false;
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying Custom Modes for display {logDisplayId}");
                            success = false;
                        }

                        if (delayInMs > 0)
                        {
                            Thread.Sleep(delayInMs);
                        }
                    }

                    // Compute the adapter device ID to look up stored adapter settings
                    string adapterDeviceId = GetAdapterId(adapterProperties, adapterPropertiesList);
                    bool hasStoredAdapter = displayConfig.PhysicalAdapters.TryGetValue(adapterDeviceId, out INTEL_ADAPTER storedAdapter);

                    //------------------------------------
                    // APPLY PER-ADAPTER 3D SETTINGS IF NEEDED
                    //------------------------------------
                    if (hasStoredAdapter && storedAdapter.IsSupportedThreeDSettings &&
                        storedAdapter.ThreeDSettings != null && storedAdapter.ThreeDSettings.Count > 0)
                    {
                        try
                        {
                            var threeDHelper = _igclApiHelper.Get3DHelper(adapter);
                            var supportedFeatures = threeDHelper.GetSupported3DFeatureDetails();
                            if (supportedFeatures == null)
                                throw new InvalidOperationException("The driver did not return 3D feature details.");
                            foreach (var stored3DFeature in storedAdapter.ThreeDSettings)
                            {
                                try
                                {
                                    if (!supportedFeatures.Any(feature => feature.FeatureType == stored3DFeature.FeatureType &&
                                        feature.ValueType == stored3DFeature.ValueType))
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Skipping 3D feature {stored3DFeature.FeatureType} on adapter {adapterNum} because its saved value type is not supported.");
                                        if (displayConfig.SettingsCaptureVersion != 0)
                                            success = false;
                                        continue;
                                    }
                                    var currentRequest = IGCL3DHelper.Create3DFeatureGetRequest(stored3DFeature.FeatureType, stored3DFeature.ValueType);
                                    if (stored3DFeature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_CUSTOM && stored3DFeature.CustomValue != null)
                                        currentRequest.CustomValue = new List<byte>(new byte[stored3DFeature.CustomValue.Count]);
                                    var currentFeature = threeDHelper.Get3DFeature(currentRequest);
                                    if (!currentFeature.HasValue)
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Could not read saved 3D feature {stored3DFeature.FeatureType} for adapter {adapterNum}.");
                                        success = false;
                                        continue;
                                    }
                                    if (!currentFeature.Value.Equals(stored3DFeature))
                                    {
                                        var setRequest = stored3DFeature;
                                        setRequest.Set = true;
                                        if (!threeDHelper.Set3DFeature(setRequest))
                                            throw new InvalidOperationException($"The driver does not support setting 3D feature {stored3DFeature.FeatureType}.");
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set 3D feature {stored3DFeature.FeatureType} for adapter {adapterNum}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: 3D feature {stored3DFeature.FeatureType} already at desired value for adapter {adapterNum}, skipping");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying 3D feature {stored3DFeature.FeatureType} for adapter {adapterNum}");
                                    success = false;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Warn(ex, $"IntelLibrary/SetActiveConfigOverride: Exception applying 3D settings for adapter {adapterNum}, skipping.");
                            success = false;
                        }
                    }

                    //------------------------------------
                    // APPLY PER-ADAPTER VIDEO PROCESSING (MEDIA) SETTINGS IF NEEDED
                    //------------------------------------
                    if (hasStoredAdapter && storedAdapter.IsSupportedVideoProcessing &&
                        storedAdapter.VideoProcessingSettings != null && storedAdapter.VideoProcessingSettings.Count > 0)
                    {
                        try
                        {
                            var mediaHelper = _igclApiHelper.GetMediaHelper(adapter);
                            foreach (var storedMediaFeature in storedAdapter.VideoProcessingSettings)
                            {
                                try
                                {
                                    var currentRequest = IGCLMediaHelper.CreateVideoProcessingFeatureGetRequest(storedMediaFeature.FeatureType, storedMediaFeature.ValueType);
                                    var currentFeature = mediaHelper.GetVideoProcessingFeature(currentRequest);
                                    if (!currentFeature.HasValue)
                                    {
                                        SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Could not read saved video processing feature {storedMediaFeature.FeatureType} for adapter {adapterNum}.");
                                        success = false;
                                        continue;
                                    }
                                    if (!currentFeature.Value.Equals(storedMediaFeature))
                                    {
                                        var setRequest = storedMediaFeature;
                                        setRequest.Set = true;
                                        if (!mediaHelper.SetVideoProcessingFeature(setRequest))
                                            throw new InvalidOperationException($"The driver does not support setting video processing feature {storedMediaFeature.FeatureType}.");
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set video processing feature {storedMediaFeature.FeatureType} for adapter {adapterNum}");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Video processing feature {storedMediaFeature.FeatureType} already at desired value for adapter {adapterNum}, skipping");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying video processing feature {storedMediaFeature.FeatureType} for adapter {adapterNum}");
                                    success = false;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Warn(ex, $"IntelLibrary/SetActiveConfigOverride: Exception applying video processing settings for adapter {adapterNum}, skipping.");
                            success = false;
                        }
                    }

                    if (hasStoredAdapter && storedAdapter.IsSupportedStandardColorCorrection)
                    {
                        try
                        {
                            var mediaHelper = _igclApiHelper.GetMediaHelper(adapter);
                            var currentStandardColorCorrection = mediaHelper.GetStandardColorCorrection();
                            if (!currentStandardColorCorrection.HasValue)
                            {
                                SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Saved standard colour correction is unavailable for adapter {adapterNum}.");
                                success = false;
                            }
                            else if (!currentStandardColorCorrection.Value.Equals(storedAdapter.StandardColorCorrection))
                            {
                                if (mediaHelper.SetStandardColorCorrection(storedAdapter.StandardColorCorrection))
                                    SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Successfully set standard colour correction for adapter {adapterNum}");
                                else
                                {
                                    SharedLogger.logger.Warn($"IntelLibrary/SetActiveConfigOverride: Standard colour correction could not be applied for adapter {adapterNum}.");
                                    success = false;
                                }
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"IntelLibrary/SetActiveConfigOverride: Standard colour correction already has the desired values for adapter {adapterNum}, skipping");
                            }
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error(ex, $"IntelLibrary/SetActiveConfigOverride: Error applying standard colour correction for adapter {adapterNum}");
                            success = false;
                        }
                    }
                }

                return success;
            }
            else
            {
                SharedLogger.logger.Error($"IntelLibrary/SetActiveConfigOverride: ERROR - Tried to run SetActiveConfigOverride but the Intel IGCL library isn't initialised!");
                throw new IntelLibraryException($"Tried to run SetActiveConfigOverride but the Intel IGCL library isn't initialised!");
            }
        }

        public bool IsActiveConfig(INTEL_DISPLAY_CONFIG displayConfig)
        {
            SharedLogger.logger.Trace($"IntelLibrary/IsActiveConfig: Checking whether the display configuration is already being used.");
            if (!_activeDisplayConfig.HasValue)
                return false;
            var live = _activeDisplayConfig.Value;
            new DriverSettingsComparison().Compare(ref displayConfig, ref live);
            if (displayConfig.Equals(live))
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsActiveConfig: The display configuration is already being used");
                return true;
            }
            else
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsActiveConfig: The display configuration is NOT currently in use");
                return false;
            }
        }

        public bool IsValidConfig(INTEL_DISPLAY_CONFIG displayConfig)
        {
            SharedLogger.logger.Trace($"IntelLibrary/IsValidConfig: Testing whether the display configuration is valid");

            if (!_initialised || !displayConfig.IsInUse)
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsValidConfig: The Intel display configuration is not in use, so it has no bearing in terms of whether it can be applied now. Returning true.");
                return true;
            }
            else
            {
                return true;
            }
        }

        public bool IsPossibleConfig(INTEL_DISPLAY_CONFIG displayConfig)
        {
            SharedLogger.logger.Trace($"IntelLibrary/IsPossibleConfig: Testing whether the Intel display configuration is possible to be used now");

            if (!_initialised || !displayConfig.IsInUse)
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsPossibleConfig: The Intel display configuration is not in use, so it has no bearing in terms of whether it can be applied now. Returning true.");
                return true;
            }

            // If both display identifiers are 0 then no displays were connected via Intel and we should just return true.
            if (displayConfig.DisplayIdentifiers.Count == 0 && _allConnectedDisplayIdentifiers.Count == 0)
            {
                return true;
            }
            // but if only allconnected count is 0 then we have a problem
            else if (_allConnectedDisplayIdentifiers.Count == 0)
            {
                return false;
            }

            // IGCL does not support identifying the displays that are part of a combined display. We have no way of knowing this,
            // so we will just assume that if any of the display identifiers in the config are part of a combined display,
            // then they are available now. This is not ideal, but there is no other way to do this with IGCL.
            // TODO: Find a way to use the Windows IDs to identify combined displays in IGCL.
            if (displayConfig.CombinedDisplayIsInUse || _activeDisplayConfig.Value.CombinedDisplayIsInUse)
            {
                return true;
            }

            // Check that we have all the displayConfig DisplayIdentifiers we need available now            
            if (displayConfig.DisplayIdentifiers.All(value => _allConnectedDisplayIdentifiers.Contains(value)))
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsPossibleConfig: Success! The Intel display configuration is possible to be used now");
                return true;
            }
            else
            {
                SharedLogger.logger.Trace($"IntelLibrary/IsPossibleConfig: Uh oh! The Intel display configuration cannot be used now");
                return false;
            }
        }

        public List<string> GetCombinedDisplayTopologyHiddenIdentifiers(INTEL_DISPLAY_CONFIG displayConfig, IEnumerable<string> candidateIdentifiers)
        {
            List<string> topologyHiddenIdentifiers = new List<string>();

            if (!_initialised || !displayConfig.IsInUse || candidateIdentifiers == null)
                return topologyHiddenIdentifiers;

            INTEL_DISPLAY_CONFIG activeDisplayConfig = ActiveDisplayConfig;
            if (!displayConfig.CombinedDisplayIsInUse && !activeDisplayConfig.CombinedDisplayIsInUse)
                return topologyHiddenIdentifiers;

            HashSet<uint> requiredPhysicalEncoderIds = new HashSet<uint>();
            foreach (string displayIdentifier in displayConfig.DisplayIdentifiers ?? new List<string>())
            {
                if (TryGetWindowsDisplayEncoderId(displayIdentifier, out uint displayEncoderId))
                    requiredPhysicalEncoderIds.Add(displayEncoderId);
            }

            HashSet<uint> topologyHiddenEncoderIds = new HashSet<uint>();
            HashSet<uint> connectedEncoderIds = new HashSet<uint>(_allConnectedDisplayIdentifiers
                .Select(identifier => TryGetWindowsDisplayEncoderId(identifier, out uint displayEncoderId) ? displayEncoderId : 0)
                .Where(displayEncoderId => displayEncoderId != 0));

            if (!AddCombinedDisplayEncoderIds(displayConfig, requiredPhysicalEncoderIds, topologyHiddenEncoderIds, true))
                return topologyHiddenIdentifiers;

            if (!AddCombinedDisplayEncoderIds(activeDisplayConfig, requiredPhysicalEncoderIds, topologyHiddenEncoderIds, false, connectedEncoderIds))
                return topologyHiddenIdentifiers;

            if (requiredPhysicalEncoderIds.Count == 0)
            {
                SharedLogger.logger.Warn("IntelLibrary/GetCombinedDisplayTopologyHiddenIdentifiers: No physical Intel display outputs were available to validate the combined display topology.");
                return topologyHiddenIdentifiers;
            }

            if (!requiredPhysicalEncoderIds.All(connectedEncoderIds.Contains))
            {
                SharedLogger.logger.Trace("IntelLibrary/GetCombinedDisplayTopologyHiddenIdentifiers: A required physical Intel display output is unavailable, so retaining the missing-display warning.");
                return topologyHiddenIdentifiers;
            }

            foreach (string candidateIdentifier in candidateIdentifiers.Where(identifier => !String.IsNullOrWhiteSpace(identifier)))
            {
                if (!TryGetWindowsDisplayEncoderId(candidateIdentifier, out uint displayEncoderId))
                    continue;

                bool isWindowsLogicalMonitor = candidateIdentifier.StartsWith("WINAPI|", StringComparison.OrdinalIgnoreCase);
                bool isTopologyHiddenIntelOutput = candidateIdentifier.StartsWith("IntelIGCL#", StringComparison.OrdinalIgnoreCase) && topologyHiddenEncoderIds.Contains(displayEncoderId);

                if ((isWindowsLogicalMonitor && topologyHiddenEncoderIds.Contains(displayEncoderId)) || isTopologyHiddenIntelOutput)
                    topologyHiddenIdentifiers.Add(candidateIdentifier);
            }

            if (topologyHiddenIdentifiers.Count > 0)
                SharedLogger.logger.Trace($"IntelLibrary/GetCombinedDisplayTopologyHiddenIdentifiers: Ignoring {topologyHiddenIdentifiers.Count} expected logical-monitor identifier(s) hidden by the Intel Combined Display topology.");

            return topologyHiddenIdentifiers;
        }

        private static bool AddCombinedDisplayEncoderIds(INTEL_DISPLAY_CONFIG displayConfig, HashSet<uint> requiredPhysicalEncoderIds, HashSet<uint> topologyHiddenEncoderIds, bool updateRequiredPhysicalEncoderIds, HashSet<uint> activeCombinedChildEncoderIds = null)
        {
            if (!displayConfig.CombinedDisplayIsInUse)
                return true;

            List<INTEL_ADAPTER> combinedDisplayAdapters = displayConfig.PhysicalAdapters?.Values
                .Where(adapter => adapter.IsCombinedDisplay)
                .ToList() ?? new List<INTEL_ADAPTER>();

            if (combinedDisplayAdapters.Count == 0)
            {
                SharedLogger.logger.Warn("IntelLibrary/AddCombinedDisplayEncoderIds: The Intel combined display configuration did not contain a combined display adapter.");
                return false;
            }

            foreach (INTEL_ADAPTER adapter in combinedDisplayAdapters)
            {
                if (adapter.CombinedDisplay.ChildInfos == null || adapter.CombinedDisplay.ChildInfos.Count == 0)
                {
                    SharedLogger.logger.Warn($"IntelLibrary/AddCombinedDisplayEncoderIds: The Intel combined display on adapter {adapter.Name} did not contain component display outputs.");
                    return false;
                }

                uint combinedDisplayEncoderId = adapter.CombinedDisplay.CombinedDisplayOutputWindowsDisplayEncoderId;
                topologyHiddenEncoderIds.Add(combinedDisplayEncoderId);
                if (updateRequiredPhysicalEncoderIds)
                    requiredPhysicalEncoderIds.Remove(combinedDisplayEncoderId);

                foreach (CombinedDisplayChildInfoDto childInfo in adapter.CombinedDisplay.ChildInfos)
                {
                    uint childDisplayEncoderId = childInfo.DisplayOutputWindowsDisplayEncoderId;
                    topologyHiddenEncoderIds.Add(childDisplayEncoderId);
                    activeCombinedChildEncoderIds?.Add(childDisplayEncoderId);
                    if (updateRequiredPhysicalEncoderIds)
                        requiredPhysicalEncoderIds.Add(childDisplayEncoderId);
                }
            }

            return true;
        }

        private static bool TryGetWindowsDisplayEncoderId(string displayIdentifier, out uint displayEncoderId)
        {
            displayEncoderId = 0;
            if (String.IsNullOrWhiteSpace(displayIdentifier))
                return false;

            if (displayIdentifier.StartsWith("WINAPI|", StringComparison.OrdinalIgnoreCase))
            {
                string[] windowsIdentifierParts = displayIdentifier.Split('|');
                return windowsIdentifierParts.Length > 3 && UInt32.TryParse(windowsIdentifierParts[3], out displayEncoderId);
            }

            if (displayIdentifier.StartsWith("IntelIGCL#", StringComparison.OrdinalIgnoreCase))
            {
                int finalSeparatorIndex = displayIdentifier.LastIndexOf('#');
                return finalSeparatorIndex >= 0 && UInt32.TryParse(displayIdentifier.Substring(finalSeparatorIndex + 1), out displayEncoderId);
            }

            return false;
        }

        public List<string> GetCurrentDisplayIdentifiers(out bool failure)
        {
            SharedLogger.logger.Trace($"IntelLibrary/GetCurrentDisplayIdentifiers: Getting the current display identifiers for the displays in use now");

            List<string> displayIdentifiers = new List<string>();
            failure = false;

            if (_initialised && _igclApiHelper != null)
            {
                
                // Enumerate the Intel GPUs adapters in the sytem
                var adapters = _igclApiHelper.EnumerateAdapters();
                int adapterTotalCount = adapters.Count;
                int adapterNum = 0;

                SharedLogger.logger.Trace($"IntelLibrary/GetCurrentDisplayIdentifiers: Found {adapterTotalCount} Intel GPU adapter(s)");


                // Go through each adapter
                foreach (var adapter in adapters)
                {
                    var displays = adapter.EnumerateDisplayOutputs();
                    int displayTotalCount = displays.Count;
                    int displayNum = 0;

                    var adapterDeviceProperties = adapter.GetDeviceProperties();

                    foreach (var display in displays)
                    {
                        displayNum++;
                        var displayProperties = display.GetProperties();

                        // Skip inactive displays (inactive displays are not part of the current desktop so are not in use now)
                        if (((uint)displayProperties.DisplayConfigFlags & (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE) != (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE)
                        {
                            SharedLogger.logger.Trace($"IntelLibrary/GetCurrentDisplayIdentifiers: Skipping inactive display Index {displayNum} on Adapter {adapterNum}");
                            continue;
                        }

                        var manufacturerCode = "";
                        var productCode = "";
                        try {
                            var edidBytes = display.GetPanelEdidData();
                            var edid = new EDID(edidBytes);
                            manufacturerCode = edid.ManufacturerCode.ToString();
                            productCode = edid.ProductCode.ToString();
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error($"IntelLibrary/GetAllConnectedDisplayIdentifiers: ERROR - Failed to get EDID for display Index {displayNum} on Adapter {adapterNum}: {ex.Message}");
                        }
                        List<string> displayInfo = new List<string>
                        {
                            "IntelIGCL",
                            adapter.Name,
                            adapterDeviceProperties.PciDeviceId.ToString("G"),
                            adapterDeviceProperties.PciSubsysId.ToString("G"),
                            displayProperties.Type.ToString(),
                            displayProperties.AttachedDisplayMuxType.ToString(),
                            displayProperties.ProtocolConverterOutput.ToString(),
                            displayProperties.ProtocolConverterType.ToString(),
                            manufacturerCode,
                            productCode,
                            displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId.ToString("G")                          
                        };
                        
                        string displayIdentifier = String.Join("#", displayInfo);
                        if (!displayIdentifiers.Contains(displayIdentifier))
                        {
                            displayIdentifiers.Add(displayIdentifier);
                            SharedLogger.logger.Debug($"IntelLibrary/GetCurrentDisplayIdentifiers: DisplayIdentifier detected: {displayIdentifier}");
                        }
                    }
                }
            }
            else
            {
                SharedLogger.logger.Error($"IntelLibrary/GetCurrentDisplayIdentifiers: ERROR - Tried to get Displays but the Intel IGCL library isn't initialised!");
                throw new IntelLibraryException($"Tried to get Displays but the Intel IGCL library isn't initialised!");
            }

            // Sort the display identifiers
            displayIdentifiers.Sort();

            return displayIdentifiers;
        }

        public List<string> GetAllConnectedDisplayIdentifiers(out bool failure)
        {
            SharedLogger.logger.Trace($"IntelLibrary/GetAllConnectedDisplayIdentifiers: Getting all the display identifiers that can possibly be used");

            List<string> displayIdentifiers = new List<string>();
            failure = false;

            if (_initialised && _igclApiHelper != null)
            {
                
                // Enumerate the Intel GPUs adapters in the sytem
                var adapters = _igclApiHelper.EnumerateAdapters();
                int adapterTotalCount = adapters.Count;
                int adapterNum = 0;

                SharedLogger.logger.Trace($"IntelLibrary/GetAllConnectedDisplayIdentifiers: Found {adapterTotalCount} Intel GPU adapter(s)");


                // Go through each adapter
                foreach (var adapter in adapters)
                {
                    var displays = adapter.EnumerateDisplayOutputs();
                    int displayTotalCount = displays.Count;
                    int displayNum = 0;

                    var adapterDeviceProperties = adapter.GetDeviceProperties();

                    foreach (var display in displays)
                    {
                        displayNum++;
                        var displayProperties = display.GetProperties();

                        // Skip displays unless they are attached and windows knows about them (these displays could be attached to the desktop if we wanted to use them)
                        if (((uint)displayProperties.DisplayConfigFlags & (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ATTACHED) != (uint)ctl_display_config_flag_t.CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ATTACHED)

                        {
                            SharedLogger.logger.Trace($"IntelLibrary/GetCurrentDisplayIdentifiers: Skipping inactive display Index {displayNum} on Adapter {adapterNum}");
                            continue;
                        }                        

                        var manufacturerCode = "";
                        var productCode = "";

                        try {
                            var edidBytes = display.GetPanelEdidData();
                            var edid = new EDID(edidBytes);
                            manufacturerCode = edid.ManufacturerCode.ToString();
                            productCode = edid.ProductCode.ToString();
                        }
                        catch (Exception ex)
                        {
                            SharedLogger.logger.Error($"IntelLibrary/GetAllConnectedDisplayIdentifiers: ERROR - Failed to get EDID for display Index {displayNum} on Adapter {adapterNum}: {ex.Message}");
                        }
                        List<string> displayInfo = new List<string>
                        {
                            "IntelIGCL",
                            adapter.Name,
                            adapterDeviceProperties.PciDeviceId.ToString("G"),
                            adapterDeviceProperties.PciSubsysId.ToString("G"),
                            displayProperties.Type.ToString(),
                            displayProperties.AttachedDisplayMuxType.ToString(),
                            displayProperties.ProtocolConverterOutput.ToString(),
                            displayProperties.ProtocolConverterType.ToString(),
                            manufacturerCode,
                            productCode,
                            displayProperties.OsDisplayEncoderHandle.WindowsDisplayEncoderId.ToString("G")                          
                        };
                        
                        string displayIdentifier = String.Join("#", displayInfo);
                        if (!displayIdentifiers.Contains(displayIdentifier))
                        {
                            displayIdentifiers.Add(displayIdentifier);
                            SharedLogger.logger.Debug($"IntelLibrary/GetAllConnectedDisplayIdentifiers: DisplayIdentifier detected: {displayIdentifier}");
                        }
                    }
                }
            }
            else
            {
                SharedLogger.logger.Error($"IntelLibrary/GetCurrentDisplaGetAllConnectedDisplayIdentifiersyIdentifiers: ERROR - Tried to get Displays but the Intel IGCL library isn't initialised!");
                throw new IntelLibraryException($"Tried to get Displays but the Intel IGCL library isn't initialised!");
            }

            // Sort the display identifiers
            displayIdentifiers.Sort();

            return displayIdentifiers;
        }

        /// <summary>
        /// Groups saved pixel-transformation blocks in the same form used by Intel's
        /// Color sample. A contiguous de-gamma/CSC/gamma sequence is submitted as one
        /// linear CSC request; all other blocks are submitted individually.
        /// </summary>
        private static List<List<PixtxBlockConfigDto>> GroupPixelTransformationBlocksForApply(List<PixtxBlockConfigDto> blocks)
        {
            var groups = new List<List<PixtxBlockConfigDto>>();
            for (var index = 0; index < blocks.Count;)
            {
                if (index + 2 < blocks.Count &&
                    blocks[index].BlockType == ctl_pixtx_block_type_t.CTL_PIXTX_BLOCK_TYPE_1D_LUT &&
                    blocks[index + 1].BlockType == ctl_pixtx_block_type_t.CTL_PIXTX_BLOCK_TYPE_3X3_MATRIX_AND_OFFSETS &&
                    blocks[index + 2].BlockType == ctl_pixtx_block_type_t.CTL_PIXTX_BLOCK_TYPE_1D_LUT)
                {
                    groups.Add(new List<PixtxBlockConfigDto> { blocks[index], blocks[index + 1], blocks[index + 2] });
                    index += 3;
                    continue;
                }

                groups.Add(new List<PixtxBlockConfigDto> { blocks[index] });
                index++;
            }

            return groups;
        }

    }

    [Serializable]
    public class IntelLibraryException : Exception
    {
        public IntelLibraryException() { }
        public IntelLibraryException(string message) : base(message) { }
        public IntelLibraryException(string message, Exception inner) : base(message, inner) { }
    }
}

