using StreamJsonRpc;
using ZhiTi.Ipc;
using ZhiTi.OpenType;

namespace ZhiTi.Scanner;

/// <summary>
/// 隔离解析子进程：通过标准输入输出（stdio）上的 JSON-RPC 解析不受信任的字体文件，防止畸形字体影响主界面进程。
/// </summary>
internal sealed class FontScannerService : IFontScanner
{
    public Task<ScannedFontDto> ParseFontFileAsync(string filePath, CancellationToken ct = default)
    {
        var parsed = OpenTypeParser.ParseFile(filePath);
        var dto = new ScannedFontDto(
            parsed.FilePath,
            parsed.Sha256,
            parsed.FileSize,
            parsed.LastWriteTimeUtc,
            parsed.Format,
            parsed.Status,
            parsed.ValidationMessage,
            parsed.Faces.Select(f => f.Record).ToList());
        return Task.FromResult(dto);
    }
}

internal static class Program
{
    /// <summary>
    /// Isolated out-of-process OpenType parser worker communicating via JSON-RPC over stdio.
    /// </summary>
    public static async Task<int> Main()
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        using var rpc = new JsonRpc(stdout, stdin, new FontScannerService());
        rpc.StartListening();
        await rpc.Completion;
        return 0;
    }
}
