// Classes that stand in for framework statics inside the shared code. All shared code lives in namespaces under
// Orake, and C# looks up a name in the enclosing namespaces before the imported ones, so in this build
// `Math.Clamp(...)` in Orake.GameServer.World binds to Orake.Math below instead of System.Math. They exist because
// .NET Framework 4.5 lacks some members (Math.Clamp, Random.Shared, Environment.TickCount64) and the Player.IO code
// checker rejects others (System.IO.File, Path, Directory): those here are never called in a room.

using System.Diagnostics;

namespace Orake
{
    public static class Math
    {
        public const double PI = System.Math.PI;

        public static int Abs(int value) => System.Math.Abs(value);

        public static long Abs(long value) => System.Math.Abs(value);

        public static short Abs(short value) => System.Math.Abs(value);

        public static float Abs(float value) => System.Math.Abs(value);

        public static double Abs(double value) => System.Math.Abs(value);

        public static byte Max(byte a, byte b) => System.Math.Max(a, b);

        public static short Max(short a, short b) => System.Math.Max(a, b);

        public static int Max(int a, int b) => System.Math.Max(a, b);

        public static long Max(long a, long b) => System.Math.Max(a, b);

        public static float Max(float a, float b) => System.Math.Max(a, b);

        public static double Max(double a, double b) => System.Math.Max(a, b);

        public static byte Min(byte a, byte b) => System.Math.Min(a, b);

        public static short Min(short a, short b) => System.Math.Min(a, b);

        public static int Min(int a, int b) => System.Math.Min(a, b);

        public static long Min(long a, long b) => System.Math.Min(a, b);

        public static float Min(float a, float b) => System.Math.Min(a, b);

        public static double Min(double a, double b) => System.Math.Min(a, b);

        public static byte Clamp(byte value, byte min, byte max) => value < min ? min : value > max ? max : value;

        public static short Clamp(short value, short min, short max) => value < min ? min : value > max ? max : value;

        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        public static long Clamp(long value, long min, long max) => value < min ? min : value > max ? max : value;

        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

        public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;

        public static double Floor(double value) => System.Math.Floor(value);

        public static double Ceiling(double value) => System.Math.Ceiling(value);

        public static double Round(double value) => System.Math.Round(value);

        public static double Round(double value, int digits) => System.Math.Round(value, digits);

        public static double Round(double value, MidpointRounding mode) => System.Math.Round(value, mode);

        public static double Round(double value, int digits, MidpointRounding mode) => System.Math.Round(value, digits, mode);

        public static decimal Round(decimal value) => System.Math.Round(value);

        public static decimal Round(decimal value, MidpointRounding mode) => System.Math.Round(value, mode);

        public static double Truncate(double value) => System.Math.Truncate(value);

        public static double Pow(double x, double y) => System.Math.Pow(x, y);

        public static double Sqrt(double value) => System.Math.Sqrt(value);

        public static double Atan(double value) => System.Math.Atan(value);

        public static double Atan2(double y, double x) => System.Math.Atan2(y, x);

        public static int Sign(int value) => System.Math.Sign(value);

        public static int Sign(double value) => System.Math.Sign(value);
    }

    /// <summary>
    /// Random numbers from <see cref="Guid.NewGuid"/>, which draws on the system's cryptographic source: a room can't
    /// keep a shared generator in a static field, and a <c>new System.Random()</c> per call would repeat its
    /// time-based seed many times in the same millisecond.
    /// </summary>
    public class Random
    {
        public static Random Shared => new();

        public virtual double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

        public virtual int Next() => (int)(NextUInt64() >> 33);

        public virtual int Next(int maxValue)
        {
            if (maxValue < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxValue));
            }

            return maxValue == 0 ? 0 : (int)(NextUInt64() % (ulong)maxValue);
        }

        public virtual int Next(int minValue, int maxValue)
        {
            if (minValue > maxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(minValue));
            }

            var range = (ulong)((long)maxValue - minValue);
            return range == 0 ? minValue : (int)((long)minValue + (long)(NextUInt64() % range));
        }

        public virtual void NextBytes(byte[] buffer)
        {
            for (var i = 0; i < buffer.Length; i += 16)
            {
                var bytes = Guid.NewGuid().ToByteArray();
                System.Array.Copy(bytes, 0, buffer, i, System.Math.Min(16, buffer.Length - i));
            }
        }

        private static ulong NextUInt64()
        {
            // A version 4 GUID has 122 random bits; bytes 0-5 and 8-9 are fully random.
            var b = Guid.NewGuid().ToByteArray();
            return b[0] | ((ulong)b[1] << 8) | ((ulong)b[2] << 16) | ((ulong)b[3] << 24) | ((ulong)b[4] << 32)
                | ((ulong)b[5] << 40) | ((ulong)b[8] << 48) | ((ulong)b[9] << 56);
        }
    }

    public static class Environment
    {
        public static long TickCount64 => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

        public static string NewLine => "\r\n";
    }

    public static class AppContext
    {
        public static string BaseDirectory => string.Empty;
    }

    /// <summary>Paths are plain keys in a room (see <c>BigDbFileSystem</c>), joined with '/'.</summary>
    public static class Path
    {
        public static char DirectorySeparatorChar => '/';

        public static string Combine(params string[] parts)
        {
            var result = string.Empty;
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part))
                {
                    continue;
                }

                result = result.Length == 0 || IsRooted(part) ? part : result.TrimEnd('/', '\\') + "/" + part;
            }

            return result;
        }

        public static string Combine(string a, string b) => Combine(new[] { a, b });

        public static string Combine(string a, string b, string c) => Combine(new[] { a, b, c });

        public static string GetFullPath(string path) => path;

        public static string GetFullPath(string path, string basePath) => IsRooted(path) ? path : Combine(basePath, path);

        public static string? GetDirectoryName(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            var cut = path!.LastIndexOfAny(new[] { '/', '\\' });
            return cut < 0 ? string.Empty : path.Substring(0, cut);
        }

        public static string GetFileName(string path)
        {
            var cut = path.LastIndexOfAny(new[] { '/', '\\' });
            return cut < 0 ? path : path.Substring(cut + 1);
        }

        public static char[] GetInvalidFileNameChars() =>
            new[] { '"', '<', '>', '|', '\0', ':', '*', '?', '\\', '/' }.Concat(Enumerable.Range(1, 31).Select(c => (char)c)).ToArray();

        private static bool IsRooted(string path) => path.StartsWith("/") || (path.Length > 1 && path[1] == ':');
    }

    /// <summary>The disk is unavailable in a room: code that would use it is never reached there.</summary>
    public static class File
    {
        public static bool Exists(string path) => false;

        public static string ReadAllText(string path, System.Text.Encoding encoding) => throw new NotSupportedException("There is no disk in a Player.IO room.");

        public static void WriteAllText(string path, string text, System.Text.Encoding encoding) => throw new NotSupportedException("There is no disk in a Player.IO room.");
    }

    public static class Directory
    {
        public static void CreateDirectory(string path) => throw new NotSupportedException("There is no disk in a Player.IO room.");
    }
}

namespace System.IO
{
    /// <summary>The checker rejects mscorlib's; this one takes its place in this assembly.</summary>
    public class InvalidDataException : Exception
    {
        public InvalidDataException()
        {
        }

        public InvalidDataException(string message)
            : base(message)
        {
        }

        public InvalidDataException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
