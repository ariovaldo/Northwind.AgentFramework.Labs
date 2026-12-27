namespace Northwind.Application.AI.Agents;

public sealed record SupportReply(Guid SessionId, string Answer);

public interface ICustomerSupportAgent
{
    Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);
}
