using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Holster;

/// <summary>
/// Puts the mod loader into the .apk of a copy of the game, and takes it out again.
/// The game's own part of the file isn't rewritten: the loader is added after it, with a new table of contents. The old end
/// of the file is kept inside as well, so taking the loader out gives exactly the file that Venture downloaded.
/// </summary>
public static class GameFile
{
    const string Main = "lib/arm64-v8a/libmain.so", GameMain = "lib/arm64-v8a/libmain_original.so",
        Undo = "assets/holster/original", OtherLoader = "lib/arm64-v8a/libh3mp2loader.so", TempEnding = ".holster-new";
    const int Hash = 32;

    static readonly Lazy<byte[]> Ours = new(() =>
    {
        using var from = typeof(GameFile).Assembly.GetManifestResourceStream("libmain.so")!;
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    });

    static string Apk(string folder) => Path.Combine(folder, ModFolder.Package + ".apk");
    static string Plan(string folder) => Path.Combine(folder, "plan.json");

    public static LoaderState Read(string folder)
    {
        try
        {
            using var file = new FileStream(Apk(folder), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.GetEntry(OtherLoader) != null) return LoaderState.Other;
            if (zip.GetEntry(Undo) == null) return LoaderState.Missing;
            if (zip.GetEntry(Main) is not { } entry) return LoaderState.Unknown;
            using var main = entry.Open();
            using var now = new MemoryStream();
            main.CopyTo(now);
            return now.ToArray().AsSpan().SequenceEqual(Ours.Value) ? LoaderState.Installed : LoaderState.Outdated;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return LoaderState.Unknown; }
    }

    /// <summary>Puts the loader in, or a newer one in its place.</summary>
    public static void AddLoader(string folder, Func<bool>? gameIsRunning = null) => Change(folder, gameIsRunning, (from, to) =>
    {
        var original = Original(from, out var had);
        var end = new End(original.Tail, original.Start);
        if (end.Find(OtherLoader) != null) throw new ModException("This copy already has the loader of H3VR2 Mod Manager. Take that out first, with “Restore original game” there.");
        var main = end.Find(Main) ?? throw new ModException("The game’s file is different from what Holster knows, so it can’t put the loader in.");
        if (!had) original = original with { Sha = Sha(from, from.Length) };

        Copy(from, to, original.Start);
        var time = original.Tail.AsSpan(main.At + 12, 4).ToArray();
        // The game's own libmain keeps its compressed bytes, only under another name.
        var local = new byte[30];
        from.Position = main.Offset;
        from.ReadExactly(local);
        from.Position += U16(local, 26) + U16(local, 28);
        var packed = new byte[main.Packed];
        from.ReadExactly(packed);
        var added = new List<byte[]>
        {
            Entry(to, Main, Pack(Ours.Value), 8, Crc(Ours.Value), Ours.Value.Length, time),
            Entry(to, GameMain, packed, main.Method, main.Crc, main.Size, time),
        };
        var undo = new byte[8 + Hash + original.Tail.Length];
        BinaryPrimitives.WriteInt64LittleEndian(undo, original.Start);
        original.Sha.CopyTo(undo, 8);
        original.Tail.CopyTo(undo, 8 + Hash);
        added.Add(Entry(to, Undo, Pack(undo), 8, Crc(undo), undo.Length, time));

        // Android expects the signature right before the table. It no longer fits the file, and Venture doesn't check that.
        to.Write(Signature(from, original.Start));
        var table = to.Position;
        to.Write(added[0]);
        to.Write(original.Tail, 0, main.At);
        to.Write(original.Tail, main.At + main.Length, end.At - main.At - main.Length);
        to.Write(added[1]);
        to.Write(added[2]);
        var length = to.Position - table;
        if (to.Position > uint.MaxValue || end.Count + 2 >= ushort.MaxValue) throw new ModException("The game’s file is too big for this.");
        var last = original.Tail[end.At..];
        BinaryPrimitives.WriteUInt16LittleEndian(last.AsSpan(8), (ushort)(end.Count + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(last.AsSpan(10), (ushort)(end.Count + 2));
        BinaryPrimitives.WriteUInt32LittleEndian(last.AsSpan(12), (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(last.AsSpan(16), (uint)table);
        to.Write(last);
    });

    /// <summary>Makes the game's file exactly what it was before.</summary>
    public static void RemoveLoader(string folder, Func<bool>? gameIsRunning = null) => Change(folder, gameIsRunning, (from, to) =>
    {
        var original = Original(from, out var had);
        if (!had) throw new ModException("This copy of the game doesn’t have Holster’s mod loader.");
        Copy(from, to, original.Start);
        to.Write(original.Tail);
        to.Flush();
        if (!Sha(to, to.Length).AsSpan().SequenceEqual(original.Sha))
            throw new ModException("The original can’t be made again from this file: something changed it since the loader was put in. Download the game again in Venture.");
    });

    /// <summary>Finishes or takes back a change that was cut off.</summary>
    public static void Recover(string folder)
    {
        string newPlan = Plan(folder) + TempEnding, newApk = Apk(folder) + TempEnding;
        try
        {
            if (File.Exists(newPlan))
            {
                // The game's file was replaced already if the new plan fits it.
                if (File.Exists(Apk(folder)) && SizeIn(File.ReadAllBytes(newPlan))?.Size == new FileInfo(Apk(folder)).Length) File.Move(newPlan, Plan(folder), true);
                else File.Delete(newPlan);
            }
            File.Delete(newApk);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModException($"A change of the mod loader was cut off, and can’t be cleaned up yet: {e.Message}", e);
        }
    }

    static void Change(string folder, Func<bool>? gameIsRunning, Action<FileStream, FileStream> write)
    {
        if ((gameIsRunning ?? ModStore.GameIsRunning)()) throw new ModException("H3VR2 is running. Close it first.");
        string apk = Apk(folder), newApk = apk + TempEnding, plan = Plan(folder), newPlan = plan + TempEnding;
        Recover(folder);
        try
        {
            using (var from = new FileStream(apk, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var to = new FileStream(newApk, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                write(from, to);
                to.Flush(flushToDisk: true);
            }
            using (var check = ZipFile.OpenRead(newApk))
            using (var main = check.GetEntry(Main)!.Open()) main.CopyTo(Stream.Null);

            // Venture takes a file of another size than in its plan for one that isn't downloaded yet.
            if (File.Exists(plan) && File.ReadAllBytes(plan) is var old && SizeIn(old) is var (at, length, _))
            {
                using var to = new FileStream(newPlan, FileMode.Create, FileAccess.Write, FileShare.None);
                to.Write(old.AsSpan(0, at));
                to.Write(Encoding.ASCII.GetBytes(new FileInfo(newApk).Length.ToString()));
                to.Write(old.AsSpan(at + length));
                to.Flush(flushToDisk: true);
            }
            File.Move(newApk, apk, overwrite: true);
            if (File.Exists(newPlan)) File.Move(newPlan, plan, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ModException)
        {
            try { Recover(folder); } catch (ModException) { }   // tried again at the next start
            if (e is ModException) throw;
            throw new ModException($"The game’s file can’t be changed: {e.Message} If Venture is open, close it and try again.", e);
        }
    }

    // ---- The end of a zip: its table of contents

    /// <param name="Start">Where the table began, which is where the rest of the original file ends.</param>
    /// <param name="Tail">The table and everything after it.</param>
    sealed record Untouched(long Start, byte[] Tail, byte[] Sha);

    static Untouched Original(FileStream apk, out bool had)
    {
        using var zip = new ZipArchive(apk, ZipArchiveMode.Read, leaveOpen: true);
        had = zip.GetEntry(Undo) != null;
        if (had)
        {
            using var from = zip.GetEntry(Undo)!.Open();
            using var to = new MemoryStream();
            from.CopyTo(to);
            var undo = to.ToArray();
            if (undo.Length < 8 + Hash + 22) throw new ModException("The loader in this copy is damaged. Download the game again in Venture.");
            return new Untouched(BinaryPrimitives.ReadInt64LittleEndian(undo), undo[(8 + Hash)..], undo[8..(8 + Hash)]);
        }
        var last = new byte[(int)Math.Min(apk.Length, 22 + ushort.MaxValue)];
        apk.Position = apk.Length - last.Length;
        apk.ReadExactly(last);
        var at = last.AsSpan().LastIndexOf("PK\x05\x06"u8);
        if (at < 0) throw new ModException("The game’s file isn’t a proper .apk.");
        var start = (long)U32(last, at + 16);
        var tail = new byte[apk.Length - start];
        apk.Position = start;
        apk.ReadExactly(tail);
        return new Untouched(start, tail, []);
    }

    sealed record Line(int At, int Length, long Offset, int Method, uint Crc, int Packed, int Size);

    sealed class End
    {
        readonly Dictionary<string, Line> _lines = [];
        public int At { get; }
        public int Count => _lines.Count;

        public End(byte[] tail, long start)
        {
            At = tail.AsSpan().LastIndexOf("PK\x05\x06"u8);
            for (var i = 0; i < At;)
            {
                if (i + 46 > At || U32(tail, i) != 0x02014b50) throw new ModException("The game’s file has something in it that Holster doesn’t know.");
                int name = U16(tail, i + 28), length = 46 + name + U16(tail, i + 30) + U16(tail, i + 32);
                _lines.Add(Encoding.UTF8.GetString(tail, i + 46, name),
                    new Line(i, length, U32(tail, i + 42), U16(tail, i + 10), U32(tail, i + 16), (int)U32(tail, i + 20), (int)U32(tail, i + 24)));
                i += length;
            }
            if (U16(tail, At + 10) != Count || U32(tail, At + 16) != start) throw new ModException("The game’s file has something in it that Holster doesn’t know.");
        }

        public Line? Find(string name) => _lines.GetValueOrDefault(name);
    }

    /// <summary>Writes a file into the zip and gives its line for the table.</summary>
    static byte[] Entry(FileStream to, string name, byte[] packed, int method, uint crc, int size, byte[] time)
    {
        var offset = (uint)to.Position;
        var line = new byte[46 + name.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(line, 0x02014b50);
        line[4] = line[6] = 20;   // zip 2.0
        line[10] = (byte)method;
        time.CopyTo(line, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(line.AsSpan(16), crc);
        BinaryPrimitives.WriteInt32LittleEndian(line.AsSpan(20), packed.Length);
        BinaryPrimitives.WriteInt32LittleEndian(line.AsSpan(24), size);
        line[28] = (byte)name.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(line.AsSpan(42), offset);
        Encoding.ASCII.GetBytes(name).CopyTo(line, 46);

        to.Write("PK\x03\x04"u8);
        to.Write(line, 6, 26);   // the same fields, in the same order
        to.Write(line, 46, name.Length);
        to.Write(packed);
        return line;
    }

    /// <summary>Android's signature block, which ends right before the table. Empty if there is none.</summary>
    static byte[] Signature(FileStream apk, long table)
    {
        var foot = new byte[24];
        if (table < 32) return [];
        apk.Position = table - 24;
        apk.ReadExactly(foot);
        var length = BinaryPrimitives.ReadInt64LittleEndian(foot) + 8;
        if (!foot.AsSpan(8).SequenceEqual("APK Sig Block 42"u8) || length < 32 || length > Math.Min(table, 1 << 24)) return [];
        var block = new byte[length];
        apk.Position = table - length;
        apk.ReadExactly(block);
        return block;
    }

    static int U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));
    static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    static byte[] Pack(byte[] content)
    {
        using var to = new MemoryStream();
        using (var pack = new DeflateStream(to, CompressionLevel.SmallestSize)) pack.Write(content);
        return to.ToArray();
    }

    static uint Crc(byte[] content)
    {
        var crc = uint.MaxValue;
        foreach (var b in content)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }

    static void Copy(FileStream from, FileStream to, long bytes)
    {
        var buffer = new byte[1 << 20];
        from.Position = 0;
        for (int n; bytes > 0; bytes -= n)
        {
            n = from.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
            if (n == 0) throw new InvalidDataException("It is shorter than it should be.");
            to.Write(buffer, 0, n);
        }
    }

    static byte[] Sha(FileStream file, long bytes)
    {
        file.Position = 0;
        var sha = SHA256.HashData(file);
        file.Position = bytes;
        return sha;
    }

    // ---- Venture's plan

    /// <summary>Where plan.json has the size of the game's file. Only the number is replaced, so the rest stays as Venture wrote it.</summary>
    static (int At, int Length, long Size)? SizeIn(byte[] plan)
    {
        try
        {
            var json = new Utf8JsonReader(plan);
            string? name = null;
            (int, int, long)? size = null;
            while (json.Read())
            {
                if (json.TokenType == JsonTokenType.StartObject && json.CurrentDepth == 2) (name, size) = (null, null);
                if (json.TokenType == JsonTokenType.EndObject && json.CurrentDepth == 2 && name == ModFolder.Package + ".apk") return size;
                if (json.TokenType != JsonTokenType.PropertyName || json.CurrentDepth != 3) continue;
                var property = json.GetString();
                json.Read();
                if (property == "name" && json.TokenType == JsonTokenType.String) name = json.GetString();
                if (property == "size" && json.TokenType == JsonTokenType.Number) size = ((int)json.TokenStartIndex, json.ValueSpan.Length, json.GetInt64());
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException) { }
        return null;
    }
}
