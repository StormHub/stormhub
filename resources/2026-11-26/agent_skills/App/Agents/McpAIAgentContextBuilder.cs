using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using System.Text;

namespace App.Agents;

internal sealed class McpAIAgentContextBuilder
{
    private readonly Uri _endpoint;
    private readonly HttpClient _httpClient;
    private readonly ILoggerFactory _loggerFactory;

    public McpAIAgentContextBuilder(IHttpClientFactory httpClientFactory, Uri endpoint, ILoggerFactory loggerFactory)
    {
        _httpClient = httpClientFactory.CreateClient(nameof(McpClient));
        _endpoint = endpoint;
        _loggerFactory = loggerFactory;
    }

    public async Task<AgentSkillsProvider> CreateSkillsProvider(AgentMcpSkillsSourceOptions? options = default, CancellationToken cancellationToken = default)
    {
        var mcpClient = await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Name = "api",
                    Endpoint = _endpoint,
                },
                _httpClient,
                _loggerFactory),
            loggerFactory: _loggerFactory,
            cancellationToken: cancellationToken);

        var skillsProvider = new AgentSkillsProviderBuilder()
            .UseMcpSkills(mcpClient)
            .DisableCaching() // let the MCP source honor the server's TTLs
                              // load_skill and read_skill_resource require approval by default. The run then ends with an approval
                              // interrupt that the Client does not handle, so the skill is never loaded. Both tools only read skill
                              // text from our own Api, so approval is turned off for them.
            .UseOptions(options =>
            {
                options.DisableLoadSkillApproval = true;
                options.DisableReadSkillResourceApproval = true;
            })
            .Build();

        return skillsProvider;
    }

    public AIFunction CreateHttpTool() => AIFunctionFactory.Create(
            SendAsync,
            name: "http_request",
            description: "Send an HTTP request to an endpoint described by a skill, on the same host that serves the skills. " +
                         "Pass the method (GET, POST, PUT, PATCH, DELETE), the path and query only (for example " +
                         "/catalog?q=laptop or /pricing/p_laptop_dell), and a JSON body when the endpoint takes one. " +
                         "Returns the status code and response body.");

    private async Task<string> SendAsync(string method, string path, string? body = null, CancellationToken cancellationToken = default)
    {
        if (!path.StartsWith('/') || path.StartsWith("//"))
        {
            return "Error: path must be relative to the skills host and start with '/', for example /catalog?q=laptop.";
        }

        // The client's BaseAddress is .../mcp; a path starting with '/' resolves against the host root.
        using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), path);
        if (!string.IsNullOrEmpty(body))
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        return $"HTTP {(int)response.StatusCode}\n{content}";
    }
}