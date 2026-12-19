using System.Text.Encodings.Web;
using System.Text.Json;

namespace Orfen;

// JSON embedded in a message is itself model-visible text. The HTTP serializer
// still performs the normal escaping required for the outer JSON envelope.
internal static class ModelContextJson
{
    static readonly JsonSerializerOptions Options=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static string Serialize(object value)=>JsonSerializer.Serialize(value,Options);
}
