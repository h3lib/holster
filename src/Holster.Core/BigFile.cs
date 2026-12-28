using System.Security.Cryptography;

namespace Holster;

/// <summary>Reads files in pieces: a mod can be close to a gigabyte, and the window looks at all of them each time it gets the focus.</summary>
static class BigFile
{
    public static byte[] Hash(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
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
        }
    }

    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, FileOptions.SequentialScan);
}
