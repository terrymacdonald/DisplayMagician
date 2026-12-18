using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DisplayMagician.GameLibraries;
using DisplayMagician.GameLibraries.SteamAppInfoParser;
using Xunit;

namespace DisplayMagician.UserAgent.Tests;

public sealed class SteamAppInfoTests : IDisposable
{
    private readonly DirectoryInfo _steamDirectory = Directory.CreateTempSubdirectory("DisplayMagician-Steam-");

    [Fact]
    public void TryReadSteamAppInfo_LoadsInstalledGamesAcrossShardsWhenOneShardIsInvalid()
    {
        string shardDirectory = Directory.CreateDirectory(Path.Combine(_steamDirectory.FullName, "appcache", "appinfo")).FullName;
        File.WriteAllBytes(Path.Combine(shardDirectory, "appinfo_00.vdf"), [0x2a, 0x44, 0x56, 0x07]);
        WriteShard(Path.Combine(shardDirectory, "appinfo_01.vdf"), 1, 257, "First game");
        WriteShard(Path.Combine(shardDirectory, "appinfo_02.vdf"), 2, 258, "Uninstalled game");
        WriteShard(Path.Combine(shardDirectory, "appinfo_ff.vdf"), 255, 511, "Second game");

        bool result = SteamLibrary.TryReadSteamAppInfo(_steamDirectory.FullName, ["257", "511"], out List<App> apps);

        Assert.True(result);
        Assert.Collection(apps,
            app => AssertApp(app, 257, "First game"),
            app => AssertApp(app, 511, "Second game"));
    }

    [Fact]
    public void TryReadSteamAppInfo_LoadsLegacyCacheWhenThereAreNoShardFiles()
    {
        string cacheDirectory = Directory.CreateDirectory(Path.Combine(_steamDirectory.FullName, "appcache")).FullName;
        Directory.CreateDirectory(Path.Combine(cacheDirectory, "appinfo"));
        byte[] appData = CreateAppData("Legacy game");
        using (var writer = new BinaryWriter(File.Create(Path.Combine(cacheDirectory, "appinfo.vdf"))))
        {
            writer.Write(0x07564429u);
            writer.Write(1u); // Public universe
            writer.Write(16L + 8 + 60 + appData.Length + 4); // String table offset
            writer.Write(730u);
            writer.Write(60 + appData.Length); // App header and data size
            writer.Write(2u); // Info state
            writer.Write(0u); // Last updated
            writer.Write(0UL); // Token
            writer.Write(new byte[20]); // Hash
            writer.Write(0u); // Change number
            writer.Write(new byte[20]); // Binary data hash
            writer.Write(appData);
            writer.Write(0u); // End of apps
            writer.Write(3u); // String count
            writer.Write("appinfo\0common\0name\0"u8);
        }

        bool result = SteamLibrary.TryReadSteamAppInfo(_steamDirectory.FullName, ["730"], out List<App> apps);

        Assert.True(result);
        AssertApp(Assert.Single(apps), 730, "Legacy game");
    }

    public void Dispose() => _steamDirectory.Delete(recursive: true);

    private static void WriteShard(string path, uint shardIndex, uint appId, string gameName)
    {
        const int entryHeaderSize = 16;
        const int summarySize = 37;
        byte[] appData = CreateAppData(gameName);
        ReadOnlySpan<byte> stringTable = "appinfo\0common\0name\0"u8;

        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(0x0756442au);
        writer.Write(1u); // Public universe
        writer.Write(shardIndex);
        writer.Write(256u); // Shard count
        writer.Write(1u); // App count
        writer.Write(entryHeaderSize + summarySize);
        writer.Write(3u); // String count
        writer.Write(stringTable.Length);
        writer.Write(20 + appData.Length); // Data hash and app data size
        writer.Write(0u); // Index and string table CRC
        writer.Write(0u); // Header CRC

        writer.Write(appId);
        writer.Write(0u); // App data offset
        writer.Write(20 + appData.Length);
        writer.Write(summarySize);
        writer.Write(0u); // Change number
        writer.Write(0u); // Last updated
        writer.Write(0UL); // Token
        writer.Write(false); // Prerelease
        writer.Write(new byte[20]); // Summary hash

        writer.Write(stringTable);
        writer.Write(new byte[20]); // Binary data hash
        writer.Write(appData);
    }

    private static byte[] CreateAppData(string gameName)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)0); // appinfo object
        writer.Write(0);
        writer.Write((byte)0); // common object
        writer.Write(1);
        writer.Write((byte)1); // name string
        writer.Write(2);
        writer.Write(Encoding.UTF8.GetBytes(gameName));
        writer.Write((byte)0);
        writer.Write((byte)8); // End of common
        writer.Write((byte)8); // End of appinfo
        writer.Write((byte)8); // End of document
        return stream.ToArray();
    }

    private static void AssertApp(App app, uint appId, string gameName)
    {
        Assert.Equal(appId, app.AppID);
        Assert.NotNull(app.Data);
        Assert.Equal(gameName, (string)app.Data["common"]["name"]);
    }
}
