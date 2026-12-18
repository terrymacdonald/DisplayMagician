using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DisplayMagician.GameLibraries;
using Xunit;

namespace DisplayMagician.UserAgent.Tests;

public sealed class GameDiscoveryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("DisplayMagician-GameDiscovery-");

    [Fact]
    public void EaManifestUsesItsInstalledExecutableAndPreservesAlternateOfferIds()
    {
        string directory = _root.CreateSubdirectory("EA Game").FullName;
        string executable = Path.Combine(directory, "Game64.exe");
        File.WriteAllBytes(executable, []);
        string manifest = Path.Combine(directory, "installerdata.xml");
        File.WriteAllText(manifest, """
            <DiPManifest>
              <contentIDs><contentID>EA:CURRENT</contentID><contentID>Origin.OFR.OLD</contentID></contentIDs>
              <gameTitles><gameTitle locale="en_US">EA Game</gameTitle></gameTitles>
              <runtime><launcher><requires64BitOS>1</requires64BitOS><filePath>[HKEY_LOCAL_MACHINE\Game\Install Dir]Game64.exe</filePath></launcher></runtime>
            </DiPManifest>
            """);

        OriginGame? game = OriginLibrary.ReadEaAppGame(manifest, directory, null, null);

        Assert.NotNull(game);
        Assert.Equal("EA:CURRENT", game.Id);
        Assert.Equal("EA Game", game.Name);
        Assert.Equal(executable, game.ExePath);
        Assert.True(game.MatchesOfferId("origin.ofr.old"));
    }

    [Fact]
    public void EaManifestRejectsAnExecutableOutsideTheInstallationDirectory()
    {
        string directory = _root.CreateSubdirectory("EA Game").FullName;
        File.WriteAllBytes(Path.Combine(_root.FullName, "Outside.exe"), []);
        string manifest = Path.Combine(directory, "installerdata.xml");
        File.WriteAllText(manifest, """
            <DiPManifest>
              <contentIDs><contentID>EA:CURRENT</contentID></contentIDs>
              <runtime><launcher><filePath>..\Outside.exe</filePath></launcher></runtime>
            </DiPManifest>
            """);

        Assert.Null(OriginLibrary.ReadEaAppGame(manifest, directory, null, null));
    }

    [Fact]
    public void SteamShortcutsAreReadWithoutANativeCacheAndOneUnreadableUserDoesNotHideOtherUsers()
    {
        string brokenConfig = _root.CreateSubdirectory(Path.Combine("userdata", "12", "config")).FullName;
        File.WriteAllBytes(Path.Combine(brokenConfig, "shortcuts.vdf"), [0xff]);
        string validConfig = _root.CreateSubdirectory(Path.Combine("userdata", "34", "config")).FullName;
        using (var writer = new BinaryWriter(File.Create(Path.Combine(validConfig, "shortcuts.vdf"))))
        {
            writer.Write((byte)0);
            writer.Write("shortcuts\0"u8);
            writer.Write((byte)0);
            writer.Write("0\0"u8);
            writer.Write((byte)2);
            writer.Write("appid\0"u8);
            writer.Write(unchecked((int)0x81234567));
            writer.Write((byte)1);
            writer.Write("appname\0Imported game\0"u8);
            writer.Write((byte)1);
            writer.Write("exe\0"u8);
            writer.Write(Encoding.UTF8.GetBytes("\"C:\\Games\\imported.exe\"\0"));
            writer.Write((byte)8);
            writer.Write((byte)8);
            writer.Write((byte)8);
        }

        Assert.False(SteamLibrary.TryReadNonSteamShortcuts(_root.FullName, ["12", "34"], out List<Game> games));
        Game game = Assert.Single(games);
        Assert.Equal("Imported game (via Steam)", game.Name);
        Assert.Equal(@"C:\Games\imported.exe", game.ExePath);
        Assert.Equal(((0x81234567UL << 32) | 0x02000000).ToString(), game.Id);
    }

    public void Dispose() => _root.Delete(recursive: true);
}
