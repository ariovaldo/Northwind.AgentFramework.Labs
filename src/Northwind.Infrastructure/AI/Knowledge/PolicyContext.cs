using Microsoft.Agents.AI;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Northwind.Infrastructure.AI.Knowledge;

// Supplies the agent with policy excerpts relevant to the question.
internal static class PolicyContext
{
    // Configures the agent's policy search provider.
    public static TextSearchProvider Create(
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search,
        ILogger logger)
        => new(async (question, token) =>
        {
            if (string.IsNullOrWhiteSpace(question))
                return [];

            try
            {
                var matches = await search(question, 3, token);
                return matches.Select(match => new TextSearchProvider.TextSearchResult
                {
                    SourceName = match.DocumentId,
                    Text = $"{match.Context}\n{match.Content}"
                });
            }
            catch (Exception ex) when (!token.IsCancellationRequested &&
                ex is HttpRequestException or SqlException or OperationCanceledException or InvalidDataException)
            {
                logger.LogWarning("Policy search unavailable ({ErrorType}).", ex.GetType().Name);
                return [];
            }
        }, new TextSearchProviderOptions
        {
            SearchTime = TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke,
            RecentMessageMemoryLimit = 1,
            CitationsPrompt = "Cite the file name and section for each policy used. Never invent sources."
        });
}
