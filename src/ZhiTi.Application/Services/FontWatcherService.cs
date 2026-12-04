using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using ZhiTi.Core.Interfaces;

namespace ZhiTi.Application.Services;

/// <summary>
/// 实时文件系统监听服务：使用防抖 FileSystemWatcher 监听自定义目录与 Vault 托管库，自动增量索引新增字体并清理已删除记录。
/// </summary>
public sealed class FontWatcherService(
    IFontRepository repository,
    IFontScanService scanService,
    ILogger<FontWatcherService> logger) : IDisposable
{
    private static readonly HashSet<string> SupportedExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2",
    };

    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, (long SourceId, DateTime DueUtc)> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private Timer? _debounceTimer;

    public event Action<string>? FontIndexChanged;

    public async Task StartWatchingAsync(CancellationToken ct = default)
    {
        StopWatching();
        var sources = await repository.GetSourcesAsync(ct);

        foreach (var src in sources.Where(s => s.Enabled && s.Kind is "Folder" or "Vault" or "User"))
        {
            if (!Directory.Exists(src.Path)) continue;
            try
            {
                var watcher = new FileSystemWatcher(src.Path)
                {
                    IncludeSubdirectories = src.Recursive,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                };

                long sourceId = src.Id;
                watcher.Created += (_, e) => Enqueue(e.FullPath, sourceId);
                watcher.Changed += (_, e) => Enqueue(e.FullPath, sourceId);
                watcher.Renamed += (_, e) => Enqueue(e.FullPath, sourceId);
                watcher.Deleted += (_, e) => _ = HandleDeletedAsync(e.FullPath);
                _watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not start FileSystemWatcher on {Path}", src.Path);
            }
        }

        _debounceTimer = new Timer(_ => _ = FlushPendingAsync(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public void StopWatching()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = null;
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    private void Enqueue(string fullPath, long sourceId)
    {
        if (!SupportedExts.Contains(Path.GetExtension(fullPath))) return;
        _pending[fullPath] = (sourceId, DateTime.UtcNow.AddMilliseconds(800));
    }

    private async Task FlushPendingAsync()
    {
        if (!await _flushLock.WaitAsync(0)) return;
        try
        {
            DateTime now = DateTime.UtcNow;
            foreach (var kv in _pending.ToArray())
            {
                if (kv.Value.DueUtc > now) continue;
                if (!_pending.TryRemove(kv.Key, out var item)) continue;
                if (!File.Exists(kv.Key)) continue;

                try
                {
                    await scanService.ScanSingleFileAsync(kv.Key, item.SourceId);
                    FontIndexChanged?.Invoke(kv.Key);
                }
                catch (Exception ex)
                {
                    if (logger.IsEnabled(LogLevel.Debug))
                        logger.LogDebug(ex, "Deferred watch scan failed for {Path}", kv.Key);
                }
            }
        }
        finally
        {
            _flushLock.Release();
        }
    }

    private async Task HandleDeletedAsync(string fullPath)
    {
        if (!SupportedExts.Contains(Path.GetExtension(fullPath))) return;
        try
        {
            var existing = await repository.GetFileByPathAsync(fullPath);
            if (existing is not null)
            {
                await repository.DeleteFileAsync(existing.Id);
                FontIndexChanged?.Invoke(fullPath);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        StopWatching();
        _flushLock.Dispose();
    }
}
