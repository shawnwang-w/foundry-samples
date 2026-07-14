**IMPORTANT!** All samples and other resources made available in this GitHub repository ("samples") are designed to assist in accelerating development of agents, solutions, and agent workflows for various scenarios. Review all provided resources and carefully test output behavior in the context of your use case. AI responses may be inaccurate and AI actions should be monitored with human oversight.

# Browser Automation Agent — BYO Responses Protocol (C#)

This sample demonstrates a browser automation agent built with the **BYO (Bring Your Own) Responses protocol** that controls web browsers via **Azure Playwright Service** through the **Foundry Toolbox MCP** endpoint. The agent supports general browsing, web scraping, and form filling with multiple concurrent sessions.

## How It Works

The agent receives natural language messages via `POST /responses` and uses Azure OpenAI function calling to drive browser interactions. It exposes six tools: `load_skill`, `create_session`, `end_session`, `run_browser`, `run_parallel`, and `list_sessions`.

### Architecture

```text
User message  →  POST /responses
    →  BrowserAutomationHandler (ResponseHandler)
        →  Azure OpenAI (function calling)
            →  Foundry Toolbox MCP (browser_automation_preview tool)
                →  Azure Playwright Service (remote Chromium browser)
        →  Tool execution (run_browser, create_session, …)
            →  BrowserSession (Playwright CLI subprocess)
```

Browser sessions are created lazily — the default session is provisioned the first time `run_browser` is called without a named session. You can create additional named sessions via `create_session` for parallel workloads, run commands across them concurrently with `run_parallel`, and end them explicitly with `end_session`.

### Skills

Two embedded Markdown skills provide runtime guidance:

| Skill | Purpose |
| --- | --- |
| `web-scraper` | Instructions for navigating pages and extracting structured data. |
| `form-filler` | Instructions for safely filling and submitting web forms. |

Skills are loaded by the model on demand via the `load_skill` tool call.

See [`Program.cs`](src/browser-automation-csharp-byo/Program.cs) for the full implementation.

## Environment Variables

| Variable | Default | Purpose |
| --- | --- | --- |
| `FOUNDRY_PROJECT_ENDPOINT` | **Required** | Foundry project endpoint used for model calls and Toolbox MCP. Format: `https://<account>.services.ai.azure.com/api/projects/<project>` |
| `AZURE_AI_MODEL_DEPLOYMENT_NAME` | **Required** | Model deployment name (e.g. `gpt-4.1`). |
| `TOOLBOX_NAME` | `browser-automation-tools` | Foundry Toolbox name declared in `azure.yaml`. Override only if using a different toolbox. |
| `BROWSER_TIMEOUT_SECONDS` | `180` | Optional timeout (in seconds) for each Playwright CLI command. |

The `PLAYWRIGHT_SERVICE_URL`, `PLAYWRIGHT_SERVICE_RESOURCE_ID`, and `PLAYWRIGHT_SERVICE_ACCESS_TOKEN` values are **not** read by the agent at runtime. They are `azd` provisioning inputs consumed by `azure.yaml` to create the Foundry project connection to your Azure Playwright workspace. Set them with `azd env set` before `azd provision`.

For local development, copy `.env.example` to `.env` (inside `src/browser-automation-csharp-byo/`) and fill in the values. The agent loads `.env` automatically on startup.

## Prerequisites

1. An existing Foundry project with a deployed model (e.g., `gpt-4.1`), or create them during setup in Option 1.
2. An **Azure Playwright workspace** and its access token. If you don't have one, follow [Create a workspace](https://learn.microsoft.com/azure/load-testing/how-to-create-manage-playwright-workspace). This is required for actual browser sessions; the agent starts without it but browser tool calls will fail.
3. **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** or later.

## Option 1: Azure Developer CLI (`azd`)

### Prerequisites

1. **Azure Developer CLI (`azd`)** — [Install azd](https://learn.microsoft.com/en-us/azure/developer/azure-developer-cli/install-azd)
2. Install the Foundry extension:

   ```bash
   azd ext install microsoft.foundry
   ```

3. Authenticate:

   ```bash
   azd auth login
   ```

### Initialize the agent project

No cloning required. Create a new folder and initialize from the manifest:

```bash
mkdir browser-automation-agent && cd browser-automation-agent
azd ai agent init -m https://github.com/shawnwang-w/foundry-samples/blob/main/samples/csharp/hosted-agents/bring-your-own/responses/browser-automation/azure.yaml
```

Follow the prompts to configure your Foundry project and model deployment. If you don't have an existing Foundry project, `azd ai agent init` will guide you through creating one.

### Provision Azure resources (if needed)

If you don't already have a Foundry project, model deployment, and Playwright workspace connection, provision them. Choose one of the following:

**Option A — Provision the toolbox with this sample.** Set the Playwright workspace values in your `azd` environment, then provision. `azd provision` creates a Foundry project connection to your Playwright workspace and the default `browser-automation-tools` toolbox:

```bash
azd env set PLAYWRIGHT_SERVICE_URL "wss://<region>.api.playwright.microsoft.com/playwrightworkspaces/<workspace-id>/browsers"
azd env set PLAYWRIGHT_SERVICE_RESOURCE_ID "/subscriptions/<subscription-id>/resourceGroups/<resource-group>/providers/Microsoft.LoadTestService/playwrightWorkspaces/<workspace-name>"
azd env set PLAYWRIGHT_SERVICE_ACCESS_TOKEN "<playwright-workspace-access-token>"
azd provision
```

**Option B — Use an existing toolbox.** If your Foundry project already has a compatible toolbox (it must include the `browser_automation_preview` tool wired to a Playwright workspace connection), skip `azd provision` and set only the toolbox name (skip this if it is already named `browser-automation-tools`):

```bash
azd env set TOOLBOX_NAME "<your-toolbox-name>"
```

### Run the agent locally

Sign in to Azure if you haven't already:

```bash
az login
```

Then start the agent:

```bash
azd ai agent run
```

The agent host will start on `http://localhost:8088`.

### Invoke the local agent

In a separate terminal, from the project directory:

```bash
azd ai agent invoke --local --new-session "Open https://example.com and report the page title."
```

Or use curl directly:

```bash
curl -X POST http://localhost:8088/responses \
  -H "Content-Type: application/json" \
  -d '{"input": "Open https://example.com and report the page title."}' \
  --no-buffer
```

Continue the same session (reuses the open browser):

```bash
curl -X POST http://localhost:8088/responses \
  -H "Content-Type: application/json" \
  -d '{"input": "Now take a screenshot of the page.", "previous_response_id": "REPLACE_WITH_PREVIOUS_RESPONSE_ID"}' \
  --no-buffer
```

### Deploy to Foundry

Once tested locally, deploy to Microsoft Foundry:

```bash
azd deploy
```

For the full deployment guide, see [Deploy a hosted agent](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent).

### Invoke the deployed agent

```bash
azd ai agent invoke --new-session "Open https://example.com and report the page title."
```

## Option 2: VS Code (Foundry Toolkit)

### Prerequisites

1. **VS Code** with the **[Foundry Toolkit](https://marketplace.visualstudio.com/items?itemName=ms-windows-ai-studio.windows-ai-studio)** extension installed.
2. [C# Dev Kit](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.csdevkit) extension.
3. Command Palette (`Ctrl+Shift+P`) → **C#: Check Workspace Requirements** to confirm the toolchain is ready.

### Run and debug the agent

Press **F5** to start the agent. The agent starts and the **Agent Inspector** opens automatically. Chat with the agent in the Inspector.

### Or run manually, then open the Inspector

1. Copy `.env.example` to `.env` (inside `src/browser-automation-csharp-byo/`) and fill in the values. Sign in to Azure with the Azure CLI (`az login`).
2. Start the agent: `dotnet run` (listens on `http://localhost:8088`).
3. Command Palette (`Ctrl+Shift+P`) → **Foundry Toolkit: Open Agent Inspector**, then send a message to test.

### Deploy to Foundry

1. Open the Command Palette (`Ctrl+Shift+P`) and run **Foundry Toolkit: Deploy Hosted Agent**. The extension reads `azure.yaml` to auto-populate settings.
2. If prompted, complete **Foundry Project Setup** to select subscription and project.
3. On the **Basics** tab, choose deployment method (**Code** or **Container**) and confirm the agent name.
4. On **Review + Deploy**, confirm runtime details, pick **CPU and Memory** size, and click **Deploy**.

## Troubleshooting

### `FOUNDRY_PROJECT_ENDPOINT environment variable is not set`

Set this environment variable before starting the agent. For the `azd` flow, run `azd ai agent init` which configures it automatically. For manual runs, copy `.env.example` to `.env` and fill in the endpoint.

### `AZURE_AI_MODEL_DEPLOYMENT_NAME environment variable is not set`

Set this to the name of a chat model deployment in your Foundry project (e.g., `gpt-4.1`). For the `azd` flow, `azd ai agent init` prompts you to choose a deployment.

### Browser tool calls fail (toolbox connection error)

Ensure your Foundry project has a `browser-automation-tools` toolbox (or the name you set in `TOOLBOX_NAME`) with the `browser_automation_preview` tool wired to an Azure Playwright workspace connection. Run `azd provision` (with Playwright workspace values set) to create it, or configure it manually in the Foundry portal.

### Azure OpenAI Permission Denied (401)

The identity running the agent requires these RBAC roles on the Foundry project:

- **Cognitive Services OpenAI User**
- **Foundry User**

Use the Azure CLI to assign them:

```bash
SUBSCRIPTION_ID="<your-subscription-id>"
RESOURCE_GROUP="<your-resource-group>"
PROJECT_NAME="<your-ai-foundry-project-name>"
PRINCIPAL_ID="<principal-id-from-error-message>"

az role assignment create \
  --assignee "$PRINCIPAL_ID" \
  --role "Cognitive Services OpenAI User" \
  --scope "/subscriptions/$SUBSCRIPTION_ID/resourceGroups/$RESOURCE_GROUP/providers/Microsoft.CognitiveServices/accounts/$PROJECT_NAME"

az role assignment create \
  --assignee "$PRINCIPAL_ID" \
  --role "Azure AI User" \
  --scope "/subscriptions/$SUBSCRIPTION_ID/resourceGroups/$RESOURCE_GROUP/providers/Microsoft.CognitiveServices/accounts/$PROJECT_NAME"
```

## Next steps

- Explore [more hosted-agent samples](../../README.md)
- Learn about [Azure Playwright Service](https://learn.microsoft.com/azure/load-testing/overview-azure-load-testing)
- Read the [Foundry Toolbox overview](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/toolbox)
- See [Hosted agents overview](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents)
