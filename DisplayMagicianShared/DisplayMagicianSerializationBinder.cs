using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Concurrent;
using System.Runtime.Serialization;
using WindowsWallpaperWrapper;

namespace DisplayMagicianShared
{
    public sealed class DisplayMagicianSerializationBinder : ISerializationBinder
    {
        public static readonly DisplayMagicianSerializationBinder Instance = new DisplayMagicianSerializationBinder();

        private static readonly ConcurrentDictionary<string, Type> _registeredTypes = new ConcurrentDictionary<string, Type>();

        private DisplayMagicianSerializationBinder()
        {
        }

        // Lets assemblies that Shared cannot reference (e.g. the game library types) opt in to persistence.
        public static void RegisterAllowedType(Type type)
        {
            _registeredTypes[type.FullName] = type;
        }

        public Type BindToType(string assemblyName, string typeName)
        {
            if (_registeredTypes.TryGetValue(typeName, out Type registeredType))
                return registeredType;

            return typeName switch
            {
                "WindowsWallpaperWrapper.PictureWallpaperConfig" => typeof(PictureWallpaperConfig),
                "WindowsWallpaperWrapper.SlideshowWallpaperConfig" => typeof(SlideshowWallpaperConfig),
                "WindowsWallpaperWrapper.SolidColorWallpaperConfig" => typeof(SolidColorWallpaperConfig),
                "WindowsWallpaperWrapper.SpotlightWallpaperConfig" => typeof(SpotlightWallpaperConfig),
                _ => throw new SerializationException($"DisplayMagician does not permit persisted type '{typeName}'.")
            };
        }

        public void BindToName(Type serializedType, out string assemblyName, out string typeName)
        {
            if (_registeredTypes.ContainsKey(serializedType.FullName ?? string.Empty) && _registeredTypes[serializedType.FullName] == serializedType)
            {
                assemblyName = serializedType.Assembly.GetName().Name;
                typeName = serializedType.FullName;
                return;
            }

            if (serializedType != typeof(PictureWallpaperConfig) &&
                serializedType != typeof(SlideshowWallpaperConfig) &&
                serializedType != typeof(SolidColorWallpaperConfig) &&
                serializedType != typeof(SpotlightWallpaperConfig))
            {
                throw new SerializationException($"DisplayMagician does not permit persisting type '{serializedType.FullName}'.");
            }

            assemblyName = serializedType.Assembly.GetName().Name;
            typeName = serializedType.FullName;
        }
    }
}
