using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vaasu_Oci_Chatbot.DataAccess;
using Vaasu_Oci_Chatbot.Services;
using Xunit;

namespace Vaasu_Oci_Chatbot.Tests
{
    public class ServiceHandlerTests
    {
        [Fact]
        public async Task SendAsync_EmptyUserText_Throws()
        {
            // Arrange
            var repo = new FakeChatRepository();
            var handler = new ServiceHandler(
                repo,
                new FakeEnterpriseContextProvider("ent"),
                new FakePdfLinkContextProvider("pdf"),
                new FakeAiClient("ok"),
                new TestClock(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero)));

            // Act + Assert
            await Assert.ThrowsAsync<ArgumentException>(() => handler.SendAsync("  ", CancellationToken.None));
        }

        [Fact]
        public async Task SendAsync_PersistsUserAndAssistant_SavesTwice()
        {
            // Arrange
            var repo = new FakeChatRepository();
            var clock = new TestClock(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero));
            var ai = new FakeAiClient("assistant-reply");
            var handler = new ServiceHandler(
                repo,
                new FakeEnterpriseContextProvider("enterprise ctx"),
                new FakePdfLinkContextProvider("pdf ctx"),
                ai,
                clock);

            // Act
            var result = await handler.SendAsync("hello world", CancellationToken.None);

            // Assert
            Assert.Equal("assistant-reply", result);
            Assert.Equal(2, repo.SavesCount);
            Assert.Equal(2, repo.Items.Count);

            var first = repo.Items[0];
            Assert.Equal("USER", first.Role);
            Assert.Equal("hello world", first.Text);
            Assert.Equal(clock.UtcNow, first.CreatedAt);

            var second = repo.Items[1];
            Assert.Equal("ASSISTANT", second.Role);
            Assert.Equal("assistant-reply", second.Text);
            Assert.Equal(clock.UtcNow, second.CreatedAt);
        }

        [Fact]
        public async Task SendAsync_IncludesSystemPromptWithContexts()
        {
            // Arrange
            var repo = new FakeChatRepository();
            var ai = new FakeAiClient("ok");
            var handler = new ServiceHandler(
                repo,
                new FakeEnterpriseContextProvider("jira-info"),
                new FakePdfLinkContextProvider("pdf-info"),
                ai,
                new TestClock(DateTimeOffset.UtcNow));

            // Act
            await handler.SendAsync("status please", CancellationToken.None);

            // Assert
            Assert.NotNull(ai.LastRequest);
            var msgs = ai.LastRequest!.Messages;
            Assert.True(msgs.Count >= 1, "Expected at least system message");
            var system = msgs[0];
            Assert.Equal("SYSTEM", system.Role);
            Assert.Contains("Enterprise: jira-info", system.Text);
            Assert.Contains("Docs: pdf-info", system.Text);
            Assert.Contains("You are a helpful work assistant", system.Text);
        }

        [Fact]
        public async Task SendAsync_UsesOnlyLast10History_AndIncludesNewUserMessage()
        {
            // Arrange
            var repo = new FakeChatRepository();
            var baseTime = new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);

            // Seed 12 historical messages (older to newer)
            for (int i = 0; i < 12; i++)
            {
                repo.Items.Add(new ChatMessageEntity
                {
                    Id = i + 1,
                    Role = i % 2 == 0 ? "USER" : "ASSISTANT",
                    Text = $"msg-{i}",
                    CreatedAt = baseTime.AddMinutes(i - 12) // older timestamps
                });
            }

            var ai = new FakeAiClient("ok");
            var clock = new TestClock(baseTime);
            var handler = new ServiceHandler(
                repo,
                new FakeEnterpriseContextProvider("e"),
                new FakePdfLinkContextProvider("p"),
                ai,
                clock);

            // Act
            await handler.SendAsync("new-user", CancellationToken.None);

            // Assert
            Assert.NotNull(ai.LastRequest);
            var msgs = ai.LastRequest!.Messages;

            // First is SYSTEM, then 10 history messages (which include the just-added user)
            Assert.Equal(1 + 10, msgs.Count);

            // Ensure the last of the history is the new user message
            var lastHistory = msgs[^1];
            Assert.Equal("USER", lastHistory.Role);
            Assert.Equal("new-user", lastHistory.Text);

            // Ensure only 10 historical messages were sent (not 12+)
            var historyOnly = msgs.Skip(1).ToList();
            Assert.Equal(10, historyOnly.Count);
        }
    }

    // Fakes and test helpers

    internal class FakeChatRepository : IChatRepository
    {
        private int _nextId = 1;
        public List<ChatMessageEntity> Items { get; } = new();
        public int SavesCount { get; private set; }

        public IQueryable<ChatMessageEntity> Query() => Items.AsQueryable();

        public Task<ChatMessageEntity> AddAsync(ChatMessageEntity message, CancellationToken ct = default)
        {
            if (message.Id == 0) message.Id = _nextId++;
            Items.Add(message);
            return Task.FromResult(message);
        }

        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            SavesCount++;
            return Task.FromResult(1);
        }
    }

    internal class FakeEnterpriseContextProvider : IEnterpriseContextProvider
    {
        private readonly string _ctx;
        public FakeEnterpriseContextProvider(string ctx) => _ctx = ctx;
        public Task<string> GetEnterpriseContextAsync(string userQuery, CancellationToken ct = default)
            => Task.FromResult(_ctx);
    }

    internal class FakePdfLinkContextProvider : IPdfLinkContextProvider
    {
        private readonly string _ctx;
        public FakePdfLinkContextProvider(string ctx) => _ctx = ctx;
        public Task<string> GetPdfOrLinkContextAsync(string userQuery, CancellationToken ct = default)
            => Task.FromResult(_ctx);
    }

    internal class FakeAiClient : IExternalAiClient
    {
        private readonly string _response;
        public AiChatRequest? LastRequest { get; private set; }

        public FakeAiClient(string response) => _response = response;

        public Task<AiChatResult> ChatAsync(AiChatRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            return Task.FromResult(new AiChatResult(_response));
        }
    }

    internal class TestClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; private set; }
        public TestClock(DateTimeOffset now) => UtcNow = now;
        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }
}
