using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LocalFileRAG;

public sealed record EvalQuestion(string Question, string? ExpectedSource, string? ExpectedAnswer);
public sealed record ReviewRow(string Question, string[] Sources, string Answer, int Score);

public interface IEvalService
{
    Task<int> EvalRetrievalAsync();
    Task ReviewAsync();
    List<EvalQuestion> LoadQuestions();
}

public class EvalService(IRagService rag, IOptions<RagSettings> settings, ILogger<EvalService> logger)
    : IEvalService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true};
    private readonly RagSettings _settings = settings.Value;

    public async Task<int> EvalRetrievalAsync()
    {
        var questions = LoadQuestions().Where(q => q.ExpectedSource is not null).ToList();
        if (questions.Count == 0)
        {
            Console.WriteLine("No questions found");
            return 1;
        }

        var hits = 0;

        foreach (var q in questions)
        {
            var results = await rag.RetrieveAsync(q.Question);
            var rank = results.FindIndex(r =>
                r.Record.FileName.Equals(q.ExpectedSource, StringComparison.OrdinalIgnoreCase)) + 1;

            var hit = rank > 0;
            if (hit) hits++;
            
            Console.WriteLine($"{(hit ? "PASS" : "FAIL")} | rank {(hit ? rank.ToString() : "-")} | {q.Question}");
            if (!hit)
                Console.WriteLine($"       expected {q.ExpectedSource}, got {string.Join(", ", results.Select(r => r.Record.FileName))}");
        }
        
        Console.WriteLine($"\nRetrieval hit rate (top {_settings.TopK}): {hits}/{questions.Count}");
        return hits == questions.Count ? 0 : 1;
    }

    public async Task ReviewAsync()
    {
        var questions = LoadQuestions().Where(q => q.ExpectedSource is not null).ToList();
        if (questions.Count == 0)
        {
            Console.WriteLine("No questions found");
            return;
        }
        
        Console.WriteLine("Starting...");

        Directory.CreateDirectory(_settings.ResultsFolder);
        var path = Path.Combine(_settings.ResultsFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}.json");
        var previousPath = Directory.GetFiles(_settings.ResultsFolder, "*.json").OrderBy(f => f).LastOrDefault();

        var rows = new List<ReviewRow>();

        for (var n = 0; n < questions.Count; n++)
        {
            var q = questions[n];
            var chunks = await rag.RetrieveAsync(q.Question);

            Console.WriteLine($"\n==== {n + 1}/{questions.Count} ====");
            Console.WriteLine($"Question: {q.Question}");
            if (!string.IsNullOrWhiteSpace(q.ExpectedAnswer))
                Console.WriteLine($"Expected: {q.ExpectedAnswer}");
            Console.WriteLine($"Sources:  {string.Join(", ", chunks.Select(c => c.Record.FileName))}");
            Console.Write("Answer:   ");

            var answer = await rag.AnswerAsync(q.Question, chunks, Console.Write);
            Console.WriteLine();

            string input;
            while (true)
            {
                Console.Write("\nCorrect? 1 = yes, 0 = no, s = skip, q = quit > ");
                input = Console.ReadLine()?.Trim().ToLowerInvariant() ?? "q";
                if (input is "1" or "0" or "s" or "q") break;
            }

            if (input == "q") break;
            if (input == "s") continue;

            rows.Add(new ReviewRow(q.Question, chunks.Select(c => c.Record.FileName).ToArray(), answer, int.Parse(input)));
        }

        if (rows.Count == 0)
        {
            Console.WriteLine("Nothing scored, nothing saved.");
            return;
        }

        var passed = rows.Count(r => r.Score == 1);
        Console.WriteLine($"\nScore: {passed}/{rows.Count} ({passed * 100 / rows.Count}%)");

        foreach (var failed in rows.Where(r => r.Score == 0))
            Console.WriteLine($"  FAILED: {failed.Question}");

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(rows, JsonOptions));
        Console.WriteLine($"\nSaved {path}");
    }
    
    public List<EvalQuestion> LoadQuestions()
    {
        if (!File.Exists(_settings.QuestionsPath))
        {
            logger.LogWarning("Questions file not found at {Path}", _settings.QuestionsPath);
            return [];
        }

        var json = File.ReadAllText(_settings.QuestionsPath);
        return JsonSerializer.Deserialize<List<EvalQuestion>>(json, JsonOptions) ?? [];
    }
}