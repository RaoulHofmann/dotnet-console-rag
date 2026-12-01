using CommunityToolkit.VectorData.SqliteVec;
using LocalFileRAG;
using LocalFileRAG.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.VectorData;
using Microsoft.ML.OnnxRuntimeGenAI;
using SmartComponents.LocalEmbeddings;

var settings = new RagSettings { Debug = args.Contains("debug") };

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<LocalEmbedder>();
builder.Services.AddSingleton<VectorStoreCollection<string, VecChunk>>(_ =>
    new SqliteCollection<string, VecChunk>(settings.DbPath, settings.CollectionName));

builder.Services.AddSingleton<IChatClient>(sp =>
{
    var s = sp.GetRequiredService<RagSettings>();

    if (!Directory.Exists(s.ModelPath))
        throw new DirectoryNotFoundException($"Model folder not found: {s.ModelPath}");

    return new OnnxRuntimeGenAIChatClient(s.ModelPath);
});

builder.Services.AddSingleton(new ChatOptions { Temperature = 0.1f, MaxOutputTokens = 512 });

builder.Services.AddScoped<IRagService, RagService>();
builder.Services.AddScoped<IIngestService, IngestService>();
builder.Services.AddScoped<IEvalService, EvalService>();

using var host = builder.Build();

await host.Services
    .GetRequiredService<VectorStoreCollection<string, VecChunk>>()
    .EnsureCollectionExistsAsync();

using var scope = host.Services.CreateScope();
var services = scope.ServiceProvider;

var mode = args.FirstOrDefault(a => a is "ingest" or "eval" or "review") ?? "chat";

switch (mode)
{
    case "ingest":
        await services.GetRequiredService<IIngestService>().IngestFileAsync(args.FirstOrDefault(a => a is not ("ingest" or "debug")) ?? "./files");
        break;
    
    case "eval":
        await services.GetRequiredService<IEvalService>().EvalRetrievalAsync();
        break;
    
    case "review":
        await services.GetRequiredService<IEvalService>().ReviewAsync();
        break;

    default:
        await services.GetRequiredService<IRagService>().ChatAsync();
        break;
}