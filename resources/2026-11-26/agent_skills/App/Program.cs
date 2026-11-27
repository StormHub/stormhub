using App.Extensions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.DevUI;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenAI(builder.Configuration);
builder.Services.AddAgents(builder.Configuration);
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevUI();

    // 3. REQUIRED for chat in DevUI
    builder.Services.AddOpenAIResponses();
    builder.Services.AddOpenAIConversations();
}
builder.Services.AddAGUIServer();

var app = builder.Build();

if (builder.Environment.IsDevelopment())
{
    // 4. REQUIRED endpoints
    app.MapOpenAIResponses();
    app.MapOpenAIConversations();

    app.MapDevUI();
}
app.MapAGUIServer("/chat", app.Services.GetRequiredKeyedService<AIAgent>("shopping_baseline"));
app.MapAGUIServer("/chat/worker", app.Services.GetRequiredKeyedService<AIAgent>("shopping_subagent"));
app.MapAGUIServer("/chat/ephemeral", app.Services.GetRequiredKeyedService<AIAgent>("shopping_ephemeral"));

await app.RunAsync();
