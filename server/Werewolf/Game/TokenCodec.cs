using System.Security.Cryptography;
using Werewolf.User;

namespace Werewolf.Game;

/// <summary>
/// Creates and verifies the signed tokens the game hands out (guest id, user token, lobby token).
/// A token is the payload followed by its RSA signature (SHA256, PKCS#1), encoded as base64url
/// without padding. Decoding never throws: a malformed or manipulated token gives <c>null</c>.
/// </summary>
public sealed class TokenCodec(RSA rsa)
{
    /// <summary>Payload length of a guest id token (the user id).</summary>
    public const int GuestIdLength = 12;
    /// <summary>Payload length of a user token (game id + user id).</summary>
    public const int UserTokenLength = 16;
    /// <summary>Payload length of a lobby token (game id).</summary>
    public const int LobbyTokenLength = 4;

    public string EncodeGuestId(UserId id)
    {
        ReadOnlySpan<byte> b = id.Id.ToByteArray(); // 12 B
        return Base64UrlEncode(Sign(b).Span);
    }

    public UserId? DecodeGuestId(string? token)
    {
        var bytes = DecodeVerified(token, GuestIdLength);
        return bytes is null ? null : new UserId(bytes.Value.Span);
    }

    public string EncodeUserToken(int gameId, UserId userId)
    {
        Span<byte> rb = stackalloc byte[UserTokenLength];
        _ = BitConverter.TryWriteBytes(rb[0..4], gameId);
        userId.Id.ToByteArray().CopyTo(rb[4..16]);
        return Base64UrlEncode(Sign(rb).Span);
    }

    public (int gameId, UserId userId)? DecodeUserToken(string? token)
    {
        var bytes = DecodeVerified(token, UserTokenLength);
        if (bytes is null)
            return null;
        var span = bytes.Value.Span;
        return (BitConverter.ToInt32(span[0..4]), new UserId(span[4..16]));
    }

    public string EncodeLobbyToken(int gameId)
    {
        ReadOnlySpan<byte> b = BitConverter.GetBytes(gameId); // 4 B
        return Base64UrlEncode(Sign(b).Span);
    }

    public int? DecodeLobbyToken(string? token)
    {
        var bytes = DecodeVerified(token, LobbyTokenLength);
        return bytes is null ? null : BitConverter.ToInt32(bytes.Value.Span);
    }

    /// <summary>
    /// Decodes the token and verifies its signature. Returns the payload (the first
    /// <paramref name="dataLength"/> bytes) or <c>null</c> if the token is malformed or the
    /// signature doesn't match.
    /// </summary>
    private ReadOnlyMemory<byte>? DecodeVerified(string? token, int dataLength)
    {
        if (token is null)
            return null;
        var bytes = Base64UrlDecode(token);
        if (bytes is null || !Verify(bytes.Value.Span, dataLength))
            return null;
        return bytes.Value[..dataLength];
    }

    /// <summary>
    /// Sign the data to verify the origin. The signature will be appended to the data. This
    /// will add 300-400 bytes to it.
    /// </summary>
    private ReadOnlyMemory<byte> Sign(ReadOnlySpan<byte> data)
    {
        Span<byte> signature = rsa.SignData(
            data.ToArray(),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1
        );
        Memory<byte> full = new byte[data.Length + signature.Length];
        data.CopyTo(full.Span[..data.Length]);
        signature.CopyTo(full.Span[data.Length..]);
        return full;
    }

    /// <summary>
    /// Verify if this instance was the author of the data and no manipulation was done. The
    /// original data length is required to extract the signature from it. Data that is too
    /// short to contain a signature is rejected.
    /// </summary>
    private bool Verify(ReadOnlySpan<byte> data, int dataLength)
    {
        if (data.Length <= dataLength)
            return false;
        try
        {
            return rsa.VerifyData(
                data[..dataLength],
                data[dataLength..],
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1
            );
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public static string Base64UrlEncode(ReadOnlySpan<byte> buffer)
    {
        var sb = new System.Text.StringBuilder(Convert.ToBase64String(buffer));
        _ = sb.Replace('+', '-');
        _ = sb.Replace('/', '_');
        var right = sb.Length;
        for (; right > 0; right--)
            if (sb[right - 1] != '=')
                break;
        if (right < sb.Length)
            _ = sb.Remove(right, sb.Length - right);
        return sb.ToString();
    }

    public static ReadOnlyMemory<byte>? Base64UrlDecode(string source)
    {
        var sb = new System.Text.StringBuilder(source);
        _ = sb.Replace('-', '+');
        _ = sb.Replace('_', '/');
        var pad = 4 - (sb.Length & 0x03);
        if (pad < 4)
            _ = sb.Append('=', pad);
        Memory<byte> buffer = new byte[(sb.Length >> 2) * 3];
        if (!Convert.TryFromBase64String(sb.ToString(), buffer.Span, out int bytesWritten))
            return null;
        return buffer[..bytesWritten];
    }
}
