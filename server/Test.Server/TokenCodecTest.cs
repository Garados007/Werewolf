using System.Security.Cryptography;
using MongoDB.Bson;
using Werewolf.Game;
using Werewolf.User;

namespace Test.Server;

[TestClass]
public class TokenCodecTest
{
    private static readonly RSA rsa = RSA.Create(2048);
    private static readonly TokenCodec codec = new(rsa);
    private static readonly UserId user = new(ObjectId.GenerateNewId());

    private static string Encode(byte[] bytes) => TokenCodec.Base64UrlEncode(bytes);

    private static string Flip(string token, Func<int, int> index)
    {
        var bytes = TokenCodec.Base64UrlDecode(token)!.Value.ToArray();
        bytes[index(bytes.Length)] ^= 0x01;
        return Encode(bytes);
    }

    public static IEnumerable<object[]> MalformedTokens()
    {
        yield return [""];
        yield return ["A"]; // not valid base64
        yield return ["AA"]; // 1 B
        yield return ["AAA"]; // 2 B
        yield return ["AAAA"]; // 3 B
        yield return [Encode(new byte[4])];
        yield return [Encode(new byte[5])];
        yield return [Encode(new byte[12])];
        yield return [Encode(new byte[13])];
        yield return [Encode(new byte[16])];
        yield return [Encode(new byte[17])];
        yield return [Encode(new byte[16 + 256])]; // right length, zero signature
        yield return [Encode(new byte[16 + 1000])]; // signature too long
        yield return ["!!!!"];
        yield return ["not a token at all"];
        yield return ["eyJhbGciOiJIUzI1NiJ9.e30.abc"]; // a JWT
    }

    [TestMethod]
    [DynamicData(nameof(MalformedTokens))]
    public void MalformedGuestToken(string token)
    {
        IsNull(codec.DecodeGuestId(token));
    }

    [TestMethod]
    [DynamicData(nameof(MalformedTokens))]
    public void MalformedUserToken(string token)
    {
        IsNull(codec.DecodeUserToken(token));
    }

    [TestMethod]
    [DynamicData(nameof(MalformedTokens))]
    public void MalformedLobbyToken(string token)
    {
        IsNull(codec.DecodeLobbyToken(token));
    }

    [TestMethod]
    public void NullToken()
    {
        IsNull(codec.DecodeGuestId(null));
        IsNull(codec.DecodeUserToken(null));
        IsNull(codec.DecodeLobbyToken(null));
    }

    [TestMethod]
    public void ValidTokensRoundTrip()
    {
        AreEqual(user, codec.DecodeGuestId(codec.EncodeGuestId(user)));
        AreEqual((42, user), codec.DecodeUserToken(codec.EncodeUserToken(42, user)));
        AreEqual(-7, codec.DecodeLobbyToken(codec.EncodeLobbyToken(-7)));
    }

    [TestMethod]
    public void FlippedSignatureByteIsRejected()
    {
        IsNull(codec.DecodeGuestId(Flip(codec.EncodeGuestId(user), n => n - 1)));
        IsNull(codec.DecodeUserToken(Flip(codec.EncodeUserToken(42, user), n => n - 1)));
        IsNull(codec.DecodeLobbyToken(Flip(codec.EncodeLobbyToken(42), n => n - 1)));
    }

    [TestMethod]
    public void FlippedPayloadByteIsRejected()
    {
        IsNull(codec.DecodeGuestId(Flip(codec.EncodeGuestId(user), _ => 0)));
        IsNull(codec.DecodeUserToken(Flip(codec.EncodeUserToken(42, user), _ => 0)));
        IsNull(codec.DecodeLobbyToken(Flip(codec.EncodeLobbyToken(42), _ => 0)));
    }

    [TestMethod]
    public void TruncatedTokenIsRejected()
    {
        var token = codec.EncodeUserToken(42, user);
        IsNull(codec.DecodeUserToken(token[..^4]));
    }

    [TestMethod]
    public void TokenOfOtherKeyIsRejected()
    {
        var other = new TokenCodec(RSA.Create(2048));
        IsNull(codec.DecodeGuestId(other.EncodeGuestId(user)));
    }

    [TestMethod]
    public void TokenTypesDontMix()
    {
        // a lobby token is too short to be a user token payload + signature of the right key
        IsNull(codec.DecodeUserToken(codec.EncodeLobbyToken(42)));
        IsNull(codec.DecodeLobbyToken(codec.EncodeGuestId(user)));
    }

    [TestMethod]
    public void TokenFormatIsUnchanged()
    {
        // tokens of running servers must stay valid: payload followed by the PKCS#1 SHA256
        // signature, base64url without padding
        var payload = new byte[16];
        BitConverter.GetBytes(42).CopyTo(payload, 0);
        user.Id.ToByteArray().CopyTo(payload, 4);
        var signature = rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var expected = Convert.ToBase64String([.. payload, .. signature])
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        AreEqual(expected, codec.EncodeUserToken(42, user));
        AreEqual((42, user), codec.DecodeUserToken(expected));
    }
}
