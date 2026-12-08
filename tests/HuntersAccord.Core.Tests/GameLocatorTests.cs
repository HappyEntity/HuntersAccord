using System.Buffers.Binary;
using System.Text;
using HuntersAccord.Core.Game;

namespace HuntersAccord.Core.Tests;

/// <summary>Which folders the launcher takes for Bloodborne: a base game, a merged dump, not a bare update.</summary>
public sealed class GameLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ha-locator-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_base_game_folder_is_a_game()
    {
        var game = Folder("CUSA03173", "gd", "01.00", whole: true);
        Assert.Equal("01.00", GameLocator.TryReadInstall(game)?.EffectiveVersion);
    }

    [Fact]
    public void A_dump_with_the_update_merged_in_is_a_1_09_game()
    {
        var game = Folder("CUSA03173", "gp", "01.09", whole: true);
        var install = GameLocator.TryReadInstall(game);
        Assert.NotNull(install);
        Assert.True(install.IsSupportedVersion);
    }

    [Fact]
    public void A_bare_update_is_not_a_game()
    {
        var update = Folder("CUSA03173", "gp", "01.09", whole: false);
        Assert.Null(GameLocator.TryReadInstall(update));
    }

    [Fact]
    public void A_base_game_with_its_update_next_to_it_is_1_09()
    {
        var game = Folder("CUSA03173", "gd", "01.00", whole: true);
        Folder("CUSA03173-patch", "gp", "01.09", whole: false);
        Assert.Equal("01.09", GameLocator.TryReadInstall(game)?.EffectiveVersion);
    }

    private string Folder(string name, string category, string version, bool whole)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, "sce_sys"));
        File.WriteAllBytes(Path.Combine(folder, "eboot.bin"), []);
        File.WriteAllBytes(Path.Combine(folder, "sce_sys", "param.sfo"),
            Sfo(("TITLE_ID", Bloodborne.TitleId), ("CATEGORY", category), ("APP_VER", version)));
        if (whole)
        {
            Directory.CreateDirectory(Path.Combine(folder, "sce_module"));
            Directory.CreateDirectory(Path.Combine(folder, "dvdroot_ps4", "movie"));
        }
        return folder;
    }

    /// <summary>A param.sfo of UTF-8 strings (format 0x0204), as ParamSfo reads it.</summary>
    private static byte[] Sfo(params (string Key, string Value)[] entries)
    {
        var keys = new MemoryStream();
        var data = new MemoryStream();
        var rows = new List<(int Key, int Length, int Data)>();
        foreach (var (key, value) in entries)
        {
            var keyAt = (int)keys.Length;
            keys.Write(Encoding.UTF8.GetBytes(key + "\0"));
            var bytes = Encoding.UTF8.GetBytes(value + "\0");
            rows.Add((keyAt, bytes.Length, (int)data.Length));
            data.Write(bytes);
        }
        var keyTable = 0x14 + rows.Count * 16;
        var dataTable = keyTable + (int)keys.Length;
        var sfo = new byte[dataTable + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(sfo, 0x46535000);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(0x08), (uint)keyTable);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(0x0C), (uint)dataTable);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(0x10), (uint)rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = sfo.AsSpan(0x14 + i * 16);
            BinaryPrimitives.WriteUInt16LittleEndian(row, (ushort)rows[i].Key);
            BinaryPrimitives.WriteUInt16LittleEndian(row[2..], 0x0204);
            BinaryPrimitives.WriteUInt32LittleEndian(row[4..], (uint)rows[i].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(row[8..], (uint)rows[i].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)rows[i].Data);
        }
        keys.ToArray().CopyTo(sfo, keyTable);
        data.ToArray().CopyTo(sfo, dataTable);
        return sfo;
    }
}
