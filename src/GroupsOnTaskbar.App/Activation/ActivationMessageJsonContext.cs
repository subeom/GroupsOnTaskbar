using System.Text.Json.Serialization;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.App.Activation;

[JsonSerializable(typeof(ActivationRequest))]
[JsonSerializable(typeof(ActivationResponse))]
internal sealed partial class ActivationMessageJsonContext : JsonSerializerContext
{
}
