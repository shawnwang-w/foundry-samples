// Copyright (c) Microsoft. All rights reserved.

// Foundry Memory RAG Agent
//
// Demonstrates how to host an agent that uses FoundryMemoryProvider so user-private memories
// persist across requests and across sessions. The agent plays a personal coach who remembers
// the user's training goals, dietary preferences, and constraints, and uses them in later turns.
//
// Memory store creation: EnsureMemoryStoreCreatedAsync runs once at startup and is idempotent.
// The store name and embedding model are environment-driven so azd provisioning can wire them.

#pragma warning disable MAAI001 // Microsoft.Agents.AI.Foundry experimental APIs (FoundryMemoryProvider, FoundryMemoryProviderScope)

using Azure.AI.AgentServer.Responses;
using Azure.AI.AgentServer.Responses.Models;
using Azure.AI.Projects;
using Azure.Identity;
using DotNetEnv;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.AI;

Env.NoClobber().TraversePath().Load();

var projectEndpoint = new Uri(Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")
    ?? throw new InvalidOperationException("FOUNDRY_PROJECT_ENDPOINT environment variable is not set."));
var deployment = Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME") ?? "gpt-5.4-mini";
var embeddingDeployment = Environment.GetEnvironmentVariable("AZURE_AI_EMBEDDING_DEPLOYMENT_NAME") ?? "text-embedding-3-small";
var memoryStoreName = Environment.GetEnvironmentVariable("AZURE_AI_MEMORY_STORE_ID") ?? "foundry-memory-rag-store";

// ChainedTokenCredential is used instead of DefaultAzureCredential to work around a breaking
// change in MSAL 4.84.x / Azure.Identity 1.21.x where ManagedIdentityCredential throws
// AuthenticationFailedException (rather than CredentialUnavailableException) when the Azure IMDS
// endpoint is unreachable, stopping the DefaultAzureCredential chain before AzureCliCredential is
// tried. This chain preserves both local-dev auth (AzureCliCredential / AzureDeveloperCliCredential)
// and production auth (ManagedIdentityCredential) without any behavioral change in either environment.
var credential = new ChainedTokenCredential(
    new AzureCliCredential(),
    new AzureDeveloperCliCredential(),
    new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
);
var projectClient = new AIProjectClient(projectEndpoint, credential);

// Per-user memory scoping is the production pattern. This sample uses a single shared scope
// because per-user identity from the platform isolation headers is not yet exposed by the
// released hosting package. Once the HostedSessionContext API ships, replace the constant
// below with: session?.GetHostedContext()?.UserId ?? throw new InvalidOperationException(...)
// See microsoft/agent-framework PR #5702 for the contributor reference implementation.
var memoryProvider = new FoundryMemoryProvider(
    projectClient,
    memoryStoreName,
    stateInitializer: _ => new(new FoundryMemoryProviderScope("foundry-memory-rag-user")));

// Create the memory store on startup if it does not already exist. Idempotent.
await memoryProvider.EnsureMemoryStoreCreatedAsync(deployment, embeddingDeployment, "Memory store for the personal-coach RAG sample.");

const string Instructions = """
    You are a friendly personal coach. When the user shares training goals, dietary preferences,
    injuries, equipment, or scheduling constraints, remember them and use them in later turns.
    Use known memories about the user when responding, and do not invent details. When you are
    unsure, ask one clarifying question rather than guessing.
    """;

var agent = projectClient.AsAIAgent(new ChatClientAgentOptions
{
    Name = "foundry-memory-rag",
    Description = "A personal coach that remembers your training goals across sessions.",
    ChatOptions = new ChatOptions
    {
        ModelId = deployment,
        Instructions = Instructions
    },
    AIContextProviders = [memoryProvider]
});

var builder = AgentHost.CreateBuilder(args);

// Register a local-dev fallback so requests without the platform-injected x-agent-user-id header
// succeed when running outside the Foundry hosting environment (e.g. azd ai agent run / dotnet run).
// The Foundry platform always injects this header in production; the fallback is never reached there.
builder.Services.AddSingleton<HostedSessionIsolationKeyProvider, LocalDevFallbackIsolationKeyProvider>();

builder.Services.AddFoundryResponses(agent);
builder.RegisterProtocol("responses", endpoints => endpoints.MapFoundryResponses());

var app = builder.Build();
app.Run();

// Provides a stable fallback user ID when the Foundry platform x-agent-user-id header is absent.
// Used exclusively for local development; in production the platform always injects the header.
sealed class LocalDevFallbackIsolationKeyProvider : HostedSessionIsolationKeyProvider
{
    private const string LocalDevUserId = "local-dev-user";

    public override ValueTask<HostedSessionContext?> GetKeysAsync(
        ResponseContext context,
        CreateResponse request,
        CancellationToken cancellationToken = default)
    {
        var userId = context.PlatformContext?.UserIdKey ?? LocalDevUserId;
        return ValueTask.FromResult<HostedSessionContext?>(new HostedSessionContext(userId));
    }
}
