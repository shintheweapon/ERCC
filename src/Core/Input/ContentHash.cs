using System.Security.Cryptography;

namespace ERConventionChecker.Core.Input;

/// <summary>The hash that tells whether a file's bytes changed between its check and its fix.</summary>
public static class ContentHash
{
    /// <summary>The SHA-256 of the bytes, as upper-case hex.</summary>
    public static string Of(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
