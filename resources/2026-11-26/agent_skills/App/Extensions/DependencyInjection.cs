using App.Agents;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using OpenAI;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace App.Extensions;

internal static class DependencyInjection
{
    // Shapes skill_worker's JSON: camelCase properties, and outcome values in snake_case (found, no_match, ...).
    // Copied from AIJsonUtilities.DefaultOptions so the type resolver is already set up for schema generation.
    private static readonly JsonSerializerOptions WorkerJsonOptions = new(AIJsonUtilities.DefaultOptions)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static IServiceCollection AddOpenAI(this IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["OpenAIClient:BaseUrl"] ?? throw new InvalidOperationException("OpenAIClient BaseUrl required");
        var model = configuration["OpenAIClient:Model"] ?? throw new InvalidOperationException("OpenAIClient Model required");
        var apiKey = configuration["OpenAIClient:ApiKey"] ?? throw new InvalidOperationException("OpenAIClient ApiKey required");

        services.AddHttpClient(nameof(OpenAIClient));
        services.AddTransient(provider =>
        {
            var httpClient = provider.GetRequiredService<IHttpClientFactory>()
                .CreateClient(nameof(OpenAIClient));

            var url = baseUrl.TrimEnd('/');
            if (!url.EndsWith("openai/v1"))
            {
                url = $"{baseUrl}/openai/v1";
            }
            var openAIOptions = new OpenAIClientOptions
            {
                Endpoint = new Uri(url),
                Transport = new HttpClientPipelineTransport(httpClient)
            };

            var credential = new ApiKeyCredential(apiKey);
            var client = new OpenAIClient(credential, openAIOptions);
            var chatClient = client.GetChatClient(model);
            return chatClient.AsIChatClient();
        });

        return services;
    }

    public static IServiceCollection AddAgents(this IServiceCollection services, IConfiguration configuration)
    {
        var url = configuration["ServerApi:Url"] ?? throw new InvalidOperationException("McpClient url required");
        var baseUri = new Uri(url);
        var uri = new Uri(baseUri, "/mcp");

        services.AddHttpClient(nameof(McpClient))
            .ConfigureHttpClient(client =>
            {
                client.BaseAddress = uri;
            });
        services.AddTransient(provider => 
            {
                var httpClientFactory = provider.GetRequiredService<IHttpClientFactory>();
                var loggerFactory = provider.GetRequiredService<ILoggerFactory>();

                return new McpAIAgentContextBuilder(httpClientFactory, uri, loggerFactory);
           });

        const string Instructions = "You are a helpful shopping assistant.";
        services.AddKeyedTransient<AIAgent>("shopping_baseline", (provider, key) =>
        {
            var chatClient = provider.GetRequiredService<IChatClient>();
            var contextBuilder = provider.GetRequiredService<McpAIAgentContextBuilder>();
            var loggerFactory = provider.GetRequiredService<ILoggerFactory>();

            return chatClient
                .AsBuilder()
                .Use((IChatClient innerClient) => new McpAIContextProviderChatClient(innerClient, contextBuilder))
                .BuildAIAgent(
                    new ChatClientAgentOptions
                    {
                        Name = "shopping_baseline",
                        ChatOptions = new ChatOptions
                        {
                            Instructions = Instructions
                        },
                    },
                    loggerFactory: loggerFactory);
        });


        const string MainInstructions =
            """
            You are a helpful shopping assistant. You have no product data of your own. For anything that needs product
            data (searching the catalog, prices, discounts, promotions), call skill_worker. Its request must be complete
            and self-contained, because skill_worker cannot see this conversation: include product names and ids from
            earlier results, budgets and preferences.
            skill_worker returns JSON facts: products (id, name, category, listPrice, discountPct, promo, finalPrice),
            outcome and error. Null means the value was not looked up. Write the answer to the user yourself from those
            facts: choose what to show and how to present it. When outcome is broadened, say the products are the
            closest alternatives, not exact matches. When outcome is error, say what could not be looked up instead of
            saying nothing was found. Never invent product data, and never show the raw JSON.
            """;

        const string WorkerInstructions =
            """
            You are a shopping specialist working for another assistant, not for the end user. Complete the request with
            your skills and the http_request tool, then return the facts you found as JSON matching the response schema.
            Fill only values returned by the endpoints and leave the rest null; never guess. Always include product ids.
            Set outcome: found, no_match, broadened (you searched more broadly than asked) or error (an endpoint failed;
            describe it in error).
            Do not write prose for the end user.
            """;

        const string WorkerDescription =
           """
           Shopping specialist that searches the product catalog and looks up prices, discounts and promotions.
           Returns JSON facts (products, outcome, error), not an answer for the user.
           Pass a complete, self-contained request including any product names, product ids, budgets and preferences
           from the conversation, since it cannot see the conversation.
           """;

        services.AddKeyedTransient<AIAgent>("shopping_subagent", (provider, key) =>
        {
            var chatClient = provider.GetRequiredService<IChatClient>();
            var contextBuilder = provider.GetRequiredService<McpAIAgentContextBuilder>();
            var loggerFactory = provider.GetRequiredService<ILoggerFactory>();

            AIAgent worker = chatClient
                .AsBuilder()
                .Use((IChatClient innerClient) => new McpAIContextProviderChatClient(innerClient, contextBuilder))
                .BuildAIAgent(
                    new ChatClientAgentOptions
                    {
                        Name = "skill_worker",
                        Description = WorkerDescription,
                        ChatOptions = new ChatOptions
                        {
                            Instructions = WorkerInstructions,
                            // The final reply is JSON matching WorkerResult; AsAIFunction hands it to the main agent as is.
                            ResponseFormat = ChatResponseFormat.ForJsonSchema<WorkerResult>(
                                WorkerJsonOptions, // camelCase properties, snake_case outcome values
                                schemaName: "worker_result",
                                schemaDescription: "Facts found for the request."),
                        },
                    },
                    loggerFactory: loggerFactory);

            return chatClient.AsAIAgent(
                new ChatClientAgentOptions
                {
                    Name = "shopping_subagent",
                    ChatOptions = new ChatOptions
                    {
                        Instructions = MainInstructions,
                        Tools = [worker.AsAIFunction()],
                    },
                },
                loggerFactory: loggerFactory);
        });


        services.AddKeyedTransient<AIAgent>("shopping_ephemeral", (provider, key) =>
        {
            var chatClient = provider.GetRequiredService<IChatClient>();
            var contextBuilder = provider.GetRequiredService<McpAIAgentContextBuilder>();
            var loggerFactory = provider.GetRequiredService<ILoggerFactory>();

            return chatClient
                .AsBuilder()
                .Use((IChatClient innerClient) => new McpAIContextProviderChatClient(
                    new TruncateSkillContentChatClient(innerClient), contextBuilder))
                .BuildAIAgent(
                    new ChatClientAgentOptions
                    {
                        Name = "shopping_ephemeral",
                        ChatOptions = new ChatOptions
                        {
                            Instructions = Instructions
                        },
                    },
                    loggerFactory: loggerFactory);
        });

        return services;
    }
}
