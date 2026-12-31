using System;
using System.Collections.Generic;
using System.Linq;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;

namespace DisplayMagicianShared
{
    // Availability is a pairwise comparison, not an equivalence relation. Work on copies
    // so strict equality, hashing, stored profiles and live hardware snapshots stay intact.
    internal sealed class DriverSettingsComparison
    {
        private readonly HashSet<string> _added = new();
        private readonly HashSet<string> _removed = new();
        private readonly HashSet<string> _failed = new();
        private string _vendor;

        internal bool Unverified => _failed.Count != 0;

        internal List<string> Describe()
        {
            List<string> messages = new();
            if (Unverified)
                messages.Add($"Could not verify {Summarise(_failed)}. Refresh the display settings before updating this profile.");
            if (_added.Count > 0)
                messages.Add($"Newly available settings include {Summarise(_added)}.");
            if (_removed.Count > 0)
                messages.Add($"Settings no longer available include {Summarise(_removed)}.");
            if (!Unverified && (_added.Count > 0 || _removed.Count > 0))
                messages.Add("Check the current layout and wallpaper, then select Update to save the available settings.");
            return messages;
        }

        // Driver profiles can contain hundreds of settings. Keep each vendor visible in the panel.
        private static string Summarise(HashSet<string> settings)
        {
            return string.Join(", ", settings.GroupBy(x => x.Split(' ')[0]).Select(group =>
                string.Join(", ", group.Take(4)) + (group.Count() > 4 ? $" and {group.Count() - 4} more" : "")));
        }

        private void Begin(string vendor, HashSet<string> failures)
        {
            _vendor = vendor;
            if (failures != null)
                foreach (string name in failures)
                    _failed.Add($"{vendor} {name}");
        }

        private bool Both(bool saved, bool live, string name)
        {
            string label = $"{_vendor} {name}";
            if (saved != live && !_failed.Contains(label))
            {
                string group = name switch
                {
                    "video upscaling" or "video super resolution" => "multimedia",
                    "HDMI quality detection" or "DisplayPort link rate" or "pre-emphasis" or "voltage swing" => "connectivity",
                    "SCE" or "Vivid Gaming" or "dynamic contrast" or "user 3D LUT" => "3D LUT",
                    "white point" => "gamut",
                    _ when name.StartsWith("power optimisation ", StringComparison.Ordinal) => "power optimisation",
                    _ => null
                };
                if (group == null || !_failed.Contains($"{_vendor} {group}"))
                    (live ? _added : _removed).Add(label);
            }
            return saved && live;
        }

        private void Share(ref bool saved, ref bool live, string name)
        {
            saved = live = Both(saved, live, name);
        }

        private void Share<T>(ref bool saved, ref bool live, ref T savedValue, ref T liveValue, string name)
        {
            Share(ref saved, ref live, name);
            if (!saved)
                savedValue = liveValue = default;
        }

        private void ShareFlags(ref uint saved, ref uint live, string name)
        {
            if ((live & ~saved) != 0)
                Both(false, true, name);
            if ((saved & ~live) != 0)
                Both(true, false, name);
            saved = live &= saved;
        }

        private void ShareList<T, TKey>(ref List<T> saved, ref List<T> live, Func<T, TKey> key, Func<T, string> name)
        {
            saved ??= new();
            live ??= new();
            var savedKeys = saved.Select(key).ToHashSet();
            var liveKeys = live.Select(key).ToHashSet();
            foreach (T item in saved)
                if (!liveKeys.Contains(key(item)))
                    Both(true, false, name(item));
            foreach (T item in live)
                if (!savedKeys.Contains(key(item)))
                    Both(false, true, name(item));
            saved = saved.Where(item => liveKeys.Contains(key(item))).ToList();
            live = live.Where(item => savedKeys.Contains(key(item))).ToList();
        }

        internal static string IntelFeature(Enum feature)
        {
            string value = feature.ToString().Replace("CTL_3D_FEATURE_", "").Replace("CTL_VIDEO_PROCESSING_FEATURE_", "");
            return string.Join(" ", value.Split('_').Select(word => word.Length <= 2 || word == "CMAA" || word == "MSAA" ? word : word[0] + word.Substring(1).ToLowerInvariant()));
        }

        internal void Compare(ref INTEL_DISPLAY_CONFIG saved, ref INTEL_DISPLAY_CONFIG live)
        {
            if (!saved.IsInUse || !live.IsInUse)
                return;
            Begin("Intel", live.ReadFailures);
            // Some drivers reject these probes even on a fresh capture. Only flag an
            // unreadable value if the profile actually contains a setting to verify.
            if (!saved.Displays.Values.Any(x => x.LaceConfig.Size != 0))
                _failed.Remove("Intel adaptive contrast");
            if (!saved.Displays.Values.Any(x => x.IsSupportedDynamicContrastEnhancement))
                _failed.Remove("Intel dynamic contrast");
            saved.PhysicalAdapters = new(saved.PhysicalAdapters);
            live.PhysicalAdapters = new(live.PhysicalAdapters);
            foreach (string key in saved.PhysicalAdapters.Keys.Intersect(live.PhysicalAdapters.Keys).ToArray())
            {
                var a = saved.PhysicalAdapters[key];
                var b = live.PhysicalAdapters[key];
                Share(ref a.IsSupportedThreeDSettings, ref b.IsSupportedThreeDSettings, "3D settings");
                if (a.IsSupportedThreeDSettings)
                    ShareList(ref a.ThreeDSettings, ref b.ThreeDSettings, x => x.FeatureType, x => IntelFeature(x.FeatureType));
                Share(ref a.IsSupportedVideoProcessing, ref b.IsSupportedVideoProcessing, "video processing");
                if (a.IsSupportedVideoProcessing)
                    ShareList(ref a.VideoProcessingSettings, ref b.VideoProcessingSettings, x => x.FeatureType, x => IntelFeature(x.FeatureType));
                Share(ref a.IsSupportedStandardColorCorrection, ref b.IsSupportedStandardColorCorrection, "colour correction");
                saved.PhysicalAdapters[key] = a;
                live.PhysicalAdapters[key] = b;
            }

            saved.Displays = new(saved.Displays);
            live.Displays = new(live.Displays);
            foreach (string key in saved.Displays.Keys.Intersect(live.Displays.Keys).ToArray())
            {
                var a = saved.Displays[key];
                var b = live.Displays[key];
                Share(ref a.IsSupportedIntegerScaling, ref b.IsSupportedIntegerScaling, "integer scaling");
                Share(ref a.IsSupportedGPUScaling, ref b.IsSupportedGPUScaling, "GPU scaling");
                Share(ref a.IsSupportedImageSharpening, ref b.IsSupportedImageSharpening, "image sharpening");
                Share(ref a.IsSupportedDisplaySettings, ref b.IsSupportedDisplaySettings, "display settings");
                Share(ref a.IsSupportedPixelTransformation, ref b.IsSupportedPixelTransformation, "pixel transformation");
                Share(ref a.IsSupportedDynamicContrastEnhancement, ref b.IsSupportedDynamicContrastEnhancement, "dynamic contrast");
                Share(ref a.IsSupportedPowerOptimization, ref b.IsSupportedPowerOptimization, "power optimisation");
                Share(ref a.IsSupportedIntelArcSync, ref b.IsSupportedIntelArcSync, "Arc Sync");
                Share(ref a.IsSupportedWireFormat, ref b.IsSupportedWireFormat, "wire format");
                ShareFlags(ref a.DisplayProperties.FeatureSupportedFlags, ref b.DisplayProperties.FeatureSupportedFlags, "display features");
                ShareFlags(ref a.DisplayProperties.AdvancedFeatureSupportedFlags, ref b.DisplayProperties.AdvancedFeatureSupportedFlags, "advanced display features");
                ShareFlags(ref a.DisplayProperties.SupportedOutputBpcFlags, ref b.DisplayProperties.SupportedOutputBpcFlags, "colour depth options");
                if (a.IsSupportedDisplaySettings)
                {
                    ref var left = ref a.DisplaySettings;
                    ref var right = ref b.DisplaySettings;
                    ShareFlags(ref left.SupportedFlags, ref right.SupportedFlags, "display options");
                    ShareFlags(ref left.ValidFlags, ref right.ValidFlags, "display options");
                    ShareFlags(ref left.ControllableFlags, ref right.ControllableFlags, "display options");
                }
                if (a.IsSupportedPowerOptimization)
                {
                    // Older profiles saved one power value. Match it by feature, plan and
                    // power source against the newer list before filtering either side.
                    if (!(a.PowerOptimizationSettingsByFeature?.Count > 0) && a.PowerOptimizationSettings.PowerOptimizationFeature != 0)
                        a.PowerOptimizationSettingsByFeature = new() { a.PowerOptimizationSettings };
                    if (!(b.PowerOptimizationSettingsByFeature?.Count > 0) && b.PowerOptimizationSettings.PowerOptimizationFeature != 0)
                        b.PowerOptimizationSettingsByFeature = new() { b.PowerOptimizationSettings };
                    ShareList(ref a.PowerOptimizationSettingsByFeature, ref b.PowerOptimizationSettingsByFeature,
                        x => (x.PowerOptimizationFeature, x.PowerOptimizationPlan, x.PowerSource),
                        x => "power optimisation " + x.PowerOptimizationFeature.ToString().Replace("CTL_POWER_OPTIMIZATION_FLAG_", ""));
                    a.PowerOptimizationSettings = b.PowerOptimizationSettings = default;
                    a.IsEnabledPowerOptimization = b.IsEnabledPowerOptimization = false;
                }
                if (!Both(a.LaceConfig.Size != 0, b.LaceConfig.Size != 0, "adaptive contrast"))
                {
                    a.LaceConfig = b.LaceConfig = default;
                    a.IsEnabledLaceConfig = b.IsEnabledLaceConfig = false;
                }
                if (!Both(a.SoftwarePsrSettings.Supported, b.SoftwarePsrSettings.Supported, "panel self refresh"))
                {
                    a.SoftwarePsrSettings = b.SoftwarePsrSettings = default;
                    a.IsEnabledSoftwarePsrSettings = b.IsEnabledSoftwarePsrSettings = false;
                }
                if (!Both(a.Brightness.Size != 0, b.Brightness.Size != 0, "brightness"))
                    a.Brightness = b.Brightness = default;
                saved.Displays[key] = a;
                live.Displays[key] = b;
            }
        }

        internal void Compare(ref NVIDIA_DISPLAY_CONFIG saved, ref NVIDIA_DISPLAY_CONFIG live)
        {
            if (!saved.IsInUse || !live.IsInUse)
                return;
            Begin("NVIDIA", live.ReadFailures);
            saved.PhysicalAdapters = new(saved.PhysicalAdapters);
            live.PhysicalAdapters = new(live.PhysicalAdapters);
            foreach (string id in saved.PhysicalAdapters.Keys.Intersect(live.PhysicalAdapters.Keys).ToArray())
            {
                var left = saved.PhysicalAdapters[id];
                var right = live.PhysicalAdapters[id];
                left.Displays = new(left.Displays);
                right.Displays = new(right.Displays);
                foreach (string key in left.Displays.Keys.Intersect(right.Displays.Keys).ToArray())
                {
                    var a = left.Displays[key];
                    var b = right.Displays[key];
                    Share(ref a.HasNvHdrEnabled, ref b.HasNvHdrEnabled, ref a.HdrColorData, ref b.HdrColorData, "HDR");
                    Share(ref a.HasAdaptiveSync, ref b.HasAdaptiveSync, ref a.AdaptiveSyncConfig, ref b.AdaptiveSyncConfig, "Adaptive Sync");
                    Share(ref a.HasColorData, ref b.HasColorData, ref a.ColorData, ref b.ColorData, "colour");
                    Share(ref a.HasCustomDisplay, ref b.HasCustomDisplay, "custom modes");
                    Share(ref a.HasDisplayPortInfo, ref b.HasDisplayPortInfo, ref a.DisplayPortInfo, ref b.DisplayPortInfo, "DisplayPort");
                    Share(ref a.HasVirtualRefreshRate, ref b.HasVirtualRefreshRate, ref a.VirtualRefreshRateData, ref b.VirtualRefreshRateData, "virtual refresh rate");
                    Share(ref a.HasPreferredStereoDisplay, ref b.HasPreferredStereoDisplay, ref a.PreferredStereoDisplay, ref b.PreferredStereoDisplay, "stereo");
                    Share(ref a.HasSourceColorSpace, ref b.HasSourceColorSpace, ref a.SourceColorSpace, ref b.SourceColorSpace, "source colour space");
                    Share(ref a.HasSourceHdrMetadata, ref b.HasSourceHdrMetadata, ref a.SourceHdrMetadata, ref b.SourceHdrMetadata, "source HDR metadata");
                    Share(ref a.HasOutputMode, ref b.HasOutputMode, ref a.OutputMode, ref b.OutputMode, "output mode");
                    Share(ref a.HasHdrToneMapping, ref b.HasHdrToneMapping, ref a.HdrToneMapping, ref b.HdrToneMapping, "HDR tone mapping");
                    Share(ref a.HasInfoFrameData, ref b.HasInfoFrameData, ref a.InfoFrameData, ref b.InfoFrameData, "InfoFrame");
                    Share(ref a.HasMonitorCapabilities, ref b.HasMonitorCapabilities, ref a.MonitorCapabilities, ref b.MonitorCapabilities, "monitor capabilities");
                    Share(ref a.HasMonitorColorCapabilities, ref b.HasMonitorColorCapabilities, ref a.MonitorColorCapabilities, ref b.MonitorColorCapabilities, "monitor colour capabilities");
                    Share(ref a.HasHdmiSupportInfo, ref b.HasHdmiSupportInfo, ref a.HdmiSupportInfo, ref b.HdmiSupportInfo, "HDMI");
                    Share(ref a.HasVrrInfo, ref b.HasVrrInfo, ref a.VrrInfo, ref b.VrrInfo, "variable refresh rate");
                    Share(ref a.HasDisplayColorimetry, ref b.HasDisplayColorimetry, ref a.DisplayColorimetry, ref b.DisplayColorimetry, "colourimetry");
                    Share(ref a.HasDisplayIdInfo, ref b.HasDisplayIdInfo, ref a.DisplayIdInfo, ref b.DisplayIdInfo, "display ID");
                    Share(ref a.HasTiming, ref b.HasTiming, ref a.Timing, ref b.Timing, "timing");
                    Share(ref a.HasScanoutConfiguration, ref b.HasScanoutConfiguration, ref a.ScanoutConfiguration, ref b.ScanoutConfiguration, "scanout");
                    if (!a.HasNvHdrEnabled)
                        a.HdrCapabilities = b.HdrCapabilities = default;
                    if (!a.HasCustomDisplay)
                        a.CustomDisplays = b.CustomDisplays = new();
                    left.Displays[key] = a;
                    right.Displays[key] = b;
                }
                saved.PhysicalAdapters[id] = left;
                live.PhysicalAdapters[id] = right;
            }

            if (_failed.Contains("NVIDIA driver settings"))
            {
                saved.DRSSettings = live.DRSSettings = new();
                return;
            }

            // DRS enumeration order and the profile's setting count can change with the driver.
            ShareList(ref saved.DRSSettings, ref live.DRSSettings, x => (x.IsBaseProfile, x.ProfileInfo.ProfileName), x => "driver settings");
            for (int index = 0; index < saved.DRSSettings.Count; index++)
            {
                var a = saved.DRSSettings[index];
                int match = live.DRSSettings.FindIndex(x => x.IsBaseProfile == a.IsBaseProfile && x.ProfileInfo.ProfileName == a.ProfileInfo.ProfileName);
                if (match < 0)
                    continue;
                var b = live.DRSSettings[match];
                ShareList(ref a.DriverSettings, ref b.DriverSettings, x => x.SettingId,
                    x => string.IsNullOrWhiteSpace(x.SettingName) ? $"setting 0x{x.SettingId:X8}" : x.SettingName);
                a.DriverSettings = a.DriverSettings.OrderBy(x => x.SettingId).ToList();
                b.DriverSettings = b.DriverSettings.OrderBy(x => x.SettingId).ToList();
                a.ProfileInfo.NumOfSettings = (uint)a.DriverSettings.Count;
                b.ProfileInfo.NumOfSettings = (uint)b.DriverSettings.Count;
                saved.DRSSettings[index] = a;
                live.DRSSettings[match] = b;
            }
        }

        internal void Compare(ref AMD_DISPLAY_CONFIG saved, ref AMD_DISPLAY_CONFIG live)
        {
            if (!saved.IsInUse || !live.IsInUse)
                return;
            Begin("AMD", live.ReadFailures);
            saved.GPUs = new(saved.GPUs);
            live.GPUs = new(live.GPUs);
            foreach (string key in saved.GPUs.Keys.Intersect(live.GPUs.Keys).ToArray())
            {
                var a = saved.GPUs[key];
                var b = live.GPUs[key];
                Share(ref a.HasThreeDSettings, ref b.HasThreeDSettings, "3D settings");
                if (a.HasThreeDSettings)
                {
                    var left = a.ThreeDSettings;
                    var right = b.ThreeDSettings;
                    if (!Both(left.AntiLag.IsSupported, right.AntiLag.IsSupported, "Anti-Lag"))
                    {
                        left = left with { AntiLag = default };
                        right = right with { AntiLag = default };
                    }
                    if (!Both(left.Chill.IsSupported, right.Chill.IsSupported, "Chill"))
                    {
                        left = left with { Chill = default };
                        right = right with { Chill = default };
                    }
                    if (!Both(left.Boost.IsSupported, right.Boost.IsSupported, "Boost"))
                    {
                        left = left with { Boost = default };
                        right = right with { Boost = default };
                    }
                    if (!Both(left.ImageSharpening.IsSupported, right.ImageSharpening.IsSupported, "image sharpening"))
                    {
                        left = left with { ImageSharpening = default };
                        right = right with { ImageSharpening = default };
                    }
                    if (!Both(left.EnhancedSync.IsSupported, right.EnhancedSync.IsSupported, "Enhanced Sync"))
                    {
                        left = left with { EnhancedSync = default };
                        right = right with { EnhancedSync = default };
                    }
                    if (!Both(left.WaitForVerticalRefresh.IsSupported, right.WaitForVerticalRefresh.IsSupported, "vertical refresh"))
                    {
                        left = left with { WaitForVerticalRefresh = default };
                        right = right with { WaitForVerticalRefresh = default };
                    }
                    if (!Both(left.FrameRateTargetControl.IsSupported, right.FrameRateTargetControl.IsSupported, "frame rate target"))
                    {
                        left = left with { FrameRateTargetControl = default };
                        right = right with { FrameRateTargetControl = default };
                    }
                    if (!Both(left.AntiAliasing.IsSupported, right.AntiAliasing.IsSupported, "anti-aliasing"))
                    {
                        left = left with { AntiAliasing = default };
                        right = right with { AntiAliasing = default };
                    }
                    if (!Both(left.MorphologicalAntiAliasing.IsSupported, right.MorphologicalAntiAliasing.IsSupported, "morphological anti-aliasing"))
                    {
                        left = left with { MorphologicalAntiAliasing = default };
                        right = right with { MorphologicalAntiAliasing = default };
                    }
                    if (!Both(left.AnisotropicFiltering.IsSupported, right.AnisotropicFiltering.IsSupported, "anisotropic filtering"))
                    {
                        left = left with { AnisotropicFiltering = default };
                        right = right with { AnisotropicFiltering = default };
                    }
                    if (!Both(left.Tessellation.IsSupported, right.Tessellation.IsSupported, "tessellation"))
                    {
                        left = left with { Tessellation = default };
                        right = right with { Tessellation = default };
                    }
                    if (!Both(left.FluidMotionFrames.IsSupported, right.FluidMotionFrames.IsSupported, "Fluid Motion Frames"))
                    {
                        left = left with { FluidMotionFrames = default };
                        right = right with { FluidMotionFrames = default };
                    }
                    if (!Both(left.RadeonSuperResolution.IsSupported, right.RadeonSuperResolution.IsSupported, "Radeon Super Resolution"))
                    {
                        left = left with { RadeonSuperResolution = default };
                        right = right with { RadeonSuperResolution = default };
                    }
                    if (!Both(left.ImageSharpenDesktop.IsSupported, right.ImageSharpenDesktop.IsSupported, "desktop sharpening"))
                    {
                        left = left with { ImageSharpenDesktop = default };
                        right = right with { ImageSharpenDesktop = default };
                    }
                    if (!Both(left.AntiLag.HasLevel, right.AntiLag.HasLevel, "Anti-Lag level"))
                    {
                        left = left with { AntiLag = left.AntiLag with { HasLevel = false } };
                        right = right with { AntiLag = right.AntiLag with { HasLevel = false } };
                    }
                    if (!Both(left.Boost.IsMinResSupported, right.Boost.IsMinResSupported, "Boost minimum resolution"))
                    {
                        left = left with { Boost = left.Boost with { IsMinResSupported = false } };
                        right = right with { Boost = right.Boost with { IsMinResSupported = false } };
                    }
                    if (!Both(left.FluidMotionFrames.IsAlgorithmSupported, right.FluidMotionFrames.IsAlgorithmSupported, "Fluid Motion Frames algorithm"))
                    {
                        left = left with { FluidMotionFrames = new(left.FluidMotionFrames.IsSupported, left.FluidMotionFrames.IsEnabled) };
                        right = right with { FluidMotionFrames = new(right.FluidMotionFrames.IsSupported, right.FluidMotionFrames.IsEnabled) };
                    }
                    a.ThreeDSettings = left;
                    b.ThreeDSettings = right;
                }
                a.HasVideoUpscale = b.HasVideoUpscale = Both(a.HasVideoUpscale && a.VideoUpscale.IsSupported,
                    b.HasVideoUpscale && b.VideoUpscale.IsSupported, "video upscaling");
                a.HasVideoSuperResolution = b.HasVideoSuperResolution = Both(a.HasVideoSuperResolution && a.VideoSuperResolution.IsSupported,
                    b.HasVideoSuperResolution && b.VideoSuperResolution.IsSupported, "video super resolution");
                Share(ref a.HasManualPowerTuning, ref b.HasManualPowerTuning, "power tuning");
                if (a.HasManualPowerTuning)
                {
                    if (!Both(a.ManualPowerTuning.PowerLimitSupported, b.ManualPowerTuning.PowerLimitSupported, "power limit"))
                    {
                        a.ManualPowerTuning = a.ManualPowerTuning with { PowerLimitSupported = false };
                        b.ManualPowerTuning = b.ManualPowerTuning with { PowerLimitSupported = false };
                    }
                    if (!Both(a.ManualPowerTuning.TdcLimitSupported, b.ManualPowerTuning.TdcLimitSupported, "TDC limit"))
                    {
                        a.ManualPowerTuning = a.ManualPowerTuning with { TdcLimitSupported = false };
                        b.ManualPowerTuning = b.ManualPowerTuning with { TdcLimitSupported = false };
                    }
                }
                saved.GPUs[key] = a;
                live.GPUs[key] = b;
            }

            saved.Displays = new(saved.Displays);
            live.Displays = new(live.Displays);
            foreach (ulong key in saved.Displays.Keys.Intersect(live.Displays.Keys).ToArray())
            {
                var a = saved.Displays[key];
                var b = live.Displays[key];
                Share(ref a.IsSupportedColorDepth, ref b.IsSupportedColorDepth, "colour depth");
                Share(ref a.IsSupportedFreeSync, ref b.IsSupportedFreeSync, "FreeSync");
                Share(ref a.IsSupportedFreeSyncColorAccuracy, ref b.IsSupportedFreeSyncColorAccuracy, "FreeSync colour accuracy");
                Share(ref a.IsSupportedDynamicRefreshRateControl, ref b.IsSupportedDynamicRefreshRateControl, "dynamic refresh rate");
                Share(ref a.IsSupportedDisplayBlanking, ref b.IsSupportedDisplayBlanking, "display blanking");
                Share(ref a.IsSupportedGPUScaling, ref b.IsSupportedGPUScaling, "GPU scaling");
                Share(ref a.IsSupportedIntegerScaling, ref b.IsSupportedIntegerScaling, "integer scaling");
                Share(ref a.IsSupportedPixelFormat, ref b.IsSupportedPixelFormat, "pixel format");
                Share(ref a.IsSupportedScalingMode, ref b.IsSupportedScalingMode, "scaling mode");
                Share(ref a.IsSupportedVSR, ref b.IsSupportedVSR, "virtual super resolution");
                Share(ref a.IsSupportedHDCP, ref b.IsSupportedHDCP, "HDCP");
                Share(ref a.IsSupportedVariBright, ref b.IsSupportedVariBright, "Vari-Bright");
                if (!Both(a.GammaInfo.IsSupported, b.GammaInfo.IsSupported, "gamma"))
                    a.GammaInfo = b.GammaInfo = default;
                if (!Both(a.CustomColorInfo.IsSupported, b.CustomColorInfo.IsSupported, "custom colour"))
                    a.CustomColorInfo = b.CustomColorInfo = default;
                if (!Both(a.CustomColorInfo.IsHueSupported, b.CustomColorInfo.IsHueSupported, "hue"))
                {
                    a.CustomColorInfo = a.CustomColorInfo with { IsHueSupported = false };
                    b.CustomColorInfo = b.CustomColorInfo with { IsHueSupported = false };
                }
                if (!Both(a.CustomColorInfo.IsSaturationSupported, b.CustomColorInfo.IsSaturationSupported, "saturation"))
                {
                    a.CustomColorInfo = a.CustomColorInfo with { IsSaturationSupported = false };
                    b.CustomColorInfo = b.CustomColorInfo with { IsSaturationSupported = false };
                }
                if (!Both(a.CustomColorInfo.IsBrightnessSupported, b.CustomColorInfo.IsBrightnessSupported, "brightness"))
                {
                    a.CustomColorInfo = a.CustomColorInfo with { IsBrightnessSupported = false };
                    b.CustomColorInfo = b.CustomColorInfo with { IsBrightnessSupported = false };
                }
                if (!Both(a.CustomColorInfo.IsContrastSupported, b.CustomColorInfo.IsContrastSupported, "contrast"))
                {
                    a.CustomColorInfo = a.CustomColorInfo with { IsContrastSupported = false };
                    b.CustomColorInfo = b.CustomColorInfo with { IsContrastSupported = false };
                }
                if (!Both(a.CustomColorInfo.IsTemperatureSupported, b.CustomColorInfo.IsTemperatureSupported, "temperature"))
                {
                    a.CustomColorInfo = a.CustomColorInfo with { IsTemperatureSupported = false };
                    b.CustomColorInfo = b.CustomColorInfo with { IsTemperatureSupported = false };
                }
                if (!Both(a.ConnectivityExperience.IsHdmiQualityDetectionSupported, b.ConnectivityExperience.IsHdmiQualityDetectionSupported, "HDMI quality detection"))
                {
                    a.ConnectivityExperience = a.ConnectivityExperience with { IsHdmiQualityDetectionSupported = false };
                    b.ConnectivityExperience = b.ConnectivityExperience with { IsHdmiQualityDetectionSupported = false };
                }
                if (!Both(a.ConnectivityExperience.IsDpLinkRateSupported, b.ConnectivityExperience.IsDpLinkRateSupported, "DisplayPort link rate"))
                {
                    a.ConnectivityExperience = a.ConnectivityExperience with { IsDpLinkRateSupported = false };
                    b.ConnectivityExperience = b.ConnectivityExperience with { IsDpLinkRateSupported = false };
                }
                if (!Both(a.ConnectivityExperience.IsRelativePreEmphasisSupported, b.ConnectivityExperience.IsRelativePreEmphasisSupported, "pre-emphasis"))
                {
                    a.ConnectivityExperience = a.ConnectivityExperience with { IsRelativePreEmphasisSupported = false };
                    b.ConnectivityExperience = b.ConnectivityExperience with { IsRelativePreEmphasisSupported = false };
                }
                if (!Both(a.ConnectivityExperience.IsRelativeVoltageSwingSupported, b.ConnectivityExperience.IsRelativeVoltageSwingSupported, "voltage swing"))
                {
                    a.ConnectivityExperience = a.ConnectivityExperience with { IsRelativeVoltageSwingSupported = false };
                    b.ConnectivityExperience = b.ConnectivityExperience with { IsRelativeVoltageSwingSupported = false };
                }
                if (!Both(a.ThreeDLUTSettings.IsSupportedSCE, b.ThreeDLUTSettings.IsSupportedSCE, "SCE"))
                {
                    a.ThreeDLUTSettings = a.ThreeDLUTSettings with { IsSupportedSCE = false };
                    b.ThreeDLUTSettings = b.ThreeDLUTSettings with { IsSupportedSCE = false };
                }
                if (!Both(a.ThreeDLUTSettings.IsSupportedSCEVividGaming, b.ThreeDLUTSettings.IsSupportedSCEVividGaming, "Vivid Gaming"))
                {
                    a.ThreeDLUTSettings = a.ThreeDLUTSettings with { IsSupportedSCEVividGaming = false };
                    b.ThreeDLUTSettings = b.ThreeDLUTSettings with { IsSupportedSCEVividGaming = false };
                }
                if (!Both(a.ThreeDLUTSettings.IsSupportedSCEDynamicContrast, b.ThreeDLUTSettings.IsSupportedSCEDynamicContrast, "dynamic contrast"))
                {
                    a.ThreeDLUTSettings = a.ThreeDLUTSettings with { IsSupportedSCEDynamicContrast = false };
                    b.ThreeDLUTSettings = b.ThreeDLUTSettings with { IsSupportedSCEDynamicContrast = false };
                }
                if (!Both(a.ThreeDLUTSettings.IsSupportedUser3DLUT, b.ThreeDLUTSettings.IsSupportedUser3DLUT, "user 3D LUT"))
                {
                    a.ThreeDLUTSettings = a.ThreeDLUTSettings with { IsSupportedUser3DLUT = false };
                    b.ThreeDLUTSettings = b.ThreeDLUTSettings with { IsSupportedUser3DLUT = false };
                }
                if (!Both(a.GamutInfo.IsWhitePointSupported, b.GamutInfo.IsWhitePointSupported, "white point"))
                {
                    // ADLX writes both parts together. Preserve the live half when only one can be restored.
                    a.GamutInfo = a.GamutInfo with
                    {
                        IsWhitePointSupported = false, IsCurrent5000K = b.GamutInfo.IsCurrent5000K,
                        IsCurrent6500K = b.GamutInfo.IsCurrent6500K, IsCurrent7500K = b.GamutInfo.IsCurrent7500K,
                        IsCurrent9300K = b.GamutInfo.IsCurrent9300K, IsCurrentCustomWhitePoint = b.GamutInfo.IsCurrentCustomWhitePoint,
                        HasWhitePoint = b.GamutInfo.HasWhitePoint, WhitePointX = b.GamutInfo.WhitePointX, WhitePointY = b.GamutInfo.WhitePointY
                    };
                    b.GamutInfo = b.GamutInfo with { IsWhitePointSupported = false };
                }
                if (!Both(a.GamutInfo.IsGamutSupported, b.GamutInfo.IsGamutSupported, "gamut"))
                {
                    a.GamutInfo = a.GamutInfo with
                    {
                        IsGamutSupported = false, IsCurrent709 = b.GamutInfo.IsCurrent709, IsCurrent601 = b.GamutInfo.IsCurrent601,
                        IsCurrentAdobe = b.GamutInfo.IsCurrentAdobe, IsCurrentCieRgb = b.GamutInfo.IsCurrentCieRgb,
                        IsCurrent2020 = b.GamutInfo.IsCurrent2020, IsCurrentCustomColorSpace = b.GamutInfo.IsCurrentCustomColorSpace,
                        CurrentGamutSpace = b.GamutInfo.CurrentGamutSpace
                    };
                    b.GamutInfo = b.GamutInfo with { IsGamutSupported = false };
                }
                saved.Displays[key] = a;
                live.Displays[key] = b;
            }
        }
    }
}
