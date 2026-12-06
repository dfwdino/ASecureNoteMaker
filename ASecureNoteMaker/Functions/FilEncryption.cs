using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// A key derived from a passphrase, plus the salt and iteration count it was derived with.
/// Held in memory instead of the passphrase so the passphrase string can be dropped right away.
/// </summary>
public sealed class NoteKey : IDisposable
{
    internal byte[] Key { get; }
    internal byte[] Salt { get; }
    internal int Iterations { get; }

    private NoteKey(byte[] key, byte[] salt, int iterations)
    {
        Key = key;
        Salt = salt;
        Iterations = iterations;
    }

    /// <summary>Derives a new key with a fresh random salt (used for new files and format upgrades).</summary>
    public static NoteKey Create(string passphrase) =>
        Derive(passphrase, RandomNumberGenerator.GetBytes(FilEncryption.SaltSize), FilEncryption.DefaultIterations);

    internal static NoteKey Derive(string passphrase, byte[] salt, int iterations)
    {
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, iterations, HashAlgorithmName.SHA256, FilEncryption.KeySize);
        return new NoteKey(key, salt, iterations);
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(Key);
}

/// <summary>
/// File format v1 (all integers little-endian):
///   magic "ASNM" (4) | version (1) | PBKDF2-SHA256 iterations (4) | salt (16) | nonce (12) | tag (16) | ciphertext
/// The header (everything before the tag) is authenticated as associated data, so any change to it is detected.
/// Files without the magic are legacy AES-CBC files (salt (16) | ciphertext) and are only ever read, never written.
/// </summary>
public static class FilEncryption
{
    public const int MinPassphraseLength = 12;
    public const string FileExtension = ".snote";

    internal const int SaltSize = 16;
    internal const int KeySize = 32;
    internal const int DefaultIterations = 600_000;

    private const int MinIterations = 100_000;
    private const int MaxIterations = 10_000_000;
    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 4 + 1 + 4 + SaltSize + NonceSize;
    private const int LegacyIterations = 100_000;

    private static ReadOnlySpan<byte> Magic => "ASNM"u8;

    public static Stream EncryptToStream(string text, NoteKey key)
    {
        byte[] plaintext = Encoding.UTF8.GetBytes(text);
        byte[] output = new byte[HeaderSize + TagSize + plaintext.Length];
        try
        {
            Span<byte> header = output.AsSpan(0, HeaderSize);
            Magic.CopyTo(header);
            header[4] = FormatVersion;
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(5, 4), key.Iterations);
            key.Salt.CopyTo(header.Slice(9, SaltSize));
            RandomNumberGenerator.Fill(header.Slice(9 + SaltSize, NonceSize));

            using var aes = new AesGcm(key.Key, TagSize);
            aes.Encrypt(
                header.Slice(9 + SaltSize, NonceSize),
                plaintext,
                output.AsSpan(HeaderSize + TagSize),
                output.AsSpan(HeaderSize, TagSize),
                header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        return new MemoryStream(output, writable: false);
    }

    /// <summary>
    /// Writes to a temporary file next to the target and then swaps it in, so a crash mid-write
    /// never leaves a truncated note behind.
    /// </summary>
    public static void WriteFileAtomically(string path, Stream content)
    {
        string tempPath = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                content.CopyTo(fs);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tempPath); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Decrypts a file. Returns the text, the key to use for future saves, and whether the file
    /// was in the legacy format (it is re-saved in the current format on the next save).
    /// </summary>
    public static (string Text, NoteKey Key, bool WasLegacy) DecryptFile(string inputFilePath, string passphrase)
    {
        byte[] data = File.ReadAllBytes(inputFilePath);

        if (data.Length >= Magic.Length && data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            var (text, key) = DecryptCurrent(data, passphrase);
            return (text, key, false);
        }

        string legacyText = DecryptLegacy(data, passphrase);
        return (legacyText, NoteKey.Create(passphrase), true);
    }

    private static (string Text, NoteKey Key) DecryptCurrent(byte[] data, string passphrase)
    {
        if (data.Length < HeaderSize + TagSize)
            throw new CryptographicException("The file is too short to be a valid note.");
        if (data[4] != FormatVersion)
            throw new CryptographicException($"Unsupported note format version {data[4]}.");

        ReadOnlySpan<byte> header = data.AsSpan(0, HeaderSize);
        int iterations = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(5, 4));
        if (iterations < MinIterations || iterations > MaxIterations)
            throw new CryptographicException("The file has an invalid key-derivation setting.");

        byte[] salt = header.Slice(9, SaltSize).ToArray();
        var key = NoteKey.Derive(passphrase, salt, iterations);
        byte[] plaintext = new byte[data.Length - HeaderSize - TagSize];
        try
        {
            using var aes = new AesGcm(key.Key, TagSize);
            // Throws AuthenticationTagMismatchException (a CryptographicException) for a wrong
            // passphrase or any modification of the file.
            aes.Decrypt(
                header.Slice(9 + SaltSize, NonceSize),
                data.AsSpan(HeaderSize + TagSize),
                data.AsSpan(HeaderSize, TagSize),
                plaintext,
                header);
            return (Encoding.UTF8.GetString(plaintext), key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static string DecryptLegacy(byte[] data, string passphrase)
    {
        if (data.Length < SaltSize + 16)
            throw new CryptographicException("The file is too short to be a valid note.");

        byte[] salt = data.AsSpan(0, SaltSize).ToArray();

        // Matches the original format: PBKDF2-HMAC-SHA1, key bytes followed by IV bytes from the same stream.
        byte[] keyAndIv = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, LegacyIterations, HashAlgorithmName.SHA1, KeySize + 16);
        byte[] key = keyAndIv.AsSpan(0, KeySize).ToArray();
        byte[] plaintext = [];
        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            plaintext = aes.DecryptCbc(data.AsSpan(SaltSize), keyAndIv.AsSpan(KeySize, 16), PaddingMode.PKCS7);
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyAndIv);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
