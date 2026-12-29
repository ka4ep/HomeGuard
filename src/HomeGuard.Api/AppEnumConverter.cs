using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeGuard.Api;

/// <summary>
/// Enums travel as strings ("Vehicle", "Completed") — except the Fido2 library's own.
/// <para>
/// A converter registered in the options wins over a [JsonConverter] on the enum type, so a
/// plain <see cref="JsonStringEnumConverter"/> replaces the WebAuthn wire format:
/// "public-key" becomes "PublicKey" and the algorithm id -7 becomes "ES256". Browsers do not
/// understand the former and the server then rejects what they send back.
/// </para>
/// </summary>
internal sealed class AppEnumConverter : JsonConverterFactory
{
    private static readonly JsonStringEnumConverter Inner = new();

    public override bool CanConvert(Type typeToConvert)
        => typeToConvert.IsEnum
           && typeToConvert.Namespace?.StartsWith("Fido2NetLib", StringComparison.Ordinal) != true;

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => Inner.CreateConverter(typeToConvert, options);
}
