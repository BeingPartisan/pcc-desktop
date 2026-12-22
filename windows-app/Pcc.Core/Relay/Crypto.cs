// The exact sums Electron PCC and the phone use, so all three understand each other.
// Tested byte for byte against Node's crypto (Pcc.Tests/CompatTests.cs).
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Pcc.Core.Relay;

public static partial class SyncCrypto
{
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // no 0/O or 1/I to mix up
    [GeneratedRegex(@"^SYNC(-[A-HJ-NP-Z2-9]{4}){6}$")] private static partial Regex CodePattern();

    static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
    static string Hex(string s, int n) => Convert.ToHexStringLower(SHA256.HashData(U(s)))[..n];

    public static string Topic(string code) => "pccsync" + Hex(code + "|topic", 24);
    public static string ProfileId(string code) => Hex(code + "|profile", 20);
    public static string ReadTopic(string code) => "pccread" + Hex(code + "|read", 24);
    /// <summary>Send to phone: notes about files for your phones (and the files themselves, up to 2 MB).</summary>
    public static string FilesTopic(string code) => "pccfile" + Hex(code + "|files", 24);
    public static byte[] Key(string code) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, U(code), 32, U("pcc-sync-salt"), U("pcc-sync-key"));

    public static string NewCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        var chars = new string(bytes.Select(b => Alphabet[b % Alphabet.Length]).ToArray());
        return "SYNC-" + string.Join('-', Enumerable.Range(0, 6).Select(i => chars.Substring(i * 4, 4)));
    }

    /// <summary>Tidies what someone typed; null if it isn't a sync code.</summary>
    public static string? Normalize(string typed)
    {
        var clean = Regex.Replace((typed ?? "").ToUpperInvariant(), @"\s+", "");
        if (clean.StartsWith("SYNC") && !clean.StartsWith("SYNC-")) clean = "SYNC-" + clean[4..];
        return CodePattern().IsMatch(clean) ? clean : null;
    }

    /// <summary>JSON -> raw deflate -> AES-256-GCM (IV first, tag last) -> base64url.</summary>
    public static string Seal(byte[] key, string json)
    {
        var plain = Deflate(U(json));
        var iv = RandomNumberGenerator.GetBytes(12);
        var outp = new byte[12 + plain.Length + 16];
        iv.CopyTo(outp, 0);
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(iv, plain, outp.AsSpan(12, plain.Length), outp.AsSpan(12 + plain.Length, 16));
        return System.Buffers.Text.Base64Url.EncodeToString(outp);
    }

    /// <summary>Raw bytes (a file) -> AES-256-GCM, IV first and tag last; no deflate (photos and PDFs don't shrink).</summary>
    public static byte[] SealBytes(byte[] key, ReadOnlySpan<byte> data)
    {
        var iv = RandomNumberGenerator.GetBytes(12);
        var outp = new byte[12 + data.Length + 16];
        iv.CopyTo(outp, 0);
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(iv, data, outp.AsSpan(12, data.Length), outp.AsSpan(12 + data.Length, 16));
        return outp;
    }

    public static byte[] OpenBytes(byte[] key, byte[] raw)
    {
        if (raw.Length < 28) throw new CryptographicException("too short");
        var plain = new byte[raw.Length - 28];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(12, plain.Length), raw.AsSpan(raw.Length - 16), plain);
        return plain;
    }

    public static string Open(byte[] key, string text)
    {
        var raw = System.Buffers.Text.Base64Url.DecodeFromChars(text);
        if (raw.Length < 28) throw new CryptographicException("too short");
        var plain = new byte[raw.Length - 28];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(12, plain.Length), raw.AsSpan(raw.Length - 16), plain);
        return Encoding.UTF8.GetString(Inflate(plain, 1 << 24));
    }

    public static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    public static byte[] Inflate(byte[] data, int max)
    {
        using var z = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = z.Read(buf)) > 0) { ms.Write(buf, 0, n); if (ms.Length > max) throw new InvalidDataException("too big"); }
        return ms.ToArray();
    }
}

/// <summary>Ed25519 (signed announcements and feedback confirmations) and X25519 (sealed feedback).</summary>
public static class Keys
{
    // DER prefixes Node uses for 32-byte keys: SubjectPublicKeyInfo and PKCS#8.
    static readonly byte[] Ed25519Spki = Convert.FromHexString("302a300506032b6570032100");
    static readonly byte[] X25519Spki = Convert.FromHexString("302a300506032b656e032100");
    static readonly byte[] Ed25519Pkcs8 = Convert.FromHexString("302e020100300506032b657004220420");
    static readonly byte[] X25519Pkcs8 = Convert.FromHexString("302e020100300506032b656e04220420");

    static byte[] Strip(byte[] der, byte[] prefix)
    {
        if (der.Length != prefix.Length + 32 || !der.AsSpan(0, prefix.Length).SequenceEqual(prefix)) throw new CryptographicException("not the expected kind of key");
        return der[prefix.Length..];
    }
    static byte[] FromPem(string pem)
    {
        var body = Regex.Replace(pem, @"-----[^-]+-----|\s", "");
        return Convert.FromBase64String(body);
    }

    public static bool Verify(string publicSpkiBase64, byte[] message, string signatureBase64)
    {
        try
        {
            var pub = new Ed25519PublicKeyParameters(Strip(Convert.FromBase64String(publicSpkiBase64), Ed25519Spki));
            var v = new Ed25519Signer();
            v.Init(false, pub);
            v.BlockUpdate(message, 0, message.Length);
            return v.VerifySignature(Convert.FromBase64String(signatureBase64));
        }
        catch { return false; }
    }

    public static string Sign(string privatePem, byte[] message)
    {
        var key = new Ed25519PrivateKeyParameters(Strip(FromPem(privatePem), Ed25519Pkcs8));
        var s = new Ed25519Signer();
        s.Init(true, key);
        s.BlockUpdate(message, 0, message.Length);
        return Convert.ToBase64String(s.GenerateSignature());
    }

    /// <summary>A fresh one-time X25519 pair: (private raw, public SPKI DER).</summary>
    public static (X25519PrivateKeyParameters priv, byte[] spki) NewX25519()
    {
        var priv = new X25519PrivateKeyParameters(new SecureRandom());
        return (priv, [.. X25519Spki, .. priv.GeneratePublicKey().GetEncoded()]);
    }

    public static byte[] Agree(X25519PrivateKeyParameters priv, byte[] otherSpki)
    {
        var pub = new X25519PublicKeyParameters(Strip(otherSpki, X25519Spki));
        var a = new X25519Agreement();
        a.Init(priv);
        var secret = new byte[32];
        a.CalculateAgreement(pub, secret, 0);
        return secret;
    }

    public static X25519PrivateKeyParameters X25519FromPem(string pem) => new(Strip(FromPem(pem), X25519Pkcs8));
}

/// <summary>Feedback reports: sealed so only the developer's key can open them.</summary>
public static class FeedbackCrypto
{
    static byte[] KeyFrom(byte[] secret) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, Array.Empty<byte>(), Encoding.UTF8.GetBytes("pcc-feedback"));

    /// <summary>{ v, fb, id, e, n, c, g } for a report, sealed to the recipient's X25519 public key.</summary>
    public static Dictionary<string, object> Seal(string recipientSpkiBase64, string id, string reportJson)
    {
        var (priv, spki) = Keys.NewX25519();
        var key = KeyFrom(Keys.Agree(priv, Convert.FromBase64String(recipientSpkiBase64)));
        var plain = SyncCrypto.Deflate(Encoding.UTF8.GetBytes(reportJson));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var c = new byte[plain.Length];
        var tag = new byte[16];
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(nonce, plain, c, tag);
        return new() { ["v"] = 1, ["fb"] = 1, ["id"] = id, ["e"] = Convert.ToBase64String(spki), ["n"] = Convert.ToBase64String(nonce), ["c"] = Convert.ToBase64String(c), ["g"] = Convert.ToBase64String(tag) };
    }

    public static string Open(string privatePem, JsonElement p)
    {
        string S(string n) => p.GetProperty(n).GetString() ?? "";
        var key = KeyFrom(Keys.Agree(Keys.X25519FromPem(privatePem), Convert.FromBase64String(S("e"))));
        var c = Convert.FromBase64String(S("c"));
        var plain = new byte[c.Length];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(Convert.FromBase64String(S("n")), c, Convert.FromBase64String(S("g")), plain);
        return Encoding.UTF8.GetString(SyncCrypto.Inflate(plain, 64 * 1024));
    }
}
