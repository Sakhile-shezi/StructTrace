using Microsoft.EntityFrameworkCore;
using StructTrace.Web.Data;
using StructTrace.Web.Models;

namespace StructTrace.Web.Services.Documents;

public interface IDocumentStore
{
    Task<List<StudyDocument>> ListAsync(string? topic = null, CancellationToken ct = default);
    Task<StudyDocument?> FindAsync(int id, CancellationToken ct = default);
    Task<byte[]?> ReadAsync(int id, CancellationToken ct = default);
    Task<long> UsedBytesAsync(CancellationToken ct = default);
    Task AddAsync(StudyDocument document, byte[] content, CancellationToken ct = default);
    Task UpdateAsync(StudyDocument document, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

/// <summary>Keeps the PDFs in Neon PostgreSQL.</summary>
public sealed class EfDocumentStore : IDocumentStore
{
    // The normal limit is 30 seconds, which a large PDF can pass on a slow internet connection.
    private static readonly TimeSpan FileTimeout = TimeSpan.FromMinutes(5);

    private readonly ApplicationDbContext _db;

    public EfDocumentStore(ApplicationDbContext db) => _db = db;

    public Task<List<StudyDocument>> ListAsync(string? topic = null, CancellationToken ct = default) =>
        _db.StudyDocuments.AsNoTracking()
            .Where(d => topic == null || d.Topic == topic)
            .OrderBy(d => d.Title)
            .ToListAsync(ct);

    public Task<StudyDocument?> FindAsync(int id, CancellationToken ct = default) =>
        _db.StudyDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);

    public Task<byte[]?> ReadAsync(int id, CancellationToken ct = default)
    {
        _db.Database.SetCommandTimeout(FileTimeout);
        return _db.StudyDocumentFiles.AsNoTracking()
            .Where(f => f.StudyDocumentId == id)
            .Select(f => (byte[]?)f.Content)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<long> UsedBytesAsync(CancellationToken ct = default) =>
        await _db.StudyDocuments.SumAsync(d => (long?)d.SizeBytes, ct) ?? 0;

    public async Task AddAsync(StudyDocument document, byte[] content, CancellationToken ct = default)
    {
        _db.Database.SetCommandTimeout(FileTimeout);
        _db.StudyDocumentFiles.Add(new StudyDocumentFile { Document = document, Content = content });
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(StudyDocument document, CancellationToken ct = default)
    {
        _db.StudyDocuments.Update(document);
        await _db.SaveChangesAsync(ct);
    }

    // The file is deleted with it (see ApplicationDbContext).
    public Task DeleteAsync(int id, CancellationToken ct = default) =>
        _db.StudyDocuments.Where(d => d.Id == id).ExecuteDeleteAsync(ct);
}
