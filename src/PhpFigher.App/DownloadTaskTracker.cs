using PhpFigher.Core.Services;

namespace PhpFigher.App;

public sealed class DownloadTaskStatus
{
    public string JobId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public string Stage { get; set; } = "Idle";
    public long BytesReceived { get; set; }
    public long? TotalBytes { get; set; }
    public int? Percent => TotalBytes is > 0
        ? (int)Math.Clamp(BytesReceived * 100L / TotalBytes.Value, 0, 100)
        : null;
    public bool IsRunning { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
    public string? ResultUrl { get; set; }
}

public sealed class DownloadTaskTracker
{
    private readonly object _lock = new();
    private DownloadTaskStatus _current = new();

    public DownloadTaskStatus GetSnapshot()
    {
        lock (_lock)
        {
            return new DownloadTaskStatus
            {
                JobId = _current.JobId,
                Title = _current.Title,
                Version = _current.Version,
                SourceUrl = _current.SourceUrl,
                Stage = _current.Stage,
                BytesReceived = _current.BytesReceived,
                TotalBytes = _current.TotalBytes,
                IsRunning = _current.IsRunning,
                Succeeded = _current.Succeeded,
                Error = _current.Error,
                ResultUrl = _current.ResultUrl
            };
        }
    }

    public bool TryStart(string title, string version, string sourceUrl, out string jobId)
    {
        lock (_lock)
        {
            if (_current.IsRunning)
            {
                jobId = _current.JobId;
                return false;
            }

            jobId = Guid.NewGuid().ToString("N")[..8];
            _current = new DownloadTaskStatus
            {
                JobId = jobId,
                Title = title,
                Version = version,
                SourceUrl = sourceUrl,
                Stage = "Starting...",
                IsRunning = true,
                Succeeded = false
            };
            return true;
        }
    }

    public void UpdateMeta(string version, string sourceUrl, string stage)
    {
        lock (_lock)
        {
            _current.Version = version;
            _current.SourceUrl = sourceUrl;
            _current.Stage = stage;
        }
    }

    public void ReportProgress(DownloadProgress progress)
    {
        lock (_lock)
        {
            if (progress.TotalBytes.HasValue || progress.BytesReceived > 0)
            {
                _current.BytesReceived = progress.BytesReceived;
                _current.TotalBytes = progress.TotalBytes;
            }
            _current.Stage = progress.Message;
        }
    }

    public void SetStage(string stage)
    {
        lock (_lock)
        {
            _current.Stage = stage;
        }
    }

    public void Complete(string stage, string? resultUrl = null)
    {
        lock (_lock)
        {
            _current.IsRunning = false;
            _current.Succeeded = true;
            _current.Stage = stage;
            _current.ResultUrl = resultUrl;
            if (_current.TotalBytes.HasValue)
            {
                _current.BytesReceived = _current.TotalBytes.Value;
            }
        }
    }

    public void Fail(string error)
    {
        lock (_lock)
        {
            _current.IsRunning = false;
            _current.Succeeded = false;
            _current.Stage = "Failed";
            _current.Error = error;
        }
    }
}
