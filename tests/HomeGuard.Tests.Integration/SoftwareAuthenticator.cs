using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HomeGuard.Tests.Integration;

/// <summary>
/// A passkey in software. Like a real one it keeps the user handle it was given at
/// registration and returns it at sign-in, and it answers in the exact JSON shape
/// homeguard-auth.js sends.
/// </summary>
internal sealed class SoftwareAuthenticator(string rpId, string origin) : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _credentialId = RandomNumberGenerator.GetBytes(32);
    private string _userHandle = "";

    public void Dispose() => _key.Dispose();

    public object Register(JsonElement options)
    {
        _userHandle = options.GetProperty("user").GetProperty("id").GetString()!;

        // flags: user present + verified + attested credential data; zero AAGUID
        byte[] authData =
        [
            .. AuthenticatorData(0x45), .. new byte[16],
            0, (byte)_credentialId.Length, .. _credentialId, .. CosePublicKey(),
        ];

        var cbor = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cbor.WriteStartMap(3);
        cbor.WriteTextString("fmt");
        cbor.WriteTextString("none");
        cbor.WriteTextString("attStmt");
        cbor.WriteStartMap(0);
        cbor.WriteEndMap();
        cbor.WriteTextString("authData");
        cbor.WriteByteString(authData);
        cbor.WriteEndMap();

        return new
        {
            id = Encode(_credentialId),
            rawId = Encode(_credentialId),
            type = "public-key",
            response = new
            {
                attestationObject = Encode(cbor.Encode()),
                clientDataJSON = Encode(ClientData("webauthn.create", options)),
            },
            extensions = new { },
        };
    }

    public object SignIn(JsonElement options)
    {
        var clientData = ClientData("webauthn.get", options);
        var authData = AuthenticatorData(0x05);
        var signature = _key.SignData(
            [.. authData, .. SHA256.HashData(clientData)],
            HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return new
        {
            id = Encode(_credentialId),
            rawId = Encode(_credentialId),
            type = "public-key",
            response = new
            {
                authenticatorData = Encode(authData),
                clientDataJSON = Encode(clientData),
                signature = Encode(signature),
                userHandle = _userHandle,
            },
        };
    }

    private byte[] AuthenticatorData(byte flags)
        => [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, 0, 0, 0, 0];

    private byte[] ClientData(string type, JsonElement options)
        => JsonSerializer.SerializeToUtf8Bytes(new
        {
            type,
            challenge = options.GetProperty("challenge").GetString(),
            origin,
        });

    private byte[] CosePublicKey()
    {
        var q = _key.ExportParameters(false).Q;
        var cbor = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cbor.WriteStartMap(5);
        cbor.WriteInt32(1); cbor.WriteInt32(2);     // kty: EC2
        cbor.WriteInt32(3); cbor.WriteInt32(-7);    // alg: ES256
        cbor.WriteInt32(-1); cbor.WriteInt32(1);    // crv: P-256
        cbor.WriteInt32(-2); cbor.WriteByteString(q.X!);
        cbor.WriteInt32(-3); cbor.WriteByteString(q.Y!);
        cbor.WriteEndMap();
        return cbor.Encode();
    }

    private static string Encode(byte[] data)
        => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
