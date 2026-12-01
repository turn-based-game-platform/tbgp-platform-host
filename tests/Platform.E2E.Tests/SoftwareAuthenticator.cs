using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A passkey authenticator in software — the device's and the browser's part of a WebAuthn ceremony, played by the test:
/// it makes an ES256 key for the options the service gives (attestation "none", the person verified) and signs in with it,
/// answering as <c>navigator.credentials.create()</c> and <c>get()</c> would, serialized as a browser serializes them. The
/// service's part is real.
/// </summary>
public sealed class SoftwareAuthenticator : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte AttestedCredentialData = 0x40;

    private readonly ECDsa _key;
    private readonly bool _countsSignatures;

    /// <summary>How many times the key signed — growing with every sign-in, as the service checks; zero if it counts none.</summary>
    private uint _signCount;

    /// <summary>A new key, counting its signatures as a device does.</summary>
    public SoftwareAuthenticator()
        : this(ECDsa.Create(ECCurve.NamedCurves.nistP256), RandomNumberGenerator.GetBytes(16), countsSignatures: true)
    {
    }

    /// <summary>
    /// A key kept from one run to the next — <paramref name="privateKey"/> (PKCS#8, P-256) under
    /// <paramref name="credentialId"/> — which counts no signature: a count kept nowhere between runs would fall behind the
    /// service's, which refuses a key whose count goes back as a clone; a count of zero says the key keeps none.
    /// </summary>
    public SoftwareAuthenticator(byte[] privateKey, byte[] credentialId)
        : this(Imported(privateKey), credentialId, countsSignatures: false)
    {
    }

    private SoftwareAuthenticator(ECDsa key, byte[] credentialId, bool countsSignatures)
    {
        _key = key;
        CredentialId = credentialId;
        _countsSignatures = countsSignatures;
    }

    /// <summary>The key's credential id.</summary>
    public byte[] CredentialId { get; }

    /// <summary>The key's id as the service names it — base64url.</summary>
    public string Id => Base64Url.EncodeToString(CredentialId);

    /// <summary>
    /// What <c>navigator.credentials.create()</c> returns for <paramref name="optionsJson"/> (the service's creation
    /// options), as JSON, made on a page of <paramref name="origin"/>.
    /// </summary>
    public string Create(string optionsJson, string origin)
    {
        var options = JsonNode.Parse(optionsJson)!;
        var clientData = ClientData("webauthn.create", options["challenge"]!.GetValue<string>(), origin);
        var authenticatorData = AuthenticatorData(options["rp"]!["id"]!.GetValue<string>(), attested: true);

        // The attestation object, its keys in CTAP2's canonical order: "fmt", "attStmt", "authData".
        var attestation = new CborWriter(CborConformanceMode.Lax);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString("none");
        attestation.WriteTextString("attStmt");
        attestation.WriteStartMap(0);
        attestation.WriteEndMap();
        attestation.WriteTextString("authData");
        attestation.WriteByteString(authenticatorData);
        attestation.WriteEndMap();

        return JsonSerializer.Serialize(new
        {
            id = Id,
            rawId = Id,
            type = "public-key",
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                attestationObject = Base64Url.EncodeToString(attestation.Encode()),
                transports = new[] { "internal" }
            },
            clientExtensionResults = new { },
            authenticatorAttachment = "platform"
        });
    }

    /// <summary>
    /// What <c>navigator.credentials.get()</c> returns for <paramref name="optionsJson"/> (the service's request options),
    /// as JSON, signed on a page of <paramref name="origin"/> with this key — kept for the account
    /// <paramref name="accountId"/>, which the answer names (the key is found by the device, no address asked).
    /// </summary>
    public string Get(string optionsJson, string origin, Guid accountId)
    {
        var options = JsonNode.Parse(optionsJson)!;
        var clientData = ClientData("webauthn.get", options["challenge"]!.GetValue<string>(), origin);
        if (_countsSignatures)
        {
            _signCount++;
        }

        var authenticatorData = AuthenticatorData(options["rpId"]!.GetValue<string>(), attested: false);
        var signature = _key.SignData(
            [.. authenticatorData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return JsonSerializer.Serialize(new
        {
            id = Id,
            rawId = Id,
            type = "public-key",
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                authenticatorData = Base64Url.EncodeToString(authenticatorData),
                signature = Base64Url.EncodeToString(signature),
                userHandle = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(accountId.ToString()))
            },
            clientExtensionResults = new { },
            authenticatorAttachment = "platform"
        });
    }

    public void Dispose() => _key.Dispose();

    private static ECDsa Imported(byte[] privateKey)
    {
        var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(privateKey, out _);
        return key;
    }

    private static byte[] ClientData(string type, string challenge, string origin) =>
        JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin, crossOrigin = false });

    /// <summary>The authenticator data: the RP id's hash, the flags, the sign count and, for a new key, the key itself.</summary>
    private byte[] AuthenticatorData(string rpId, bool attested)
    {
        using var data = new MemoryStream();
        data.Write(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)));
        data.WriteByte((byte)(UserPresent | UserVerified | (attested ? AttestedCredentialData : 0)));
        Span<byte> signCount = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(signCount, _signCount);
        data.Write(signCount);
        if (attested)
        {
            data.Write(new byte[16]); // the AAGUID: none — the device stays unnamed
            Span<byte> idLength = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(idLength, (ushort)CredentialId.Length);
            data.Write(idLength);
            data.Write(CredentialId);
            data.Write(PublicKey());
        }

        return data.ToArray();
    }

    /// <summary>The public key as COSE: EC2, ES256, P-256 — its keys in CTAP2's canonical order.</summary>
    private byte[] PublicKey()
    {
        var point = _key.ExportParameters(includePrivateParameters: false).Q;
        var cose = new CborWriter(CborConformanceMode.Lax);
        cose.WriteStartMap(5);
        cose.WriteInt32(1);
        cose.WriteInt32(2);
        cose.WriteInt32(3);
        cose.WriteInt32(-7);
        cose.WriteInt32(-1);
        cose.WriteInt32(1);
        cose.WriteInt32(-2);
        cose.WriteByteString(point.X!);
        cose.WriteInt32(-3);
        cose.WriteByteString(point.Y!);
        cose.WriteEndMap();
        return cose.Encode();
    }
}
