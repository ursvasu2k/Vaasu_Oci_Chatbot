using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vaasu_Oci_Chatbot.DataAccess;

namespace Vaasu_Oci_Chatbot.Services
{
    // Concrete business service implementing SRP and DIP:
    // - SRP: orchestrates message flow, context enrichment, persistence; no UI/HTTP/EF details here
    // - DIP: depends on abstractions (repositories, providers, AI client, time provider)
    public class ServiceHandler : IServiceHandler
    {
        private readonly IChatRepository _chatRepository;
        private readonly IEnterpriseContextProvider _enterpriseContext;
        private readonly IPdfLinkContextProvider _pdfLinkContext;
        private readonly IExternalAiClient _aiClient;
        private readonly IDateTimeProvider _clock;

        // Number of previous messages to include as conversation history
        private const int HistoryWindow = 10;

        public ServiceHandler(
            IChatRepository chatRepository,
            IEnterpriseContextProvider enterpriseContext,
            IPdfLinkContextProvider pdfLinkContext,
            IExternalAiClient aiClient,
            IDateTimeProvider clock)
        {
            _chatRepository = chatRepository ?? throw new ArgumentNullException(nameof(chatRepository));
            _enterpriseContext = enterpriseContext ?? throw new ArgumentNullException(nameof(enterpriseContext));
            _pdfLinkContext = pdfLinkContext ?? throw new ArgumentNullException(nameof(pdfLinkContext));
            _aiClient = aiClient ?? throw new ArgumentNullException(nameof(aiClient));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public async Task<string> SendAsync(string userText, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(userText))
                throw new ArgumentException("User text must not be empty.", nameof(userText));

            // Persist the user message first
            var userEntity = new ChatMessageEntity
            {
                Role = "USER",
                Text = userText.Trim(),
                CreatedAt = _clock.UtcNow
            };
            await _chatRepository.AddAsync(userEntity, ct);
            await _chatRepository.SaveChangesAsync(ct);

            // Gather contexts in parallel (composition root can decide real implementations)
            var enterpriseTask = _enterpriseContext.GetEnterpriseContextAsync(userText, ct);
            var pdfTask = _pdfLinkContext.GetPdfOrLinkContextAsync(userText, ct);
            await Task.WhenAll(enterpriseTask, pdfTask);

            var enterpriseCtx = (await enterpriseTask) ?? string.Empty;
            var pdfCtx = (await pdfTask) ?? string.Empty;

            var systemPrompt = BuildSystemPrompt(enterpriseCtx, pdfCtx);

            // Build messages with limited history
            var history = _chatRepository.Query()
                .OrderBy(x => x.CreatedAt)
                .TakeLast(HistoryWindow)
                .Select(e => new AiMessage(e.Role, e.Text))
                .ToList();

            var messages = new List<AiMessage>
            {
                new AiMessage("SYSTEM", systemPrompt)
            };
            messages.AddRange(history);

            var request = new AiChatRequest(messages);

            // Call AI client
            var result = await _aiClient.ChatAsync(request, ct);
            var aiText = result?.ResponseText ?? string.Empty;

            // Persist assistant response
            var aiEntity = new ChatMessageEntity
            {
                Role = "ASSISTANT",
                Text = aiText,
                CreatedAt = _clock.UtcNow
            };
            await _chatRepository.AddAsync(aiEntity, ct);
            await _chatRepository.SaveChangesAsync(ct);

            return aiText;
        }

        private static string BuildSystemPrompt(string enterpriseCtx, string pdfCtx)
        {
            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(enterpriseCtx))
                parts.Add($"Enterprise: {enterpriseCtx}");

            if (!string.IsNullOrWhiteSpace(pdfCtx))
                parts.Add($"Docs: {pdfCtx}");

            var ctx = parts.Count > 0 ? string.Join(" | ", parts) : "No external context";
            return $"You are a helpful work assistant. Use the provided context when relevant. Cite sources like [Jira] or [PDF]. If unsure, say so. Context: {ctx}";
        }
    }
}
