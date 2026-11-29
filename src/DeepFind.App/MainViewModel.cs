using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using DeepFind.Core;
using DeepFind.Indexing;
using DeepFind.Infrastructure;
using DeepFind.Search;
using Serilog;

namespace DeepFind.App;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SettingsStore store;
    private readonly LuceneSearchIndex index;
    private readonly TrackingStore tracking;
    private readonly IndexCoordinator coordinator;
    private readonly CancellationTokenSource closing = new();
    private CancellationTokenSource? scanCancellation;
    private CancellationTokenSource? searchCancellation;
    private Task? scanTask;
    private Task? searchTask;
    private IReadOnlyDictionary<string, FileState> states = new Dictionary<string, FileState>();
    private readonly bool rebuildOnStart;
    private string query = "";
    private FileFilter filter;
    private SortOrder sort;
    private string searchMessage = "";
    private string indexMessage = "";
    private IReadOnlyList<ResultRow> results = [];
    private int total;
    private int page = 1;
    private bool searching;

    public MainViewModel(SettingsStore store, Settings settings, string indexDirectory, bool rebuildOnStart = false)
    {
        this.store = store;
        this.rebuildOnStart = rebuildOnStart;
        Settings = settings with { PageSize = PageSizes.Contains(settings.PageSize) ? settings.PageSize : 250 };
        IndexDirectory = indexDirectory;
        tracking = new(indexDirectory);
        index = new(Path.Combine(indexDirectory, "Search"));
        coordinator = new(index, tracking);
        states = tracking.Load();
    }

    public Settings Settings { get; private set; }
    public string IndexDirectory { get; }
    public string StartupLocation => store.IndexDirectory(Settings);
    public IReadOnlyList<FileState> Issues => states.Values.Where(state => state.Issue is not null)
        .OrderBy(state => state.File.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    public bool Busy => scanTask is { IsCompleted: false };
    public string Query { get => query; set { if (Set(ref query, value)) ResetPageAndSearch(true); } }
    public FileFilter Filter { get => filter; set { if (Set(ref filter, value)) ResetPageAndSearch(false); } }
    public SortOrder Sort { get => sort; set { if (Set(ref sort, value)) ResetPageAndSearch(false); } }
    public static int[] PageSizes { get; } = [50, 100, 250, 500, 1000];
    public int PageSize
    {
        get => Settings.PageSize;
        set
        {
            if (!PageSizes.Contains(value) || value == PageSize) return;
            if (SavePresentation(Settings with { PageSize = value })) ResetPageAndSearch(false);
        }
    }
    public int Page => page;
    public int PageCount => total == 0 ? 0 : (total - 1) / PageSize + 1;
    public string PageLabel => PageCount == 0 ? "Page 0 / 0" : $"Page {Page:N0} / {PageCount:N0}";
    public bool CanPrevious => !searching && Page > 1;
    public bool CanNext => !searching && Page < PageCount;
    public bool ShowPath { get => Settings.ShowPath; set => SavePresentation(Settings with { ShowPath = value }); }
    public bool ShowLocation { get => Settings.ShowLocation; set => SavePresentation(Settings with { ShowLocation = value }); }
    public bool ShowExcerpt { get => Settings.ShowExcerpt; set => SavePresentation(Settings with { ShowExcerpt = value }); }
    public bool ShowModified { get => Settings.ShowModified; set => SavePresentation(Settings with { ShowModified = value }); }

    public void RestoreView() => SavePresentation(Settings with
    { ShowPath = true, ShowLocation = true, ShowExcerpt = true, ShowModified = true });

    public bool SetTheme(string theme) => SavePresentation(Settings with { Theme = theme });

    private bool SavePresentation(Settings settings)
    {
        if (settings == Settings) return false;
        try
        {
            store.Save(settings);
            Settings = settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Could not save result preferences with {ErrorType}", error.GetType().Name);
            System.Windows.MessageBox.Show("Result preferences could not be saved.", "DeepFind");
            return false;
        }
        foreach (var name in new[] { nameof(Settings), nameof(PageSize), nameof(ShowPath), nameof(ShowLocation),
            nameof(ShowExcerpt), nameof(ShowModified) })
            Changed(name);
        return true;
    }
    public void Navigate(int requested)
    {
        if (searching || PageCount == 0) return;
        var target = Math.Clamp(requested, 1, PageCount);
        if (target == page) return;
        QueueSearch(false, target);
    }

    private void ResetPageAndSearch(bool delay)
    {
        page = 1;
        total = 0;
        Results = [];
        SearchMessage = "Searching…";
        QueueSearch(delay);
    }

    private void NotifyPaging()
    {
        foreach (var name in new[] { nameof(ResultCount), nameof(Page), nameof(PageCount), nameof(PageLabel),
            nameof(CanPrevious), nameof(CanNext) })
            Changed(name);
    }
    public IReadOnlyList<ResultRow> Results { get => results; private set => Set(ref results, value); }
    public string SearchMessage { get => searchMessage; private set => Set(ref searchMessage, value); }
    public string IndexMessage { get => indexMessage; private set => Set(ref indexMessage, value); }
    public string ResultCount => searching ? "Searching…" : total == 0 ? "0 results"
        : $"{(page - 1) * PageSize + 1:N0}–{(page - 1) * PageSize + Results.Count:N0} of {total:N0} results";
    public bool HasFolders => Settings.Folders.Length > 0;
    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task StartAsync()
    {
        // Startup opens the saved index; never resume a previous source scan implicitly.
        // Only a genuinely new index receives its initial scan automatically.
        IndexMessage = IdleIndexMessage();
        QueueSearch(delay: false);
        if (HasFolders && !Settings.Paused && (rebuildOnStart || !tracking.HasStartedScan()))
            await RunIndexAsync();
    }

    private string IdleIndexMessage() => Settings.Paused ? "Index paused" : !HasFolders ? ""
        : tracking.HasPendingScan() ? "Index update pending · Update now to continue"
        : "Saved index ready · Update now when needed";

    public void QueueSearch(bool delay, int? requestedPage = null)
    {
        if (closing.IsCancellationRequested)
            return;
        searchCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        searchCancellation = cancellation;
        var previous = searchTask;
        searching = true;
        NotifyPaging();
        searchTask = SearchAsync(new(Query, Filter, Sort, PageSize, requestedPage ?? page), delay, cancellation, previous);
    }

    public void CancelSearch() => searchCancellation?.Cancel();
    public string ReadPreview(SearchHit hit) => index.ReadPreview(hit);

    private async Task SearchAsync(SearchRequest request, bool delay, CancellationTokenSource owner, Task? previous)
    {
        // Start after QueueSearch assigns the current task, even when there is no delay.
        await Task.Yield();
        using (owner)
        try
        {
            if (previous is not null)
                await previous;
            var token = owner.Token;
            if (delay)
                await Task.Delay(200, token);
            var found = HasFolders
                ? await Task.Run(() => index.Search(request, token), token)
                : new SearchResults(0, []);
            token.ThrowIfCancellationRequested();
            Results = found.Hits.Select(hit => new ResultRow(hit,
                states.TryGetValue(hit.File.Id, out var state) && state.Unavailable)).ToArray();
            total = found.Total;
            page = found.Page;
            SearchMessage = !HasFolders ? "Add a folder to start searching your files."
                : total == 0 ? Busy ? "Indexing is in progress." : request.Query.Length > 0
                    ? "No matching files." : "No indexed files to show."
                : "";
            NotifyPaging();
        }
        catch (OperationCanceledException) { if (ReferenceEquals(searchCancellation, owner) && total == 0) SearchMessage = "Search cancelled."; }
        catch (Exception error)
        {
            Results = [];
            total = 0;
            page = 1;
            NotifyPaging();
            if (error is not FormatException)
                Log.Warning("Search failed with {ErrorType}", error.GetType().Name);
            SearchMessage = error is FormatException ? error.Message : "Search could not read the local index.";
        }
        finally
        {
            if (ReferenceEquals(searchCancellation, owner))
            {
                searchCancellation = null;
                searching = false;
                NotifyPaging();
            }
        }
    }

    public async Task ApplySettingsAsync(Settings settings)
    {
        var requiresScan = !Settings.Folders.SequenceEqual(settings.Folders) ||
            !Settings.Exclusions.SequenceEqual(settings.Exclusions) ||
            Settings.MaxMegabytes != settings.MaxMegabytes ||
            Settings.IncludeOtherFiles != settings.IncludeOtherFiles;
        if (!requiresScan)
        {
            store.Save(settings);
            Settings = settings;
            Changed(nameof(Settings));
            return;
        }
        var firstFolders = !HasFolders && settings.Folders.Length > 0;
        await StopScanAsync();
        store.Save(settings);
        Settings = settings;
        if (HasFolders) tracking.RequestScan();
        Changed(nameof(Settings));
        Changed(nameof(HasFolders));
        await RunIndexAsync(pruneOnly: true, surfaceErrors: true);
        if (firstFolders && !Settings.Paused)
            _ = RunIndexAsync();
    }

    public async Task SetPausedAsync(bool paused)
    {
        var settings = Settings with { Paused = paused };
        store.Save(settings);
        Settings = settings;
        Changed(nameof(Settings));
        if (paused)
        {
            await StopScanAsync();
            IndexMessage = "Index paused";
        }
        if (!paused)
            _ = RunIndexAsync();
    }

    public async Task ResetIndexAsync(bool rebuild)
    {
        await StopScanAsync();
        await coordinator.ClearAsync(closing.Token);
        states = tracking.Load();
        Changed(nameof(Issues));
        QueueSearch(delay: false);
        if (!rebuild)
            await SetPausedAsync(true);
        if (rebuild)
        {
            if (Settings.Paused)
                await SetPausedAsync(false);
            else
                _ = RunIndexAsync();
        }
    }

    public Task UpdateAsync(string? retryPath = null) => RunIndexAsync(retryPath: retryPath);

    private Task RunIndexAsync(bool pruneOnly = false, string? retryPath = null,
        bool surfaceErrors = false)
    {
        if (closing.IsCancellationRequested || Busy || (!pruneOnly && Settings.Paused))
            return Task.CompletedTask;
        scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        scanTask = ScanAsync(pruneOnly, retryPath, scanCancellation, surfaceErrors);
        return scanTask;
    }

    private async Task ScanAsync(bool pruneOnly, string? retryPath,
        CancellationTokenSource owner, bool surfaceErrors)
    {
        await Task.Yield();
        using (owner)
        try
        {
            Changed(nameof(Busy));
            var token = owner.Token;
            // Prevent recursive indexing when a selected folder contains DeepFind's application data.
            var effective = Settings with
            {
                Exclusions = Settings.Exclusions.Concat(new[] { store.DataDirectory, IndexDirectory, StartupLocation })
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            };
            if (pruneOnly)
                await coordinator.PruneAsync(effective, token);
            else
            {
                IndexMessage = !HasFolders ? "" : await Task.Run(tracking.HasPendingScan, token)
                    ? "Resuming pending index update" : "Checking indexed folders";
                var progress = new Progress<IndexProgress>(value =>
                {
                    if (!ReferenceEquals(scanCancellation, owner)) return;
                    if (value.Message == "Indexing files")
                        IndexMessage = $"Indexing new/changed files · {value.Updated:N0} processed · {value.Processed:N0} checked";
                    else if (value.Message == "Checking indexed folders")
                        IndexMessage = $"Checking indexed folders · {value.Processed:N0} checked";
                    else if (value.Message == "Index is up to date")
                        Log.Information("Index reconciliation completed: {Checked} checked, {Updated} new or changed, {Notices} notices",
                            value.Processed, value.Updated, value.Errors);
                });
                await coordinator.ReconcileAsync(effective, progress, token, retryPath: retryPath);
            }

            states = await Task.Run(tracking.Load, token);
            Changed(nameof(Issues));
            var issues = states.Values.Count(state => state.Issue is not null);
            var unavailable = states.Values.Count(state => state.Unavailable);
            IndexMessage = pruneOnly ? IdleIndexMessage() : Settings.Paused ? "Index paused" : !HasFolders ? "" : issues == 0
                ? "Index up to date" : unavailable > 0
                    ? $"Source unavailable · {issues:N0} file notices" : $"Index updated · {issues:N0} file notices";
        }
        catch (OperationCanceledException) { IndexMessage = Settings.Paused ? "Index paused" : IndexMessage; }
        catch (Exception error)
        {
            Log.Error("Index update failed with {ErrorType}", error.GetType().Name);
            IndexMessage = "Index update failed. Retry from Settings.";
            if (surfaceErrors)
                throw;
        }
        finally
        {
            if (ReferenceEquals(scanCancellation, owner))
                scanCancellation = null;
            scanTask = null;
            Changed(nameof(Busy));
            QueueSearch(delay: false);
        }
    }

    private async Task StopScanAsync()
    {
        scanCancellation?.Cancel();
        if (scanTask is { } task)
            await task;
    }

    public async Task CloseAsync()
    {
        closing.Cancel();
        await StopScanAsync();
        if (searchTask is { } current)
            await current;
        index.Dispose();
        closing.Dispose();
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(name);
        return true;
    }

    private void Changed(string? name) => PropertyChanged?.Invoke(this, new(name));
}

public sealed record ResultRow(SearchHit Hit, bool Unavailable)
{
    public string Name => Path.GetFileName(Hit.File.Path);
    public string PathText => Unavailable ? $"{Hit.File.Path} · Unavailable" : Hit.File.Path;
    public string Location => Hit.Location is null ? "" : $"{Hit.Location}  ·  ";
    public string MatchLocation => Hit.Location ?? "";
    public string FormatLabel => string.IsNullOrWhiteSpace(Hit.File.Extension) ? "FILE" : Hit.File.Extension.ToUpperInvariant();
    public string FormatIcon => Hit.File.Extension switch
    {
        "pdf" => "PDF", "docx" => "W", "xlsx" => "X", "csv" => "CSV", "pptx" => "P",
        "txt" => "TXT", "md" => "MD", "html" or "htm" => "HTML", _ => "FILE"
    };
    public string ModifiedText => Hit.File.ModifiedTicks > 0 && Hit.File.ModifiedTicks <= DateTime.MaxValue.Ticks
        ? "Modified: " + new DateTime(Hit.File.ModifiedTicks, DateTimeKind.Utc).ToLocalTime().ToString("g")
        : "Modified: Unknown";
}
