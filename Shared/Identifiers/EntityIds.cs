using System.Security.Cryptography;

namespace Shared.Identifiers;

public static class EntityIds
{
    private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
    public const int Length = 8;

    public static string Create()
    {
        Span<char> value = stackalloc char[Length];

        for (var index = 0; index < value.Length; index++)
        {
            value[index] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(value);
    }

    public static bool IsValid(string? value) => value is { Length: Length } &&
        value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'z');
}
