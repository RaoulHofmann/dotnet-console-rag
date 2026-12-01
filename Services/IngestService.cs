using System.Text.RegularExpressions;
using Microsoft.Extensions.VectorData;
using SmartComponents.LocalEmbeddings;

namespace LocalFileRAG.Services;

public interface IIngestService
{
    Task IngestFileAsync(string folderPath);
}

public class IngestService(VectorStoreCollection<string, VecChunk> collection, LocalEmbedder embedder): IIngestService
{
    public async Task IngestFileAsync(string folderPath = "./files")
    {
        var files = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (files.Count == 0)
        {
            Console.WriteLine($"No documents found in '{folderPath}'. Add .md file to be used as RAG");
            return;
        }

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var lastModified = File.GetLastWriteTimeUtc(file).Ticks;

            Console.WriteLine($"Ingesting {fileName}");

            var existing = await collection
                .GetAsync(c => c.FileName == fileName, top: 1)
                .FirstOrDefaultAsync();

            if (existing?.LastModified == lastModified)
            {
                Console.WriteLine($"Skipping '{fileName}' (unchanged)");
                continue;
            }

            Console.WriteLine($"Indexing '{fileName}'...");

            var oldKeys = await collection
                .GetAsync(c => c.FileName == fileName, top: 10_000)
                .Select(c => c.Id)
                .ToListAsync();

            if (oldKeys.Count > 0)
                await collection.DeleteAsync(oldKeys);

            var text = await File.ReadAllTextAsync(file);
            var chunks = ChunkText(text);

            for (var i = 0; i < chunks.Count; i++)
                await collection.UpsertAsync(new VecChunk
                {
                    Id = $"{fileName}#{i}",
                    FileName = fileName,
                    LastModified = lastModified,
                    Content = chunks[i],
                    Embedding = embedder.Embed(chunks[i]).Values
                });

            Console.WriteLine($"  {chunks.Count} chunks stored");
        }
    }
    
    private static List<string> ChunkText(string text)
    {
        return Regex.Split(text.Replace("\r\n", "\n"), @"\n(?=#{1,6} )")
            .Select(section => section.Trim())
            .Where(section => section.Length > 0)
            .ToList();
    }
}