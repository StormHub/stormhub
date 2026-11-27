using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;

namespace App.Agents;

internal sealed class McpAIContextProviderChatClient : DelegatingChatClient
{
    private readonly McpAIAgentContextBuilder _contextBuilder;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IChatClient? _pipeline;

    public McpAIContextProviderChatClient(
        IChatClient innerClient,
        McpAIAgentContextBuilder contextBuilder)
        : base(innerClient)
        => _contextBuilder = contextBuilder;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        IChatClient pipeline = await GetPipelineAsync(cancellationToken);
        var chatOptions = GetChatOptions(options);

        return await pipeline.GetResponseAsync(messages, chatOptions, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IChatClient pipeline = await GetPipelineAsync(cancellationToken);
        var chatOptions = GetChatOptions(options);

        await foreach (var update in pipeline.GetStreamingResponseAsync(messages, chatOptions, cancellationToken))
        {
            yield return update;
        }
    }

    private ChatOptions GetChatOptions(ChatOptions? options = null)
    {
        var chatOptions = options?.Clone() ?? new ChatOptions();
        chatOptions.Tools = [.. options?.Tools ?? [], _contextBuilder.CreateHttpTool()];
        return chatOptions;
    }

    private async ValueTask<IChatClient> GetPipelineAsync(CancellationToken cancellationToken)
    {
        // Fast path: already created.
        if (_pipeline is { } existing)
        {
            return existing;
        }
        AgentRunContext run = AIAgent.CurrentRunContext
            ?? throw new InvalidOperationException("This chat client must be used inside a running AIAgent.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Another caller may have finished while we waited.
            if (_pipeline is { } created)
            {
                return created;
            }

            AIContextProvider provider = await _contextBuilder.CreateSkillsProvider(cancellationToken: cancellationToken);
            IChatClient pipeline = InnerClient
                .AsBuilder()
                .UseAIContextProviders(provider)
                .UseFunctionInvocation()
                .Build();
            _pipeline = pipeline;

            return pipeline;
        }
        finally
        {
            _gate.Release();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gate.Dispose();
        }

        base.Dispose(disposing);
    }
}
