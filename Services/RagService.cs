using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using SmartComponents.LocalEmbeddings;

namespace LocalFileRAG.Services;

public interface IRagService
{
    Task<List<VectorSearchResult<VecChunk>>> RetrieveAsync(string question);
    List<ChatMessage> BuildMessages(string question, List<VectorSearchResult<VecChunk>> chunks);
    Task<string> AnswerAsync(string question, List<VectorSearchResult<VecChunk>> chunks,
        Action<string>? onToken = null);
    Task ChatAsync();
}

public class RagService(
    LocalEmbedder embedder,
    VectorStoreCollection<string, VecChunk> collection,
    IChatClient chatClient,
    IOptions<RagSettings> settings,
    ChatOptions chatOptions)
    : IRagService
{
    private readonly RagSettings _settings = settings.Value;

    public async Task<List<VectorSearchResult<VecChunk>>> RetrieveAsync(string question)
    {
        var embedding = embedder.Embed(question).Values;
        return await collection.SearchAsync(embedding, _settings.TopK).ToListAsync();
    }

    public List<ChatMessage> BuildMessages(string question, List<VectorSearchResult<VecChunk>> chunks)
    {
        var context = string.Join("\n\n",
            chunks.Select((c, i) => $"[{i + 1}] (source: {c.Record.FileName})\n{c.Record.Content}"));

        return
        [
            new ChatMessage(ChatRole.System, _settings.SystemPrompt),
            new ChatMessage(ChatRole.User, $"Context excerpts:\n\n{context}\n\nQuestion: {question}")
        ];
    }

    public async Task<string> AnswerAsync(string question, List<VectorSearchResult<VecChunk>> chunks,
        Action<string>? onToken = null)
    {
        var stringBuilder = new StringBuilder();

        await foreach (var update in chatClient.GetStreamingResponseAsync(BuildMessages(question, chunks),
                           chatOptions))
        {
            stringBuilder.Append(update.Text);
            onToken?.Invoke(update.Text);
        }

        return stringBuilder.ToString().Trim();
    }

    public async Task ChatAsync()
    {
        Console.WriteLine("Ready!");

        while (true)
        {
            Console.Write("\nAsk > ");
            var question = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(question) || question.Equals("exit", StringComparison.OrdinalIgnoreCase))
                break;

            var topChunks = await RetrieveAsync(question);
            
            if (_settings.Debug)
            {
                Console.WriteLine();
                foreach (var (c, i) in topChunks.Select((c, i) => (c, i)))
                    Console.WriteLine($"[{i + 1}] {c.Record.FileName} | distance {c.Score:F2}\n{c.Record.Content}\n");
            }
            
            Console.Write("AI > ");
            await AnswerAsync(question, topChunks);
            Console.WriteLine();
        }
    }
}