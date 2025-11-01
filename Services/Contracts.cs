using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vaasu_Oci_Chatbot.DataAccess;

namespace Vaasu_Oci_Chatbot.Services
{
    // External time abstraction for determinism in tests
    public interface IDateTimeProvider
    {
        System.DateTimeOffset UtcNow { get; }
    }

    public class SystemDateTimeProvider : IDateTimeProvider
    {
        public System.DateTimeOffset UtcNow => System.DateTimeOffset.UtcNow;
    }

    // Context providers separate concerns (SRP) and allow mocking (DIP)
    public interface IEnterpriseContextProvider
    {
        Task<string> GetEnterpriseContextAsync(string userQuery, CancellationToken ct = default);
    }

    public interface IPdfLinkContextProvider
    {
        Task<string> GetPdfOrLinkContextAsync(string userQuery, CancellationToken ct = default);
    }

    // AI client abstraction for OCI chat (decouples transport and signing logic)
    public record AiMessage(string Role, string Text);
    public record AiChatRequest(List<AiMessage> Messages, int MaxTokens = 2048, double Temperature = 1.0);
    public record AiChatResult(string ResponseText);

    public interface IExternalAiClient
    {
        Task<AiChatResult> ChatAsync(AiChatRequest request, CancellationToken ct = default);
    }

    // Business service boundary
    public interface IServiceHandler
    {
        Task<string> SendAsync(string userText, CancellationToken ct = default);
    }
}
