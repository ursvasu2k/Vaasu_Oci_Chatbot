using System.Threading;
using System.Threading.Tasks;
using Vaasu_Oci_Chatbot.Services;

namespace Vaasu_Oci_Chatbot
{
    // Adapters to existing static helper methods so they can be injected and mocked
    public class HelperEnterpriseContextAdapter : IEnterpriseContextProvider
    {
        public Task<string> GetEnterpriseContextAsync(string userQuery, CancellationToken ct = default)
            => HelperExtClass.FetchEnterpriseContext(userQuery);
    }

    public class HelperPdfLinkContextAdapter : IPdfLinkContextProvider
    {
        public Task<string> GetPdfOrLinkContextAsync(string userQuery, CancellationToken ct = default)
            => HelperExtClass.FetchPdfOrLinkContext(userQuery);
    }

    // Placeholder AI client - wire up your real OCI HTTP implementation here later.
    // Kept separate from UI and EF so it can be unit tested and swapped for fakes.
    public class ExternalAiClientStub : IExternalAiClient
    {
        public Task<AiChatResult> ChatAsync(AiChatRequest request, CancellationToken ct = default)
            => Task.FromResult(new AiChatResult("Not implemented - wire up OCI client"));
    }
}
