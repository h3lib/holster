using System.Security.Cryptography;

namespace Holster;

/// <summary>Reads files in pieces: a mod can be close to a gigabyte, and the window looks at all of them each time it gets the focus.</summary>
static class BigFile
{
    public static byte[] Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Hash(file, "Checking " + Path.GetFileName(path));
    }

    /// <summary>From where the stream is to its end.</summary>
    public static byte[] Hash(Stream file, string what)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        for (int n; (n = file.Read(buffer)) > 0;)
        {
            hash.AppendData(buffer, 0, n);
            if (file.Length > Big) Steps.Say(what, file.Position, file.Length);
        }
        return hash.GetHashAndReset();
    }

    /// <summary>Nobody has to wait for less.</summary>
    public const int Big = 8 << 20;

    /// <summary>Copies the next bytes. Gives how many there were.</summary>
    public static long Copy(Stream from, Stream to, long bytes, string what)
    {
        var buffer = new byte[1 << 20];
        long done = 0;
        for (int n; done < bytes && (n = from.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes - done))) > 0;)
        {
            to.Write(buffer, 0, n);
            done += n;
            if (bytes > Big) Steps.Say(what, done, bytes);
        }
        return done;
    }

    public static bool Same(string a, string b)
    {
        using var one = Open(a);
        using var two = Open(b);
        if (one.Length != two.Length) return false;
        byte[] x = new byte[1 << 16], y = new byte[1 << 16];
        while (true)
        {
            var n = one.ReadAtLeast(x, x.Length, throwOnEndOfStream: false);
            if (two.ReadAtLeast(y, y.Length, throwOnEndOfStream: false) != n || !x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) return false;
            if (n < x.Length) return true;
            if (one.Length > Big) Steps.Say("Checking " + Path.GetFileName(b), one.Position, one.Length);
        }
    }

    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, FileOptions.SequentialScan);
}
