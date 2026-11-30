using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader.Core.Vlm.Anthropic;
using RailReader.Core.Vlm.OpenAI;

namespace RailReader2.Services;

/// <summary>
/// Picks the vision-model client for the configured <see cref="VlmProvider"/>. Core only carries the
/// provider; each host wires the clients it ships (the CLI has its own copy in <c>Commands/Shared.cs</c>).
/// </summary>
internal static class VlmClients
{
    public static IVlmService Create(VlmProvider provider) => provider switch
    {
        VlmProvider.Anthropic => new AnthropicVlmClient(),
        _ => new OpenAIVlmClient(),
    };

    /// <summary>The endpoint the app's config describes, provider included.</summary>
    public static VlmEndpointConfig EndpointFrom(AppConfig config) =>
        new(config.VlmEndpoint, config.VlmModel, config.VlmApiKey) { Provider = config.VlmProvider };
}
