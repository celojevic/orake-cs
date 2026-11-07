using System.Security.Cryptography;

namespace Orake.MainServer.Admin;

/// <summary>
/// Generates 9-character codes from letters A-Y and digits 0-9, like the original code editor,
/// but using a cryptographic RNG so codes can't be predicted.
/// </summary>
public static class RedeemCodeGenerator
{
    public const int Length = 9;

    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXY";
    private const string Digits = "0123456789";

    public static string Generate()
    {
        Span<char> code = stackalloc char[Length];
        for (var i = 0; i < code.Length; i++)
        {
            var alphabet = RandomNumberGenerator.GetInt32(2) == 0 ? Letters : Digits;
            code[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(code);
    }
}
