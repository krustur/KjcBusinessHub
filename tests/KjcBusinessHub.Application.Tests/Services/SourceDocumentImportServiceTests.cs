using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KjcBusinessHub.Application.Entities;
using KjcBusinessHub.Application.Enums;
using KjcBusinessHub.Application.Interfaces;
using KjcBusinessHub.Application.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace KjcBusinessHub.Application.Tests.Services;

public sealed class SourceDocumentImportServiceTests : IDisposable
{
    private const string Content = "invoice content";
    private const string OldPath = "2025-01/2025-01-15 Invoice.pdf";
    private const string NewPath = "2025-02/2025-01-15 Invoice.pdf";

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(), "KjcBusinessHub.Tests", Guid.NewGuid().ToString("N"));
    private readonly InMemorySourceDocumentRepository _repository = new();
    private readonly SourceDocumentImportService _sut;

    public SourceDocumentImportServiceTests()
    {
        Directory.CreateDirectory(_folder);
        _sut = new SourceDocumentImportService(_repository, NullLogger<SourceDocumentImportService>.Instance);
    }

    [Fact]
    public async Task Moving_a_file_while_offline_updates_the_path_and_keeps_the_status()
    {
        var doc = _repository.Seed(OldPath, SourceDocumentStatus.Active, amount: 100m);
        WriteFile(NewPath);

        await _sut.ImportAsync(_folder);

        var only = Assert.Single(_repository.Documents);
        Assert.Same(doc, only);
        Assert.Equal(NewPath, only.FileSubPath);
        Assert.Equal(SourceDocumentStatus.Active, only.Status);
    }

    [Theory]
    [InlineData(100, SourceDocumentStatus.Active)]
    [InlineData(null, SourceDocumentStatus.New)]
    public async Task Reappearing_file_flagged_RemovedFromDisk_restores_its_working_status(
        int? amount, SourceDocumentStatus expected)
    {
        _repository.Seed(OldPath, SourceDocumentStatus.RemovedFromDisk, amount);
        WriteFile(NewPath);

        await _sut.ImportAsync(_folder);

        var only = Assert.Single(_repository.Documents);
        Assert.Equal(NewPath, only.FileSubPath);
        Assert.Equal(expected, only.Status);
    }

    [Fact]
    public async Task Reappearing_file_confirmed_Removed_by_the_user_becomes_Revived()
    {
        _repository.Seed(OldPath, SourceDocumentStatus.Removed, amount: 100m);
        WriteFile(NewPath);

        await _sut.ImportAsync(_folder);

        var only = Assert.Single(_repository.Documents);
        Assert.Equal(NewPath, only.FileSubPath);
        Assert.Equal(SourceDocumentStatus.Revived, only.Status);
    }

    [Fact]
    public async Task Copy_with_identical_content_is_added_as_a_new_document()
    {
        _repository.Seed(OldPath, SourceDocumentStatus.Active, amount: 100m);
        WriteFile(OldPath);
        WriteFile(NewPath);

        await _sut.ImportAsync(_folder);

        Assert.Equal(2, _repository.Documents.Count);
        Assert.Contains(_repository.Documents, d => d.FileSubPath == OldPath && d.Status == SourceDocumentStatus.Active);
        Assert.Contains(_repository.Documents, d => d.FileSubPath == NewPath && d.Status == SourceDocumentStatus.New);
    }

    private void WriteFile(string subPath)
    {
        var fullPath = Path.Combine(_folder, subPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, Content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class InMemorySourceDocumentRepository : ISourceDocumentRepository
    {
        public List<SourceDocument> Documents { get; } = [];

        public SourceDocument Seed(string subPath, SourceDocumentStatus status, decimal? amount)
        {
            var doc = new SourceDocument
            {
                Id = Guid.NewGuid(),
                FileSubPath = subPath,
                FileHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Content))),
                FileNameDate = new DateOnly(2025, 1, 15),
                Description = "Invoice",
                Amount = amount,
                Status = status,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            Documents.Add(doc);
            return doc;
        }

        public Task<IReadOnlyList<SourceDocument>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SourceDocument>>(Documents.ToList());

        public Task<SourceDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Documents.SingleOrDefault(d => d.Id == id));

        public Task<SourceDocument?> FindByFileSubPathAsync(string fileSubPath, CancellationToken cancellationToken = default)
            => Task.FromResult(Documents.SingleOrDefault(d => d.FileSubPath == fileSubPath));

        public Task<IReadOnlyList<SourceDocument>> FindByFileHashAsync(string fileHash, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SourceDocument>>(Documents.Where(d => d.FileHash == fileHash).ToList());

        public Task AddAsync(SourceDocument sourceDocument, CancellationToken cancellationToken = default)
        {
            Documents.Add(sourceDocument);
            return Task.CompletedTask;
        }

        public Task UpdateAsync(SourceDocument sourceDocument, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
