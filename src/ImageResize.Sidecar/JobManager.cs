using System.Collections.Concurrent;
using System.Threading.Channels;
using ImageResize.Core.Batch;

namespace ImageResize.Sidecar;

internal sealed record JobSnapshot(
    string JobId,
    string Status,
    bool IsPaused,
    int Completed,
    int Total,
    int Succeeded,
    int Failed,
    int Skipped,
    string? CurrentFile,
    long OriginalBytesTotal,
    long OutputBytesTotal,
    long ElapsedMs,
    long EtaMs,
    BatchSummary? Summary,
    string? Error);

internal sealed record JobStreamEvent(string Kind, JobSnapshot Snapshot);

internal sealed class JobManager(BatchImageProcessor processor, SidecarStateStore stateStore) : IDisposable
{
    private readonly ConcurrentDictionary<string, TrackedJob> _jobs = new(StringComparer.Ordinal);

    public JobSnapshot StartJob(BatchResizeRequest request)
    {
        var jobId = Guid.NewGuid().ToString("N")[..12];
        var discoveredCount = BatchFileHelpers.DiscoverImages(request.InputPaths, request.IncludeSubfolders).Count;

        var enriched = request with
        {
            UndoRootDirectory = stateStore.UndoDir
        };

        var tracked = new TrackedJob(jobId, discoveredCount);
        _jobs[jobId] = tracked;

        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<BatchProgressUpdate>(update => tracked.OnProgress(update));
                var summary = await processor.ExecuteAsync(
                    jobId,
                    enriched,
                    progress,
                    tracked.PauseController,
                    tracked.Cts.Token).ConfigureAwait(false);

                tracked.OnCompleted(summary);
            }
            catch (OperationCanceledException)
            {
                tracked.OnFailed("Job cancelled.", cancelled: true);
            }
            catch (Exception ex)
            {
                tracked.OnFailed(ex.Message, cancelled: false);
            }
        });

        return tracked.GetSnapshot();
    }

    public JobSnapshot? GetJob(string jobId)
        => _jobs.TryGetValue(jobId, out var job) ? job.GetSnapshot() : null;

    public bool HasActiveJobs()
        => _jobs.Values.Any(j => j.IsRunning);

    public bool PauseJob(string jobId)
        => _jobs.TryGetValue(jobId, out var job) && job.Pause();

    public bool ResumeJob(string jobId)
        => _jobs.TryGetValue(jobId, out var job) && job.Resume();

    public bool CancelJob(string jobId)
        => _jobs.TryGetValue(jobId, out var job) && job.Cancel();

    public async Task<UndoResult?> UndoJobAsync(string jobId, CancellationToken ct)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
            return null;

        var manifestPath = job.ConsumeUndoManifestPath();
        if (string.IsNullOrEmpty(manifestPath) || !File.Exists(manifestPath))
            return null;

        return await BatchImageProcessor.UndoAsync(manifestPath, ct).ConfigureAwait(false);
    }

    public ChannelReader<JobStreamEvent>? Subscribe(string jobId, out IDisposable? subscription)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
        {
            subscription = null;
            return null;
        }

        return job.Subscribe(out subscription);
    }

    public void CancelAllActive()
    {
        foreach (var job in _jobs.Values)
            job.Cancel();
    }

    public void Dispose()
    {
        CancelAllActive();
        foreach (var job in _jobs.Values)
            job.Dispose();
    }

    private sealed class TrackedJob : IDisposable
    {
        private readonly Lock _gate = new();
        private readonly List<Channel<JobStreamEvent>> _subscribers = [];
        private JobSnapshot _snapshot;
        private string? _undoManifestPath;

        public CancellationTokenSource Cts { get; } = new();
        public PauseController PauseController { get; } = new();

        public bool IsRunning
        {
            get
            {
                lock (_gate)
                    return _snapshot.Status is "running" or "paused";
            }
        }

        public TrackedJob(string jobId, int total)
        {
            _snapshot = new JobSnapshot(
                jobId, "running", false, 0, total, 0, 0, 0, null, 0, 0, 0, 0, null, null);
        }

        public JobSnapshot GetSnapshot()
        {
            lock (_gate)
                return _snapshot;
        }

        public bool Pause()
        {
            lock (_gate)
            {
                if (_snapshot.Status != "running")
                    return false;
                PauseController.Pause();
                _snapshot = _snapshot with { Status = "paused", IsPaused = true };
                BroadcastLocked(new JobStreamEvent("paused", _snapshot));
                return true;
            }
        }

        public bool Resume()
        {
            lock (_gate)
            {
                if (_snapshot.Status != "paused")
                    return false;
                PauseController.Resume();
                _snapshot = _snapshot with { Status = "running", IsPaused = false };
                BroadcastLocked(new JobStreamEvent("resumed", _snapshot));
                return true;
            }
        }

        public bool Cancel()
        {
            lock (_gate)
            {
                if (_snapshot.Status is not ("running" or "paused"))
                    return false;
                PauseController.Resume();
                try { Cts.Cancel(); } catch (ObjectDisposedException) { }
                return true;
            }
        }

        public string? ConsumeUndoManifestPath()
        {
            lock (_gate)
            {
                var path = _undoManifestPath;
                _undoManifestPath = null;
                if (_snapshot.Summary is not null)
                    _snapshot = _snapshot with { Summary = _snapshot.Summary with { CanUndo = false, UndoManifestPath = null } };
                return path;
            }
        }

        public void OnProgress(BatchProgressUpdate u)
        {
            lock (_gate)
            {
                if (_snapshot.Status is not ("running" or "paused"))
                    return;

                _snapshot = _snapshot with
                {
                    Completed = u.Completed,
                    Total = u.Total,
                    Succeeded = u.Succeeded,
                    Failed = u.Failed,
                    Skipped = u.Skipped,
                    CurrentFile = u.CurrentFile,
                    OriginalBytesTotal = u.OriginalBytesTotal,
                    OutputBytesTotal = u.OutputBytesTotal,
                    ElapsedMs = u.ElapsedMs,
                    EtaMs = u.EtaMs
                };

                BroadcastLocked(new JobStreamEvent("progress", _snapshot));
            }
        }

        public void OnCompleted(BatchSummary summary)
        {
            lock (_gate)
            {
                var status = summary.Cancelled ? "cancelled" : "completed";
                _undoManifestPath = summary.UndoManifestPath;
                _snapshot = _snapshot with
                {
                    Status = status,
                    IsPaused = false,
                    Completed = summary.Succeeded + summary.Failed + summary.Skipped,
                    Total = summary.Total,
                    Succeeded = summary.Succeeded,
                    Failed = summary.Failed,
                    Skipped = summary.Skipped,
                    OriginalBytesTotal = summary.OriginalBytesTotal,
                    OutputBytesTotal = summary.OutputBytesTotal,
                    ElapsedMs = summary.ElapsedMs,
                    EtaMs = 0,
                    Summary = summary
                };

                BroadcastLocked(new JobStreamEvent(status, _snapshot), completeChannels: true);
            }
        }

        public void OnFailed(string error, bool cancelled)
        {
            lock (_gate)
            {
                var status = cancelled ? "cancelled" : "failed";
                _snapshot = _snapshot with { Status = status, IsPaused = false, Error = error };
                BroadcastLocked(new JobStreamEvent(status, _snapshot), completeChannels: true);
            }
        }

        public ChannelReader<JobStreamEvent> Subscribe(out IDisposable subscription)
        {
            var channel = Channel.CreateUnbounded<JobStreamEvent>();
            lock (_gate)
            {
                channel.Writer.TryWrite(new JobStreamEvent("snapshot", _snapshot));
                if (_snapshot.Status is "completed" or "cancelled" or "failed")
                {
                    channel.Writer.TryComplete();
                }
                else
                {
                    _subscribers.Add(channel);
                }
            }

            subscription = new Subscription(this, channel);
            return channel.Reader;
        }

        private void Unsubscribe(Channel<JobStreamEvent> ch)
        {
            lock (_gate)
                _subscribers.Remove(ch);
        }

        private void BroadcastLocked(JobStreamEvent evt, bool completeChannels = false)
        {
            foreach (var ch in _subscribers)
            {
                ch.Writer.TryWrite(evt);
                if (completeChannels)
                    ch.Writer.TryComplete();
            }

            if (completeChannels)
                _subscribers.Clear();
        }

        public void Dispose() => Cts.Dispose();

        private sealed class Subscription(TrackedJob owner, Channel<JobStreamEvent> ch) : IDisposable
        {
            public void Dispose() => owner.Unsubscribe(ch);
        }
    }
}
