// Copyright (c) Microsoft. All rights reserved.

using Azure;
using Azure.AI.AgentServer.Core;
using Azure.AI.AgentServer.Responses;
using Azure.AI.AgentServer.Responses.Models;
using Azure.AI.Projects;
using Azure.Identity;
using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using DotNetEnv;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

Env.NoClobber().TraversePath().Load();

// The AgentHostBuilder reads the PORT environment variable for the Kestrel listen port
// (default 8088). In orchestrated environments the parent process may set PORT to a
// reserved value. Read AGENT_PORT from .env (not NoClobber-protected) and force-set
// PORT before CreateBuilder reads it, so the agent always uses the intended port.
var agentPort = int.TryParse(Environment.GetEnvironmentVariable("AGENT_PORT"), out var pp) ? pp : 8088;
Environment.SetEnvironmentVariable("PORT", agentPort.ToString());

var projectEndpoint = new Uri(Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")
    ?? throw new InvalidOperationException("FOUNDRY_PROJECT_ENDPOINT environment variable is not set."));
var deployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME") ?? "gpt-5.4-mini";
var searchEndpoint = new Uri(Environment.GetEnvironmentVariable("AZURE_SEARCH_ENDPOINT")
    ?? throw new InvalidOperationException("AZURE_SEARCH_ENDPOINT environment variable is not set."));
var indexName = Environment.GetEnvironmentVariable("AZURE_SEARCH_INDEX_NAME") ?? "contoso-outdoors";

// In hosted containers DefaultAzureCredential picks up managed identity automatically.
// For local development, put AzureCliCredential first to skip the slow ManagedIdentity
// probe chain; fall back to DefaultAzureCredential so the hosted path is unaffected.
var isLocalDev = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AGENT_PORT"));
Azure.Core.TokenCredential credential = isLocalDev
    ? new ChainedTokenCredential(new AzureCliCredential(), new DefaultAzureCredential())
    : new DefaultAzureCredential();

// The index is expected to exist and be populated before the agent runs. See README.md for the
// schema and seed content. Provisioning the index is a one-time setup step, not part of the
// agent runtime.
//
// Authentication: uses DefaultAzureCredential (Entra ID / managed identity) by default.
// For local development when your user account lacks the Search Index Data Reader role,
// set AZURE_SEARCH_API_KEY to an admin or query key from the search service.
var searchApiKey = Environment.GetEnvironmentVariable("AZURE_SEARCH_API_KEY");
var searchClient = string.IsNullOrEmpty(searchApiKey)
    ? new SearchClient(searchEndpoint, indexName, credential)
    : new SearchClient(searchEndpoint, indexName, new AzureKeyCredential(searchApiKey));

var textSearchOptions = new TextSearchProviderOptions
{
    SearchTime = TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke,
    RecentMessageMemoryLimit = 6,
};

AIAgent agent = new AIProjectClient(projectEndpoint, credential)
    .AsAIAgent(new ChatClientAgentOptions
    {
        Name = "azure-search-rag",
        ChatOptions = new ChatOptions
        {
            ModelId = deployment,
            Instructions = "You are a helpful customer support assistant for Contoso Outdoors. " +
                           "Answer questions using the provided context and cite the source document when available. " +
                           "If you cannot find relevant information in the provided context, let the customer know.",
        },
        AIContextProviders = [new TextSearchProvider(CreateSearchAdapter(searchClient), textSearchOptions)]
    });

var builder = AgentHost.CreateBuilder(args);
builder.Services.AddFoundryResponses(agent);
// For local development: register a fallback session isolation key provider so that
// requests without the Foundry platform x-agent-user-id header succeed.
if (isLocalDev)
{
    builder.Services.AddSingleton<HostedSessionIsolationKeyProvider, LocalDevSessionIsolationKeyProvider>();
}
builder.RegisterProtocol("responses", endpoints => endpoints.MapFoundryResponses());

var app = builder.Build();
app.Run();

// Wraps a SearchClient as the delegate TextSearchProvider expects. Keyword/full-text search;
// no embeddings. Returns the top results and projects them into TextSearchResult entries
// the provider will inject into the model context.
static Func<string, CancellationToken, Task<IEnumerable<TextSearchProvider.TextSearchResult>>>
    CreateSearchAdapter(SearchClient client, int top = 3) =>
    async (query, cancellationToken) =>
    {
        var options = new SearchOptions { Size = top };
        Response<SearchResults<SearchDocument>> response =
            await client.SearchAsync<SearchDocument>(query, options, cancellationToken).ConfigureAwait(false);

        var results = new List<TextSearchProvider.TextSearchResult>();
        await foreach (SearchResult<SearchDocument> hit in response.Value.GetResultsAsync().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new TextSearchProvider.TextSearchResult
            {
                SourceName = hit.Document.TryGetValue("sourceName", out var name) ? name?.ToString() ?? string.Empty : string.Empty,
                SourceLink = hit.Document.TryGetValue("sourceLink", out var link) ? link?.ToString() ?? string.Empty : string.Empty,
                Text = hit.Document.TryGetValue("content", out var content) ? content?.ToString() ?? string.Empty : string.Empty,
                RawRepresentation = hit
            });
        }

        return results;
    };

// Provides a synthetic user ID for local `dotnet run` invocations that arrive without
// the x-agent-user-id header injected by the Foundry platform in hosted containers.
// Reads the header if present so `azd ai agent invoke --local` keeps working as-is.
sealed class LocalDevSessionIsolationKeyProvider : HostedSessionIsolationKeyProvider
{
    public override ValueTask<HostedSessionContext?> GetKeysAsync(
        ResponseContext context,
        CreateResponse request,
        CancellationToken cancellationToken)
    {
        var userId = context.PlatformContext?.UserIdKey ?? "local-dev-user";
        return ValueTask.FromResult<HostedSessionContext?>(new HostedSessionContext(userId));
    }
}