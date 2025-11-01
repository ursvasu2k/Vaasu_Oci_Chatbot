using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Vaasu_Oci_Chatbot.DataAccess
{
    // Entity
    public class ChatMessageEntity
    {
        public int Id { get; set; }
        public string Role { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    }

    // Abstraction over DbContext for DIP and testability
    public interface IAppDbContext
    {
        DbSet<ChatMessageEntity> ChatMessages { get; }
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    }

    // EF Core DbContext
    public class AppDbContext : DbContext, IAppDbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<ChatMessageEntity> ChatMessages => Set<ChatMessageEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ChatMessageEntity>(e =>
            {
                e.ToTable("ChatMessages");
                e.HasKey(x => x.Id);
                e.Property(x => x.Role).IsRequired().HasMaxLength(32);
                e.Property(x => x.Text).IsRequired();
                e.Property(x => x.CreatedAt).IsRequired();
                e.HasIndex(x => x.CreatedAt);
            });

            base.OnModelCreating(modelBuilder);
        }
    }

    // Generic repository (simple and pragmatic)
    public interface IRepository<T> where T : class
    {
        IQueryable<T> Query();
        Task<T> AddAsync(T entity, CancellationToken ct = default);
        Task<int> SaveChangesAsync(CancellationToken ct = default);
    }

    public class EfRepository<T> : IRepository<T> where T : class
    {
        private readonly DbContext _db;

        public EfRepository(DbContext db)
        {
            _db = db;
        }

        public IQueryable<T> Query() => _db.Set<T>().AsQueryable();

        public async Task<T> AddAsync(T entity, CancellationToken ct = default)
        {
            await _db.Set<T>().AddAsync(entity, ct);
            return entity;
        }

        public Task<int> SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
    }

    // Chat-specific repository interface to keep Service layer independent of EF
    public interface IChatRepository
    {
        IQueryable<ChatMessageEntity> Query();
        Task<ChatMessageEntity> AddAsync(ChatMessageEntity message, CancellationToken ct = default);
        Task<int> SaveChangesAsync(CancellationToken ct = default);
    }

    public class ChatRepository : IChatRepository
    {
        private readonly IAppDbContext _ctx;

        public ChatRepository(IAppDbContext ctx)
        {
            _ctx = ctx;
        }

        public IQueryable<ChatMessageEntity> Query() => _ctx.ChatMessages.AsQueryable();

        public async Task<ChatMessageEntity> AddAsync(ChatMessageEntity message, CancellationToken ct = default)
        {
            await _ctx.ChatMessages.AddAsync(message, ct);
            return message;
        }

        public Task<int> SaveChangesAsync(CancellationToken ct = default) => _ctx.SaveChangesAsync(ct);
    }
}
