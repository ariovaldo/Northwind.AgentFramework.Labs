#:property PublishAot=false
#:project ../src/Northwind.Infrastructure/Northwind.Infrastructure.csproj

using Microsoft.Extensions.AI;
using Northwind.Infrastructure.AI.Knowledge;
using OllamaSharp;

// Search requires a question. Listing and indexing use the configured documents.
if (args is not (["--list"] or ["--index"] or ["--search", _]) ||
    (args.Length == 2 && string.IsNullOrWhiteSpace(args[1])))
{
    Console.Error.WriteLine("dotnet run --file tools/SqlPolicies.cs -- --list | --index | --search \"question\"");
    return args.Length == 0 ? 0 : 1;
}

const string model = "qwen3-embedding:0.6b";
var endpoint = Environment.GetEnvironmentVariable("AI__Ollama__Endpoint") ?? "http://localhost:11434";
var folder = new DirectoryInfo("Knowledge/Policies");
try
{
    FileInfo[] files = [];
    if (args[0] != "--search")
    {
        if (folder.Exists)
            files = folder.GetFiles("*.md").OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();

        if (files.Length == 0)
        {
            Console.Error.WriteLine("No Markdown files found in Knowledge/Policies. Run from the Northwind root.");
            return 1;
        }

        if (args[0] == "--list")
        {
            foreach (var file in files)
                Console.WriteLine(file.Name);
            return 0;
        }
    }

    var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Northwind");
    if (string.IsNullOrWhiteSpace(connection))
    {
        Console.Error.WriteLine("Set ConnectionStrings__Northwind for the migrated SQL Server 2025 database.");
        return 1;
    }

    if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
        uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0)
    {
        Console.Error.WriteLine("Invalid AI__Ollama__Endpoint.");
        return 1;
    }

    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = uri,
        Timeout = TimeSpan.FromMinutes(5)
    };
    using IEmbeddingGenerator<string, Embedding<float>> generator = new OllamaApiClient(http, model);
    var ingestion = new PolicyIngestion(connection, generator);

    if (args[0] == "--index")
    {
        foreach (var file in files)
        {
            Console.WriteLine($"Indexing {file.Name}");
            await ingestion.IndexAsync(file);
        }
        Console.WriteLine($"Indexed {files.Length} documents.");
    }
    else
    {
        var hits = await ingestion.SearchAsync(args[1], top: 3);
        if (hits.Count == 0)
            Console.WriteLine("No documents found. Run --index first.");
        foreach (var hit in hits)
            Console.WriteLine($"{hit.Similarity:F4} | {hit.DocumentId} | {hit.Context}");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Operation failed ({error.GetType().Name}). Check the files, Ollama model and SQL configuration in the README.");
    return 1;
}
