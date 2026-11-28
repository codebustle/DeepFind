using DeepFind.Core;
using DeepFind.Search;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Store;
using Lucene.Net.Util;
using Xunit;

namespace DeepFind.Tests;

public sealed class ModifiedDateOrdering : IDisposable
{
    private readonly string workspace = System.IO.Directory.CreateTempSubdirectory("deepfind-date-test-").FullName;
    private string PathOf(string name) => Path.Combine(workspace, name);

    [Theory]
    [InlineData(SortOrder.ModifiedOldest)]
    [InlineData(SortOrder.Modified)]
    public void UnknownDatesAreLastAcrossPagesAndExistingIndexIsNotRewritten(SortOrder order)
    {
        var indexPath = PathOf("index");
        var oldTicks = new DateTime(2020, 2, 29, 12, 0, 0, DateTimeKind.Utc).Ticks;
        var newTicks = new DateTime(2025, 11, 27, 12, 0, 0, DateTimeKind.Utc).Ticks;
        var entries = new (string Name, long Ticks)[]
        {
            ("z-old.txt", oldTicks), ("b-new.txt", newTicks), ("a-new.txt", newTicks),
            ("c-zero.txt", 0), ("d-negative.txt", long.MinValue),
            ("e-out-of-range.txt", long.MaxValue)
        };
        using (var original = new LuceneSearchIndex(indexPath))
        {
            foreach (var entry in entries)
            {
                original.Upsert(new(new(PathOf(entry.Name), 1, entry.Ticks), [new("sortfixture")]));
                original.Commit();
            }
        }

        // Model an older document with no stored modification field at all.
        using (var directory = FSDirectory.Open(new DirectoryInfo(indexPath)))
        using (var analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48))
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)))
        {
            var path = PathOf("f-missing.txt");
            writer.AddDocument(new Document
            {
                new StringField("id", path.GetFullPathKey(), Field.Store.YES),
                new StoredField("originalPath", path),
                new Int64Field("size", 1, Field.Store.YES),
                new StoredField("parts", "[]")
            });
            writer.Commit();
        }

        using var reopened = new LuceneSearchIndex(indexPath);
        string[] expected = order == SortOrder.ModifiedOldest
            ? ["z-old.txt", "a-new.txt", "b-new.txt", "c-zero.txt", "d-negative.txt", "e-out-of-range.txt", "f-missing.txt"]
            : ["a-new.txt", "b-new.txt", "z-old.txt", "c-zero.txt", "d-negative.txt", "e-out-of-range.txt", "f-missing.txt"];

        // Check the original problematic order before reading the missing field.
        // A two-hit first page must contain only actual dated documents.
        var first = reopened.Search(new("", FileFilter.All, order, 2, 1), CancellationToken.None);
        Assert.Equal(expected.Take(2), first.Hits.Select(hit => Path.GetFileName(hit.File.Path)));

        var names = new List<string>();
        for (int page = 1; page <= 4; ++page)
        {
            var result = reopened.Search(new("", FileFilter.All, order, 2, page), CancellationToken.None);
            Assert.Equal(7, result.Total);
            Assert.Equal(page, result.Page);
            names.AddRange(result.Hits.Select(hit => Path.GetFileName(hit.File.Path)));
        }
        Assert.Equal(expected, names);
        var full = reopened.Search(new("", FileFilter.All, order, 20), CancellationToken.None);
        Assert.Equal(expected, full.Hits.Select(hit => Path.GetFileName(hit.File.Path)));

        // A sort is a read operation: retain original raw metadata on disk.
        var versions = reopened.GetVersions();
        foreach (var entry in entries)
            Assert.Equal(entry.Ticks, versions[PathOf(entry.Name).GetFullPathKey()].ModifiedTicks);
        Assert.Equal(0, versions[PathOf("f-missing.txt").GetFullPathKey()].ModifiedTicks);
    }

    public void Dispose() => System.IO.Directory.Delete(workspace, recursive: true);
}
